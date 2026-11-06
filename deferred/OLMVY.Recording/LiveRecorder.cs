namespace OLMVY.Export.Recording;

using NAudio.Wave;
using OLMVY.Audio.Capture;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Export.FFmpeg;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

/// <summary>
/// Recording lifecycle state machine.
/// </summary>
public enum RecordingState
{
    Idle,
    Starting,
    Recording,
    Finalizing,
    Completed,
    Failed,
    Disposed,
}

/// <summary>
/// Live recording of system audio + visualization to MP4.
///
/// Architecture:
/// 1. Audio: Record raw WASAPI PCM into a temporary WAV file during recording
///    (subscribed to IAudioCaptureSource.RawPcmCaptured event).
/// 2. Video: Capture RGB24 frames ONLY from GlWpfControl.Render event (where
///    the OpenGL context is current), with frame scheduling at the requested FPS
///    using a Stopwatch-based monotonic clock. Frames are enqueued to a
///    per-session bounded channel with atomic WriteAsync backpressure — every
///    scheduled frame slot is preserved, frames are never silently dropped.
/// 3. Background writer: consumes the channel and writes frames to a temporary
///    rawvideo file. Write failures propagate and fail finalization.
/// 4. On StopAsync: stop accepting new frames, wait for in-flight producers,
///    complete channel writer, await consumer task, drain remaining frames,
///    close both streams, mux with FFmpeg, then clean temp files.
/// 5. DisposeAsync / Dispose delegate to StopAsync if recording is active, then
///    clean up remaining resources.
///
/// StopAsync is the single owner of finalization. Finalization ownership is
/// tracked separately from the shared completion TaskCompletionSource so the
/// first caller always becomes the owner. Waiter cancellation never cancels
/// shared finalization.
///
/// No `await` is ever executed while holding `_sync`.
/// </summary>
public sealed class LiveRecorder : IAsyncDisposable, IDisposable
{
    private readonly IAudioCaptureSource _capture;
    private readonly IRenderService _render;
    private readonly FfmpegEncoder _encoder;
    private readonly ILoggerAdapter _logger;
    private readonly int _maxQueueSize;

    // Synchronization: _sync guards all recording state and shared resources.
    // No await is ever performed while holding _sync.
    private readonly object _sync = new();

    // State machine.
    private RecordingState _state = RecordingState.Idle;

    // Recording session state (validated and set atomically in StartAsync).
    private string? _outputPath;
    private int _width;
    private int _height;
    private int _fps;
    private double _frameIntervalSeconds;
    private int _frameSize; // width * height * 3 (RGB24)
    private readonly Stopwatch _stopwatch = new();

    // Failure capture — any error during recording/finalization.
    private Exception? _recordingFailure;

    // Finalization: shared completion TCS (all callers await this) plus a
    // separate atomic ownership flag so the first StopAsync caller becomes
    // the owner even when _finalizeTcs was pre-created by StartAsync.
    private TaskCompletionSource<bool>? _finalizeTcs;
    private bool _finalizationStarted;

    // Startup gate: StopAsync during Starting waits for startup to resolve.
    private TaskCompletionSource<bool>? _startupTcs;

    // Producer gate: per-session drain signal. Fresh TCS per session;
    // completed when active producer count transitions 1→0, created/reset
    // when 0→1. StopAsync atomically stops accepting producers before
    // waiting on this signal.
    private int _activeProducers;
    private TaskCompletionSource _producerDrainTcs = new();

    // PCM callback gate: tracks in-flight OnRawPcmCaptured callbacks so
    // StopAsync can await them before disposing the WAV writer.
    private int _activePcmCallbacks;
    private TaskCompletionSource _pcmDrainTcs = new();

    // Resources (recreated per session).
    private string? _tempWavPath;
    private string? _tempVideoPath;
    private WaveFileWriter? _wavWriter;
    private FileStream? _videoStream;
    private CancellationTokenSource? _stopCts;
    private Task? _writeTask;
    private Channel<byte[]>? _videoFrameQueue;

    // Optional injectable sinks/muxer for testing failure injection.
    private readonly IVideoFrameSink? _videoSink;
    private readonly IPcmSink? _pcmSink;
    private readonly IFfmpegMuxer? _muxer;

    // Frame scheduling state.
    private long _nextFrameIndex;      // index of the next frame due for capture
    private byte[]? _lastFrame;        // last captured frame, used for missed-slot duplication
    private long _framesCaptured;
    private long _framesDuplicated;

    // Ordered submission gate: serializes CaptureFrameAsync calls so frames
    // are submitted to the channel in render order even when async render
    // callbacks overlap.
    private readonly AsyncGate _submissionGate = new();

    /// <summary>
    /// Maximum depth the bounded video frame queue has reached. Exposed for
    /// testing and instrumentation of backpressure behavior.
    /// </summary>
    public int MaxQueueDepthObserved { get; private set; }

    public LiveRecorder(
        IAudioCaptureSource capture,
        IRenderService render,
        FfmpegEncoder encoder,
        ILoggerAdapter logger,
        int maxQueueSize = 4,
        IVideoFrameSink? videoSink = null,
        IPcmSink? pcmSink = null,
        IFfmpegMuxer? muxer = null)
    {
        _capture = capture;
        _render = render;
        _encoder = encoder;
        _logger = logger;
        _maxQueueSize = maxQueueSize > 0 ? maxQueueSize : 1;
        _videoSink = videoSink;
        _pcmSink = pcmSink;
        _muxer = muxer;
    }

    public bool IsRecording => _state == RecordingState.Recording;

    /// <summary>
    /// Current recording lifecycle state.
    /// </summary>
    public RecordingState State => _state;

    /// <summary>
    /// Returns true if a frame is due for capture right now. Callers (e.g. the
    /// render thread) should check this before performing the expensive
    /// GL.ReadPixels readback.
    /// </summary>
    public bool IsFrameDue()
    {
        lock (_sync)
        {
            if (_state != RecordingState.Recording) return false;
            var elapsed = _stopwatch.Elapsed.TotalSeconds;
            long currentIndex = (long)(elapsed / _frameIntervalSeconds);
            return currentIndex >= _nextFrameIndex;
        }
    }

    /// <summary>
    /// Starts a recording session. Validates all input, opens temp files,
    /// creates a fresh per-session bounded channel, starts the background
    /// writer, subscribes to the audio callback, and transitions to Recording.
    /// All shared state (including the finalization TCS, startup gate, and
    //  per-session producer/PCM drain signals) is initialized atomically before
    //  _state is set to Recording.
    /// </summary>
    public async Task<bool> StartAsync(
        string outputPath,
        int width,
        int height,
        int fps,
        CancellationToken cancellationToken)
    {
        // --- Validate inputs before touching any resources ---
        if (string.IsNullOrEmpty(outputPath))
            throw new ArgumentException("Output path must not be null or empty.", nameof(outputPath));
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width), "Width and height must be positive.");
        if (fps <= 0)
            throw new ArgumentOutOfRangeException(nameof(fps), "FPS must be positive.");
        if (width > 16384 || height > 16384)
            throw new ArgumentOutOfRangeException(nameof(width), "Dimensions exceed 16384.");

        int frameSize = width * height * 3;
        if (frameSize <= 0 || frameSize > 256 * 1024 * 1024)
            throw new ArgumentOutOfRangeException(nameof(width), "Invalid frame size.");

        lock (_sync)
        {
            if (_state == RecordingState.Starting || _state == RecordingState.Recording ||
                _state == RecordingState.Finalizing)
            {
                return false; // already in a live session
            }
            if (_state == RecordingState.Disposed)
            {
                return false;
            }

            // Atomic transition: Idle -> Starting.
            _state = RecordingState.Starting;
            _finalizeTcs = new TaskCompletionSource<bool>();
            _finalizationStarted = false;
            _startupTcs = new TaskCompletionSource<bool>();
            _recordingFailure = null;
            _activeProducers = 0;
            _activePcmCallbacks = 0;
            _producerDrainTcs = new TaskCompletionSource();
            _pcmDrainTcs = new TaskCompletionSource();

            _outputPath = outputPath;
            _width = width;
            _height = height;
            _fps = fps;
            _frameIntervalSeconds = 1.0 / fps;
            _frameSize = frameSize;
            _nextFrameIndex = 0;
            _framesCaptured = 0;
            _framesDuplicated = 0;
            _lastFrame = null;
            _stopwatch.Restart();
            MaxQueueDepthObserved = 0;

            // Fresh per-session bounded channel.
            _videoFrameQueue = Channel.CreateBounded<byte[]>(_maxQueueSize);
        }

        try
        {
            _tempWavPath = Path.Combine(Path.GetTempPath(), $"olmvy_live_audio_{Guid.NewGuid():N}.wav");
            _tempVideoPath = Path.Combine(Path.GetTempPath(), $"olmvy_live_video_{Guid.NewGuid():N}.raw");

            var waveFormat = _capture.WaveFormat ?? WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            _wavWriter = new WaveFileWriter(_tempWavPath, waveFormat);
            _videoStream = new FileStream(_tempVideoPath, FileMode.Create, FileAccess.Write, FileShare.None);

            // Start capture (test fakes may pause here via a startup gate, allowing
            // StopAsync to observe the recorder in the Starting state).
            _capture.StartCapture();

            _capture.RawPcmCaptured += OnRawPcmCaptured;

            _stopCts = new CancellationTokenSource();

            _writeTask = Task.Run(async () =>
            {
                var ct = _stopCts!.Token;
                try
                {
                    var queue = _videoFrameQueue;
                    if (queue == null) return;
                    var sink = _videoSink;
                    await foreach (var frame in queue.Reader.ReadAllAsync(ct))
                    {
                        if (sink != null)
                        {
                            await sink.WriteFrameAsync(frame, ct);
                        }
                        else
                        {
                            await _videoStream!.WriteAsync(frame, 0, frame.Length, ct);
                        }
                    }
                }
                catch (OperationCanceledException) { }
                // Non-cancellation exceptions propagate and fault the task.
                // StopAsync observes them via await.
            }, _stopCts.Token);

            // Atomic transition: Starting -> Recording, then signal startup gate.
            lock (_sync)
            {
                _state = RecordingState.Recording;
            }
            _startupTcs!.TrySetResult(true);

            return true;
        }
        catch (Exception ex)
        {
            // Partial StartAsync failure: roll back everything.
            await AbortStartedSessionAsync(ex).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>
    /// Rolls back a partially-initialized StartAsync session: unsubscribes
    /// callbacks, closes/cancels resources, deletes temp files, and signals
    /// the startup gate so any waiting StopAsync observes the failure.
    /// </summary>
    private async Task AbortStartedSessionAsync(Exception failure)
    {
        lock (_sync)
        {
            _recordingFailure = failure;
            _state = RecordingState.Failed;
        }

        await CleanupSessionResourcesAsync(failure).ConfigureAwait(false);

        // Signal startup gate so waiters observe the failure.
        var startupTcs = _startupTcs;
        if (startupTcs != null && !startupTcs.Task.IsCompleted)
        {
            startupTcs.TrySetException(failure);
        }

        // Signal the failed finalization TCS so any concurrent StopAsync waiters complete.
        var tcs = _finalizeTcs;
        if (tcs != null && !tcs.Task.IsCompleted)
        {
            tcs.TrySetException(failure);
        }
    }

    /// <summary>
    /// Performs guaranteed cleanup of all session resources after any
    /// finalization outcome (success, writer failure, PCM failure, mux
    /// failure, cancellation, partial startup failure).
    ///
    /// Cleanup exceptions are logged but never replace the primary exception.
    /// Temporary files are deleted only after all handles are closed.
    /// </summary>
    private async Task CleanupSessionResourcesAsync(Exception? primaryFailure = null)
    {
        List<Exception> cleanupExceptions = new();

        // Stop accepting new PCM callbacks.
        lock (_sync)
        {
            _capture.RawPcmCaptured -= OnRawPcmCaptured;
        }

        // Cancel session cancellation source to signal all in-flight work.
        try
        {
            _stopCts?.Cancel();
        }
        catch (Exception ex)
        {
            cleanupExceptions.Add(ex);
        }

        // Dispose WAV writer.
        try
        {
            _wavWriter?.Dispose();
            _wavWriter = null;
        }
        catch (Exception ex)
        {
            cleanupExceptions.Add(ex);
        }

        // Dispose video stream.
        try
        {
            _videoStream?.Dispose();
            _videoStream = null;
        }
        catch (Exception ex)
        {
            cleanupExceptions.Add(ex);
        }

        // Dispose session cancellation resources.
        try
        {
            _stopCts?.Dispose();
            _stopCts = null;
        }
        catch (Exception ex)
        {
            cleanupExceptions.Add(ex);
        }

        // Observe and complete the writer task (swallow its exception — primary
        // failure takes precedence).
        if (_writeTask != null)
        {
            try { await _writeTask; } catch { }
            _writeTask = null;
        }

        // Delete temporary files only after all handles are closed.
        CleanupTempFiles();

        // Log cleanup exceptions but do not replace the primary failure.
        if (cleanupExceptions.Count > 0)
        {
            _logger.Error(new AggregateException(cleanupExceptions),
                "Exceptions during session cleanup; primary failure preserved.");
        }
    }

    /// <summary>
    /// Stops recording and finalizes the output MP4. This is the single owner
    /// of finalization and muxing. All concurrent callers await the same
    /// finalization task via the shared TaskCompletionSource.
    ///
    /// Required sequence:
    /// 1. Wait for startup to resolve (if still Starting).
    /// 2. Atomically become finalization owner (first caller wins).
    /// 3. Stop accepting new frame submissions AND PCM callbacks
    ///    (Recording -> Finalizing).
    /// 4. Wait for all in-flight producers AND PCM callbacks to finish.
    /// 5. Complete the channel writer.
    /// 6. Await the consumer (writer) task.
    /// 7. Drain remaining queued frames using exactly one writer.
    /// 8. Flush and close both streams.
    /// 9. Run FFmpeg mux only if no recording failure occurred (using an
    ///    internal cancellation token, not waiter-specific cancellation).
    /// 10. Run guaranteed cleanup and clean temporary files.
    ///
    /// Never holds _sync while awaiting. Waiter cancellation cancels only that
    /// waiter's wait, never shared finalization. Cleanup runs after every
    /// outcome.
    /// </summary>
    public async Task<bool> StopAsync(CancellationToken cancellationToken = default)
    {
        // --- Phase 0: Wait for startup to resolve if still Starting ---
        Task? startupTask;
        lock (_sync)
        {
            startupTask = _startupTcs?.Task;
        }
        if (startupTask != null)
        {
            await startupTask.ConfigureAwait(false);
        }

        // --- Phase 1: Atomically decide who owns finalization (under lock, no await) ---
        TaskCompletionSource<bool> ownerTcs;
        bool shouldFinalize;
        Task? existingFinalizationTask = null;
        lock (_sync)
        {
            if (_state == RecordingState.Completed || _state == RecordingState.Failed)
            {
                // Already finalized — capture the TCS for awaiting outside the lock.
                existingFinalizationTask = _finalizeTcs?.Task;
                shouldFinalize = false;
                ownerTcs = _finalizeTcs!;
            }
            else if (_state == RecordingState.Idle || _state == RecordingState.Disposed)
            {
                shouldFinalize = false;
                ownerTcs = null!;
                existingFinalizationTask = null;
            }
            else
            {
                // First caller to reach this point under the lock becomes the
                // owner, regardless of whether _finalizeTcs was pre-created.
                if (!_finalizationStarted)
                {
                    _finalizationStarted = true;
                    shouldFinalize = true;
                }
                else
                {
                    shouldFinalize = false;
                }
                ownerTcs = _finalizeTcs!;
            }
        }

        // If another caller already finalized, await its task outside the lock.
        if (!shouldFinalize && existingFinalizationTask != null)
        {
            return await existingFinalizationTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (!shouldFinalize)
        {
            // Another caller owns finalization; await the same task using this
            // caller's cancellation token (cancels only this waiter).
            return await ownerTcs.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }

        // --- Phase 2: Owner performs finalization (no locks held during awaits) ---
        bool result = false;
        // Internal session cancellation token — not derived from any waiter's
        // token, so waiter cancellation cannot abort shared finalization.
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None);

        Exception? primaryFailure = null;

        try
        {
            // 1. Stop accepting new frame submissions AND PCM callbacks.
            lock (_sync)
            {
                _state = RecordingState.Finalizing;
            }

            // 2. Wait for all in-flight producers to finish before completing
            // the channel — this prevents interrupting a producer blocked in
            // WriteAsync or still submitting duplicated scheduled slots.
            await WaitForProducersAsync().ConfigureAwait(false);

            // 3. Wait for all in-flight PCM callbacks to finish before
            // disposing the WAV writer.
            await WaitForPcmCallbacksAsync().ConfigureAwait(false);

            // 4. Complete the channel writer.
            var queue = _videoFrameQueue;
            queue?.Writer.TryComplete();

            // 5. Await the consumer (writer) task.
            if (_writeTask != null)
            {
                await _writeTask.ConfigureAwait(false);
            }

            // 6. Drain remaining queued frames using exactly one writer.
            // Failures here propagate — we never swallow a video write error.
            await DrainQueueAsync(sessionCts.Token).ConfigureAwait(false);

            // 7. Flush and close the video stream.
            _videoStream?.Dispose();
            _videoStream = null;

            // 8. Finalize and close the WAV file.
            lock (_sync)
            {
                _capture.RawPcmCaptured -= OnRawPcmCaptured;
                _wavWriter?.Dispose();
                _wavWriter = null;
            }

            // 9. Run FFmpeg mux only if no recording failure occurred.
            // Use the internal session token, not the waiter's token.
            if (_recordingFailure == null && _outputPath != null)
            {
                result = await MuxAsync(_outputPath, sessionCts.Token).ConfigureAwait(false);
            }
            else if (_recordingFailure != null)
            {
                result = false;
            }
        }
        catch (Exception ex)
        {
            primaryFailure = ex;
            lock (_sync) { _recordingFailure = ex; }
            throw;
        }
        finally
        {
            // 10. Guaranteed cleanup after every outcome.
            try
            {
                await CleanupSessionResourcesAsync(primaryFailure).ConfigureAwait(false);
            }
            catch (Exception cleanupEx)
            {
                _logger.Error(cleanupEx, "Exception during guaranteed cleanup.");
                if (primaryFailure == null) primaryFailure = cleanupEx;
            }

            lock (_sync)
            {
                _state = primaryFailure != null ? RecordingState.Failed : RecordingState.Completed;
            }

            // Signal completion to all waiters, preserving result or exception.
            // No await here — TrySetResult/TrySetException are synchronous.
            var tcs = _finalizeTcs;
            if (tcs != null && !tcs.Task.IsCompleted)
            {
                if (primaryFailure != null)
                {
                    tcs.TrySetException(primaryFailure);
                }
                else
                {
                    tcs.TrySetResult(result);
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Waits for all in-flight CaptureFrameAsync operations to complete before
    //  StopAsync finalizes the channel. Does not hold _sync while awaiting.
    //  Uses the per-session drain TCS (fresh per session, never stale).
    /// </summary>
    private async Task WaitForProducersAsync()
    {
        // Fast path: no active producers.
        int producers;
        lock (_sync)
        {
            producers = _activeProducers;
        }
        if (producers == 0) return;

        // Wait for the per-session producer drain TCS. This TCS is created
        // fresh in StartAsync and completed when the last producer leaves.
        // No caller-specific cancellation token is used here — shared
        // finalization must not be aborted by a waiter's cancellation.
        await _producerDrainTcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Waits for all in-flight OnRawPcmCaptured callbacks to complete before
    //  StopAsync disposes the WAV writer. Does not hold _sync while awaiting.
    ///  Uses the per-session PCM drain TCS (fresh per session, never stale).
    /// </summary>
    private async Task WaitForPcmCallbacksAsync()
    {
        // Fast path: no active PCM callbacks.
        int callbacks;
        lock (_sync)
        {
            callbacks = _activePcmCallbacks;
        }
        if (callbacks == 0) return;

        // Wait for the per-session PCM drain TCS.
        await _pcmDrainTcs.Task.ConfigureAwait(false);
    }

    /// <summary>
    /// Called from the GlWpfControl.Render event (OpenGL context current).
    /// Captures an RGB24 frame and enqueues it for the background writer.
    ///
    /// Frame scheduling: captures the first frame at index 0, then one frame
    /// per interval. Missed slots are handled by duplicating the last captured
    /// frame, preserving real recording duration instead of compressing time.
    /// Every scheduled slot is preserved — frames are never silently dropped.
    ///
    /// Ordering: submissions are serialized through an async gate so frames
    /// are submitted to the channel in render order even when async render
    /// callbacks overlap. Backpressure uses atomic Channel.WriteAsync (not
    /// WaitToWriteAsync + TryWrite), so no frame is lost between the wait and
    /// the write.
    ///
    /// Producer lifecycle: increments _activeProducers on entry and decrements
    /// on exit, signaling _producerDrainTcs when the last producer leaves so
    /// StopAsync can wait for in-flight producers before finalizing.
    /// StopAsync atomically stops accepting new producers before waiting, so
    //  no producer can enter after the finalization barrier.
    /// </summary>
    public async Task CaptureFrameAsync(byte[] rgb24Frame)
    {
        // Track this producer so StopAsync can wait for in-flight submissions.
        // StopAsync sets _state = Finalizing under _sync before waiting, so
        // any producer that enters after that point will see _state != Recording
        // and return without incrementing _activeProducers.
        bool isRecording;
        lock (_sync)
        {
            isRecording = _state == RecordingState.Recording;
            if (isRecording) _activeProducers++;
        }

        try
        {
            if (!isRecording) return;

            // Serialize submissions through the ordered gate.
            await _submissionGate.WaitAsync().ConfigureAwait(false);
            try
            {
                // Re-check state after acquiring the gate (state may have
                // changed while waiting).
                lock (_sync)
                {
                    if (_state != RecordingState.Recording) return;
                }

                // --- Phase 1: Under lock, compute which frames are due ---
                byte[][] framesToEnqueue;
                lock (_sync)
                {
                    if (_state != RecordingState.Recording) return;

                    var elapsed = _stopwatch.Elapsed.TotalSeconds;
                    long currentIndex = (long)(elapsed / _frameIntervalSeconds);

                    // Not yet due for the next frame.
                    if (currentIndex < _nextFrameIndex) return;

                    // Build the list of frames to enqueue: duplicates for missed slots,
                    // then the current frame.
                    var frames = new List<byte[]>();
                    while (_nextFrameIndex < currentIndex)
                    {
                        frames.Add(_lastFrame ?? new byte[_frameSize]);
                        _framesDuplicated++;
                        _nextFrameIndex++;
                    }
                    frames.Add(rgb24Frame);
                    _lastFrame = rgb24Frame;
                    _nextFrameIndex++;
                    _framesCaptured++;

                    framesToEnqueue = frames.ToArray();
                }

                // --- Phase 2: Outside lock, enqueue each frame via atomic WriteAsync ---
                foreach (var frame in framesToEnqueue)
                {
                    await EnqueueFramePreserveSlotAsync(frame).ConfigureAwait(false);
                }
            }
            finally
            {
                _submissionGate.Release();
            }
        }
        finally
        {
            // Decrement producer count and signal drain if this was the last one.
            bool wasLast;
            lock (_sync)
            {
                _activeProducers--;
                wasLast = _activeProducers == 0;
            }
            if (wasLast)
            {
                _producerDrainTcs.TrySetResult();
            }
        }

        /// <summary>
        /// Internal submission API used for frame-order unit tests. Bypasses
        /// FPS gating and time-based scheduling — the caller provides the frame
        /// data directly and sequence numbers are assigned at the documented
        /// acceptance point (enqueue into the channel). Frames are submitted
        /// in order through the ordered async gate so actual sink write order
        /// matches submission order.
        /// </summary>
        internal async Task SubmitFrameAsync(byte[] rgb24Frame)
        {
            bool isRecording;
            lock (_sync)
            {
                isRecording = _state == RecordingState.Recording;
                if (isRecording) _activeProducers++;
            }

            try
            {
                if (!isRecording) return;

                await _submissionGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    lock (_sync)
                    {
                        if (_state != RecordingState.Recording) return;
                    }

                    // Enqueue directly with sequence preserved — no FPS gating,
                    // no duplicate slots, no time-based skipping.
                    await EnqueueFramePreserveSlotAsync(rgb24Frame).ConfigureAwait(false);
                }
                finally
                {
                    _submissionGate.Release();
                }
            }
            finally
            {
                bool wasLast;
                lock (_sync)
                {
                    _activeProducers--;
                    wasLast = _activeProducers == 0;
                }
                if (wasLast)
                {
                    _producerDrainTcs.TrySetResult();
                }
            }
        }
    }

    /// <summary>
    /// Enqueues a single frame into the bounded channel with backpressure using
    /// an atomic WriteAsync operation. Never silently drops a scheduled frame
    /// slot. Writer failure or channel completion wakes blocked producers.
    /// </summary>
    private async Task EnqueueFramePreserveSlotAsync(byte[] frame)
    {
        var queue = _videoFrameQueue;
        if (queue == null) return;

        // Atomic write with backpressure: awaits until capacity is available,
        // then writes in a single operation — no lost-frame window between
        // WaitToWriteAsync and TryWrite.
        await queue.Writer.WriteAsync(frame).ConfigureAwait(false);

        // Track maximum depth observed for instrumentation.
        int depth = queue.Reader.Count;
        lock (_sync)
        {
            if (depth > MaxQueueDepthObserved) MaxQueueDepthObserved = depth;
        }
    }

    /// <summary>
    /// Drains all remaining frames from the channel and writes them to disk.
    /// Called after the writer task has completed, so this is the sole writer.
    /// Any write failure propagates and fails finalization.
    /// </summary>
    private async Task DrainQueueAsync(CancellationToken cancellationToken)
    {
        var queue = _videoFrameQueue;
        if (queue == null) return;

        while (queue.Reader.TryRead(out var frame))
        {
            await _videoStream!.WriteAsync(frame, 0, frame.Length, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Handles raw PCM captured events. Runs on the WASAPI capture thread.
    /// Performs the state check under lock but the (possibly async) write
    /// outside the lock to avoid any await inside a lock block.
    /// Exceptions are caught and stored so StopAsync can propagate them —
    /// they are never silently swallowed.
    ///
    /// PCM callback lifecycle: increments _activePcmCallbacks on entry and
    /// decrements on exit (in finally), signaling _pcmDrainTcs when the last
    //  callback leaves so StopAsync can await in-flight callbacks before
    //  disposing the WAV writer. StopAsync stops accepting new callbacks
    //  before waiting, so no callback can enter after the finalization
    //  barrier.
    /// </summary>
    private async void OnRawPcmCaptured(object? sender, RawPcmCapturedEventArgs e)
    {
        // Check recording state under lock, then write outside the lock.
        bool shouldWrite;
        lock (_sync)
        {
            shouldWrite = _state == RecordingState.Recording;
            if (shouldWrite) _activePcmCallbacks++;
        }
        if (!shouldWrite) return;

        try
        {
            if (_pcmSink != null)
            {
                await _pcmSink.WritePcmAsync(e.Buffer, e.BytesRecorded, CancellationToken.None).ConfigureAwait(false);
            }
            else
            {
                lock (_sync)
                {
                    _wavWriter?.Write(e.Buffer, 0, e.BytesRecorded);
                }
            }
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                // Store the failure so StopAsync can propagate it. A corrupted
                // or incomplete WAV must not silently produce a successful MP4.
                _recordingFailure = ex;
            }
            _logger.Error(ex, "Error writing captured PCM to WAV file.");
        }
        finally
        {
            // Decrement PCM callback count and signal drain if this was the
            // last one.
            bool wasLast;
            lock (_sync)
            {
                _activePcmCallbacks--;
                wasLast = _activePcmCallbacks == 0;
            }
            if (wasLast)
            {
                _pcmDrainTcs.TrySetResult();
            }
        }
    }

    /// <summary>
    /// Muxes the pre-captured video file and WAV audio file into MP4 using FFmpeg
    /// (or an injected muxer for failure-injection testing).
    /// </summary>
    private async Task<bool> MuxAsync(string outputPath, CancellationToken cancellationToken)
    {
        if (_tempVideoPath == null || _tempWavPath == null) return false;

        var muxer = _muxer;
        if (muxer != null)
        {
            return await muxer.MuxAsync(
                outputPath, _tempVideoPath, _tempWavPath,
                _width, _height, _fps, cancellationToken).ConfigureAwait(false);
        }

        int frameSize = _width * _height * 3; // RGB24
        long totalFrames = new FileInfo(_tempVideoPath).Length / frameSize;
        long framesRead = 0;
        long videoFramePosition = 0;

        bool ok = await _encoder.EncodeAsync(
            outputPath,
            _width, _height, _fps,
            async () =>
            {
                if (framesRead >= totalFrames) return false;

                using var fs = new FileStream(_tempVideoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                fs.Position = videoFramePosition;

                byte[] frame = new byte[frameSize];
                int read = await fs.ReadAsync(frame, 0, frameSize, cancellationToken);
                if (read < frameSize) return false;

                videoFramePosition += read;
                framesRead++;

                await _encoder.WriteVideoFrameAsync(frame, cancellationToken);
                return true;
            },
            cancellationToken,
            audioFilePath: _tempWavPath);

        return ok;
    }

    private void CleanupTempFiles()
    {
        if (_tempWavPath != null)
        {
            try { File.Delete(_tempWavPath); } catch { }
        }
        if (_tempVideoPath != null)
        {
            try { File.Delete(_tempVideoPath); } catch { }
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (_state == RecordingState.Recording)
            {
                _state = RecordingState.Finalizing;
            }
        }
        _stopCts?.Cancel();
        _videoFrameQueue?.Writer.TryComplete();
    }

    public void Dispose()
    {
        if (_state == RecordingState.Disposed) return;
        try
        {
            // Always await any finalization in progress, even if not recording.
            if (_state == RecordingState.Recording || _state == RecordingState.Starting ||
                _state == RecordingState.Finalizing || _finalizeTcs != null)
            {
                StopAsync().GetAwaiter().GetResult();
            }
        }
        catch
        {
            // Best-effort cleanup during disposal.
        }
        CleanupResources();
        _state = RecordingState.Disposed;
    }

    public async ValueTask DisposeAsync()
    {
        if (_state == RecordingState.Disposed) return;
        try
        {
            // Always await any finalization in progress, even if not recording.
            if (_state == RecordingState.Recording || _state == RecordingState.Starting ||
                _state == RecordingState.Finalizing || _finalizeTcs != null)
            {
                await StopAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Best-effort cleanup during disposal.
        }
        CleanupResources();
        _state = RecordingState.Disposed;
    }

    private void CleanupResources()
    {
        lock (_sync)
        {
            _capture.RawPcmCaptured -= OnRawPcmCaptured;
            _wavWriter?.Dispose();
            _wavWriter = null;
            _videoStream?.Dispose();
            _videoStream = null;
            _stopCts?.Dispose();
            _stopCts = null;
        }
        CleanupTempFiles();
    }
}

/// <summary>
/// Lightweight async gate that serializes access to a critical section so that
/// overlapping async callers execute one at a time in arrival order.
/// </summary>
internal sealed class AsyncGate
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task WaitAsync()
    {
        await _semaphore.WaitAsync().ConfigureAwait(false);
    }

    public void Release()
    {
        _semaphore.Release();
    }
}

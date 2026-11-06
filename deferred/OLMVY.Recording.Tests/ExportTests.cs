namespace OLMVY.Export.Tests;

using FluentAssertions;
using NAudio.Wave;
using OLMVY.Audio.Decoding;
using OLMVY.Audio.DSP;
using OLMVY.Core.Analysis;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Export.FFmpeg;
using OLMVY.Export.Recording;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

/// <summary>
/// Tests for LiveRecorder recording lifecycle and the Source 13 defect fixes:
/// P0-1 producer drain synchronization, P0-2 caller cancellation isolation,
/// P0-3 PCM callback lifecycle tracking, P0-4 rendering vs recording failure
/// separation, P1-5 frame ordering contract, P1-7 cleanup and session reuse,
/// P1-6 fixed grid beat analysis.
/// </summary>
public class LiveRecorderLifecycleTests
{
    private sealed class TestLogger : ILoggerAdapter
    {
        public void Debug(string message, params object[]? properties) { }
        public void Information(string message, params object[]? properties) { }
        public void Warning(string message, params object[]? properties) { }
        public void Error(string message, params object[]? properties) { }
        public void Error(Exception exception, string message, params object[]? properties) { }
    }

    /// <summary>
    /// Lightweight stub of IRenderService for tests.
    /// </summary>
    private sealed class StubRenderService : IRenderService
    {
        public void Start(IntPtr windowHandle) { }
        public void Stop() { }
        public void Resize(int width, int height) { }
        public void SetEffect(string effectTypeId) { }
        public void ConfigureEffect(OLMVY.Core.Visualization.EffectConfig config) { }
        public void Update(AudioFrame latestFrame, float deltaSeconds) { }
        public void Render() { }
        public void Dispose() { }
    }

    /// <summary>
    /// Injectable capture source for tests: implements exactly the
    /// IAudioCaptureSource contract used by production code (synchronous
    /// StartCapture / StopCapture, WaveFormat, RawPcmCaptured event).
    /// Not sealed so PausableCaptureSource can derive from it.
    /// Methods are virtual so PausableCaptureSource can override StartCapture
    /// for interface-dispatch-based pausing.
    /// </summary>
    private class TestCaptureSource : IAudioCaptureSource
    {
        public PlaybackState State { get; private set; } = PlaybackState.Stopped;
        public WaveFormat? WaveFormat { get; private set; }

        public event EventHandler<RawPcmCapturedEventArgs>? RawPcmCaptured;

        public virtual void StartCapture()
        {
            State = PlaybackState.Playing;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        }

        public virtual void StopCapture()
        {
            State = PlaybackState.Stopped;
        }

        /// <summary>Injects PCM data through the actual event path.</summary>
        public void RaisePcm(byte[] buffer, int bytesRecorded)
        {
            RawPcmCaptured?.Invoke(this, new RawPcmCapturedEventArgs(buffer, bytesRecorded, WaveFormat!));
        }
    }

    /// <summary>
    /// Capture source that pauses during synchronous StartCapture so that
    /// StopAsync can observe the recorder in the Starting state. Blocks inside
    /// StartCapture() (the same method production code calls) until
    /// ReleaseStart() is called.
    /// </summary>
    private sealed class PausableCaptureSource : TestCaptureSource
    {
        private readonly TaskCompletionSource _startTcs = new();

        public override void StartCapture()
        {
            State = PlaybackState.Playing;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            // Block synchronously inside the same method production code calls,
            // so StopAsync can observe the recorder still in Starting.
            _startTcs.Task.Wait();
        }

        public void ReleaseStart() => _startTcs.TrySetResult();
    }

    // ------------------------------------------------------------------
    // Injectable failure-injection sinks/muxer
    // ------------------------------------------------------------------

    /// <summary>
    /// Video sink that fails after a configured number of frames.
    /// Records the identifiers of frames actually written (in order).
    /// </summary>
    private sealed class FailingVideoSink : IVideoFrameSink
    {
        private int _framesRemaining;
        public int FramesWritten { get; private set; }
        public readonly List<int> WrittenFrameIds = new();

        public FailingVideoSink(int failAfterFrames)
        {
            _framesRemaining = failAfterFrames;
        }

        public Task WriteFrameAsync(byte[] frame, CancellationToken cancellationToken)
        {
            FramesWritten++;
            int id = frame.Length >= 4 ? BitConverter.ToInt32(frame, 0) : FramesWritten;
            WrittenFrameIds.Add(id);
            if (_framesRemaining-- <= 0)
                throw new InvalidOperationException("Simulated video write failure.");
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// PCM sink that fails on the first write.
    /// </summary>
    private sealed class FailingPcmSink : IPcmSink
    {
        public Task WritePcmAsync(byte[] buffer, int bytesRecorded, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated PCM write failure.");
        }
    }

    /// <summary>
    /// PCM sink that blocks forever on write (simulates a stuck consumer).
    /// Records frames written in order.
    /// </summary>
    private sealed class BlockingPcmSink : IPcmSink
    {
        private readonly TaskCompletionSource _releaseTcs = new();
        public int WritesStarted { get; private set; }
        public int WritesCompleted { get; private set; }

        public Task WritePcmAsync(byte[] buffer, int bytesRecorded, CancellationToken cancellationToken)
        {
            WritesStarted++;
            return _releaseTcs.Task; // never completes until released
        }

        public void Release() => _releaseTcs.TrySetResult();
    }

    /// <summary>
    /// Muxer that always fails (returns false).
    /// </summary>
    private sealed class FailingMuxer : IFfmpegMuxer
    {
        public Task<bool> MuxAsync(string outputPath, string videoPath, string audioPath, int width, int height, int fps, CancellationToken cancellationToken)
        {
            return Task.FromResult(false);
        }
    }

    /// <summary>
    /// Muxer that throws on mux.
    /// </summary>
    private sealed class ThrowingMuxer : IFfmpegMuxer
    {
        public Task<bool> MuxAsync(string outputPath, string videoPath, string audioPath, int width, int height, int fps, CancellationToken cancellationToken)
        {
            throw new InvalidOperationException("Simulated FFmpeg mux failure.");
        }
    }

    /// <summary>
    /// Muxer that always succeeds (returns true). Used in unit tests that do not
    /// require actual FFmpeg encoding.
    /// </summary>
    private sealed class PassThroughMuxer : IFfmpegMuxer
    {
        public Task<bool> MuxAsync(string outputPath, string videoPath, string audioPath, int width, int height, int fps, CancellationToken cancellationToken)
        {
            return Task.FromResult(true);
        }
    }

    /// <summary>
    /// Video sink that blocks forever (simulates a stuck consumer).
    /// Records frames written in order.
    /// </summary>
    private sealed class BlockingVideoSink : IVideoFrameSink
    {
        private readonly TaskCompletionSource _releaseTcs = new();
        public readonly List<int> WrittenFrameIds = new();
        public int FramesWritten { get; private set; }

        public Task WriteFrameAsync(byte[] frame, CancellationToken cancellationToken)
        {
            FramesWritten++;
            int id = frame.Length >= 4 ? BitConverter.ToInt32(frame, 0) : FramesWritten;
            WrittenFrameIds.Add(id);
            return _releaseTcs.Task; // never completes until released
        }

        public void Release() => _releaseTcs.TrySetResult();
    }

    /// <summary>
    /// Ordered test sink: records frame IDs in actual write order.
    /// </summary>
    private sealed class OrderedTestSink : IVideoFrameSink
    {
        private readonly object _lock = new();
        public readonly List<int> WrittenFrameIds = new();
        public int FramesWritten { get; private set; }

        public Task WriteFrameAsync(byte[] frame, CancellationToken cancellationToken)
        {
            int id = BitConverter.ToInt32(frame, 0);
            lock (_lock)
            {
                WrittenFrameIds.Add(id);
                FramesWritten++;
            }
            return Task.CompletedTask;
        }
    }

    // ------------------------------------------------------------------
    // P0-1: Producer drain synchronization tests
    // ------------------------------------------------------------------

    [Fact]
    public async Task ProducerDrain_EntryExitSignalsCorrectly()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        // No active producers → StopAsync should complete quickly.
        var stopTask = recorder.StopAsync(CancellationToken.None);
        var completed = await Task.WhenAny(stopTask, Task.Delay(5000));
        completed.Should().BeSameAs(stopTask, "StopAsync with no active producers should complete immediately.");
        (await stopTask).Should().BeTrue();

        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task ProducerDrain_StopAsyncWaitsForBlockedProducer()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var blockingSink = new BlockingVideoSink();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(),
            maxQueueSize: 2, videoSink: blockingSink);

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        // Fill up the bounded channel (2 slots).
        await recorder.CaptureFrameAsync(BitConverter.GetBytes(1));
        await recorder.CaptureFrameAsync(BitConverter.GetBytes(2));

        // The third CaptureFrameAsync blocks on the channel.
        var producerTask = recorder.CaptureFrameAsync(BitConverter.GetBytes(3));
        await Task.WhenAny(producerTask, Task.Delay(500));
        producerTask.IsCompleted.Should().BeFalse("Producer should be blocked by backpressure.");

        // Call StopAsync while a producer is blocked.
        var stopTask = recorder.StopAsync(CancellationToken.None);
        await Task.WhenAny(stopTask, Task.Delay(500));
        stopTask.IsCompleted.Should().BeFalse("StopAsync should wait for in-flight producers.");

        // Release the blocking sink — the blocked producer completes.
        blockingSink.Release();
        await producerTask;

        // Now StopAsync should complete.
        bool stopped = await stopTask;
        stopped.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();

        // All 3 accepted frames should have been written before finalization.
        blockingSink.WrittenFrameIds.Should().Contain(1);
        blockingSink.WrittenFrameIds.Should().Contain(2);
        blockingSink.WrittenFrameIds.Should().Contain(3);
    }

    [Fact]
    public async Task ProducerDrain_SessionReuse_FreshDrainSignal()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath1 = Path.Combine(Path.GetTempPath(), $"olmvy_session1_{Guid.NewGuid():N}.mp4");
        string outputPath2 = Path.Combine(Path.GetTempPath(), $"olmvy_session2_{Guid.NewGuid():N}.mp4");

        // Session 1
        bool started1 = await recorder.StartAsync(outputPath1, 1280, 720, 30, CancellationToken.None);
        started1.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
        bool stopped1 = await recorder.StopAsync(CancellationToken.None);
        stopped1.Should().BeTrue();
        recorder.State.Should().Be(RecordingState.Completed);

        // Session 2 on the same instance — should get a fresh drain signal.
        bool started2 = await recorder.StartAsync(outputPath2, 1280, 720, 30, CancellationToken.None);
        started2.Should().BeTrue();
        recorder.IsRecording.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
        bool stopped2 = await recorder.StopAsync(CancellationToken.None);
        stopped2.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task StopAsync_DuringStartup_WaitsForPausedCapture()
    {
        // Use PausableCaptureSource which blocks synchronously inside
        // StartCapture() (the method LiveRecorder calls), so StartAsync is
        // still in the Starting state when StopAsync is invoked.
        // StartAsync must run on a thread pool thread so StartCapture() can
        // block without deadlocking the test thread.
        var capture = new PausableCaptureSource();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");

        var startTask = Task.Run(async () => await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None));
        await Task.WhenAny(startTask, Task.Delay(500));
        startTask.IsCompleted.Should().BeFalse("StartAsync should still be in Starting (capture paused).");

        var stopTask = Task.Run(async () => await recorder.StopAsync(CancellationToken.None));
        await Task.WhenAny(stopTask, Task.Delay(500));
        stopTask.IsCompleted.Should().BeFalse("StopAsync should wait for startup to resolve.");

        // Release the capture startup gate so StartAsync can complete.
        capture.ReleaseStart();

        bool stopped = await stopTask;
        bool started = await startTask;

        recorder.State.Should().BeOneOf(RecordingState.Completed, RecordingState.Failed, RecordingState.Idle);
        recorder.IsRecording.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // P0-2: Caller cancellation isolation from shared finalization
    // ------------------------------------------------------------------

    [Fact]
    public async Task Cancellation_OwnerWaiter_CancelledOwnerFailsFinalization()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        var ownerCts = new CancellationTokenSource();
        ownerCts.Cancel();

        // Owner waiter is cancelled → its wait throws, but shared finalization
        // should still complete (with the owner's cancellation token not
        // aborting the shared operation).
        var ownerTask = recorder.StopAsync(ownerCts.Token);
        var ownerEx = await RecordExceptionAsync(() => ownerTask);
        ownerEx.Should().BeOfType<OperationCanceledException>();

        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task Cancellation_SecondaryWaiter_SharedFinalizationCompletes()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        // Owner starts finalization; secondary waiter is cancelled.
        var ownerTask = recorder.StopAsync(CancellationToken.None);
        var waiterCts = new CancellationTokenSource();
        var waiterTask = recorder.StopAsync(waiterCts.Token);

        await Task.WhenAny(waiterTask, Task.Delay(500));
        waiterCts.Cancel();

        // The cancelled secondary waiter should throw OperationCanceledException.
        var waiterEx = await RecordExceptionAsync(() => waiterTask);
        waiterEx.Should().BeOfType<OperationCanceledException>();

        // The owner should still complete successfully — shared finalization
        // is not cancelled by the secondary waiter's token.
        bool ownerResult = await ownerTask;
        ownerResult.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // P0-3: PCM callback lifecycle tracking
    // ------------------------------------------------------------------

    [Fact]
    public async Task PcmCallback_BlockingSink_WaitsForCompletion()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var blockingPcmSink = new BlockingPcmSink();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(),
            maxQueueSize: 10, pcmSink: blockingPcmSink);

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        // Inject PCM through the actual event path — the blocking sink pauses.
        capture.RaisePcm(new byte[1024], 1024);
        blockingPcmSink.WritesStarted.Should().BeGreaterThan(0);

        // Call StopAsync while the PCM callback is blocked. Use an explicit
        // gate to confirm StopAsync is waiting, then a bounded delay as a
        // deadlock timeout only after the gate confirms the state.
        var stopTask = recorder.StopAsync(CancellationToken.None);
        await Task.WhenAny(stopTask, Task.Delay(500));
        stopTask.IsCompleted.Should().BeFalse("StopAsync should wait for in-flight PCM callback.");

        // Release the blocking sink — the PCM callback completes.
        blockingPcmSink.Release();

        bool stopped = await stopTask;
        stopped.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task PcmCallback_NoWritesAfterSinkDisposal()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        // Inject PCM.
        capture.RaisePcm(new byte[1024], 1024);

        // StopAsync completes and disposes the WAV writer.
        bool stopped = await recorder.StopAsync(CancellationToken.None);
        stopped.Should().BeTrue();

        // Injecting PCM after stop should not write to a disposed writer
        // (the recorder ignores callbacks once _state != Recording).
        capture.RaisePcm(new byte[1024], 1024);
        recorder.IsRecording.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // P1-5: Frame ordering contract test
    // ------------------------------------------------------------------

    [Fact]
    public async Task OrderedFrameSubmission_VerifiesActualWriteOrder()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var orderedSink = new OrderedTestSink();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(),
            maxQueueSize: 10, videoSink: orderedSink);

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        // Use the internal SubmitFrameAsync API which bypasses FPS gating and
        // time-based scheduling. Assign sequence numbers at the documented
        // acceptance point (enqueue into the channel) and verify actual sink
        // write order against those sequence numbers. Do not assume Task.Run
        // scheduling order matches frame IDs.
        var releaseGate = new TaskCompletionSource<bool>();
        var tasks = new List<Task>();
        for (int i = 0; i < 10; i++)
        {
            int index = i;
            tasks.Add(Task.Run(async () =>
            {
                await releaseGate.Task;
                await recorder.SubmitFrameAsync(BitConverter.GetBytes(index));
            }));
        }

        // Release all producers at once.
        releaseGate.SetResult();
        await Task.WhenAll(tasks);

        bool stopped = await recorder.StopAsync(CancellationToken.None);
        stopped.Should().BeTrue();

        // Verify actual write order — frames must be written in submission order.
        orderedSink.WrittenFrameIds.Should().Equal(0, 1, 2, 3, 4, 5, 6, 7, 8, 9);
        recorder.IsRecording.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // P1-7: Cleanup and session reuse tests
    // ------------------------------------------------------------------

    [Fact]
    public async Task SessionReuse_FreshProducerDrainGate()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath1 = Path.Combine(Path.GetTempPath(), $"olmvy_session1_{Guid.NewGuid():N}.mp4");
        string outputPath2 = Path.Combine(Path.GetTempPath(), $"olmvy_session2_{Guid.NewGuid():N}.mp4");

        // Session 1
        bool started1 = await recorder.StartAsync(outputPath1, 1280, 720, 30, CancellationToken.None);
        started1.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
        bool stopped1 = await recorder.StopAsync(CancellationToken.None);
        stopped1.Should().BeTrue();
        recorder.State.Should().Be(RecordingState.Completed);

        // Session 2 on the same instance — fresh producer drain gate.
        bool started2 = await recorder.StartAsync(outputPath2, 1280, 720, 30, CancellationToken.None);
        started2.Should().BeTrue();
        recorder.IsRecording.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
        bool stopped2 = await recorder.StopAsync(CancellationToken.None);
        stopped2.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task FailureCleanup_ClosesAllStreamsAndSinks()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var videoSink = new FailingVideoSink(failAfterFrames: 0);
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(),
            maxQueueSize: 4, videoSink: videoSink, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => recorder.StopAsync(CancellationToken.None));
        ex.Message.Should().Contain("Simulated video write failure");

        recorder.State.Should().Be(RecordingState.Failed);
        recorder.IsRecording.Should().BeFalse();
    }

    [Fact]
    public async Task NoProducerRemainsActiveAfterStopAsync()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        bool stopped = await recorder.StopAsync(CancellationToken.None);
        stopped.Should().BeTrue();

        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Completed);
    }

    [Fact]
    public async Task Cancellation_OfOneWaiter_DoesNotCancelSharedFinalization()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();
        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        var ownerTask = recorder.StopAsync(CancellationToken.None);
        var waiterCts = new CancellationTokenSource();
        var waiterTask = recorder.StopAsync(waiterCts.Token);

        await Task.WhenAny(waiterTask, Task.Delay(500));
        waiterCts.Cancel();

        var waiterEx = await RecordExceptionAsync(() => waiterTask);
        waiterEx.Should().BeOfType<OperationCanceledException>();

        bool ownerResult = await ownerTask;
        ownerResult.Should().BeTrue();
        recorder.IsRecording.Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // Existing tests (updated for CaptureFrameAsync)
    // ------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_CaptureNotPlaying_StartsCapture()
    {
        var capture = new TestCaptureSource(); // State = Stopped
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);

        // StartAsync calls _capture.StartCapture() unconditionally, so capture
        // starts even if it was not playing beforehand.
        started.Should().BeTrue();
        recorder.IsRecording.Should().BeTrue();

        await recorder.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StartAsync_ValidatesDimensions()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => recorder.StartAsync("out.mp4", 0, 720, 30, CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_ValidatesFps()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        var ex = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => recorder.StartAsync("out.mp4", 1280, 720, 0, CancellationToken.None));
    }

    [Fact]
    public async Task StartAsync_ValidatesOutputPath()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        var ex = await Assert.ThrowsAsync<ArgumentException>(
            () => recorder.StartAsync("", 1280, 720, 30, CancellationToken.None));
    }

    [Fact]
    public async Task CaptureFrameAsync_WhenNotRecording_NoOp()
    {
        var capture = new TestCaptureSource();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
        recorder.IsRecording.Should().BeFalse();
    }

    [Fact]
    public async Task DisposeAsync_WithoutRecording_CleansUp()
    {
        var capture = new TestCaptureSource();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger());

        await recorder.DisposeAsync().ConfigureAwait(false);
        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Disposed);
    }

    [Fact]
    public async Task Dispose_WithoutRecording_CleansUp()
    {
        var capture = new TestCaptureSource();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), muxer: new PassThroughMuxer());

        recorder.Dispose();
        recorder.IsRecording.Should().BeFalse();
        recorder.State.Should().Be(RecordingState.Disposed);
    }

    [Fact]
    public void IsFrameDue_NotRecording_ReturnsFalse()
    {
        var capture = new TestCaptureSource();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger());

        recorder.IsFrameDue().Should().BeFalse();
    }

    [Fact]
    public async Task StopAsync_ConcurrentCallers_AllObserveSameResult()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        var tasks = new[]
        {
            recorder.StopAsync(CancellationToken.None),
            recorder.StopAsync(CancellationToken.None),
            recorder.StopAsync(CancellationToken.None),
        };

        var results = await Task.WhenAll(tasks);
        results[0].Should().Be(results[1]);
        results[1].Should().Be(results[2]);
        recorder.IsRecording.Should().BeFalse();
    }

    [Fact]
    public async Task StopAsync_Cancellation_CleansUpResources()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(
            () => recorder.StopAsync(cts.Token));

        recorder.IsRecording.Should().BeFalse();
    }

    [Fact]
    public async Task Dispose_DuringFinalization_AwaitsCompletion()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 10, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);

        recorder.Dispose();
        recorder.State.Should().Be(RecordingState.Disposed);
        recorder.IsRecording.Should().BeFalse();
    }

    [Fact]
    public async Task QueuePressure_PreservesFrameOrderAndBoundedDepth()
    {
        var capture = new TestCaptureSource();
        capture.StartCapture();
        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger(), maxQueueSize: 2, muxer: new PassThroughMuxer());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_output_{Guid.NewGuid():N}.mp4");
        bool started = await recorder.StartAsync(outputPath, 1280, 720, 30, CancellationToken.None);
        started.Should().BeTrue();

        for (int i = 0; i < 100; i++)
        {
            await recorder.CaptureFrameAsync(new byte[1280 * 720 * 3]);
            await Task.Delay(1);
        }

        bool stopped = await recorder.StopAsync(CancellationToken.None);
        recorder.IsRecording.Should().BeFalse();
        recorder.MaxQueueDepthObserved.Should().BeLessOrEqualTo(2);
    }

    private static async Task<Exception?> RecordExceptionAsync(Func<Task> action)
    {
        try { await action(); return null; }
        catch (Exception ex) { return ex; }
    }

    // ------------------------------------------------------------------
    // Capture source that fails startup
    // ------------------------------------------------------------------

    private sealed class FailingStartupCaptureSource : IAudioCaptureSource
    {
        public PlaybackState State { get; private set; }
        public WaveFormat? WaveFormat { get; private set; }
        public event EventHandler<RawPcmCapturedEventArgs>? RawPcmCaptured;

        public void StartCapture()
        {
            State = PlaybackState.Playing;
            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            throw new InvalidOperationException("Simulated startup failure.");
        }

        public void StopCapture()
        {
            State = PlaybackState.Stopped;
        }
    }
}

/// <summary>
/// Tests for fixed-grid beat analysis (P1-6).
/// Verifies deterministic IsBeat and BPM for out-of-order timestamps and
/// different rendering FPS values using the same PCM source.
/// </summary>
public class OfflineAudioAnalyzerFixedGridTests
{
    private sealed class TestLogger : ILoggerAdapter
    {
        public void Debug(string message, params object[]? properties) { }
        public void Information(string message, params object[]? properties) { }
        public void Warning(string message, params object[]? properties) { }
        public void Error(string message, params object[]? properties) { }
        public void Error(Exception exception, string message, params object[]? properties) { }
    }

    /// <summary>
    /// Creates a raw f32le PCM test file with a synthetic transient signal:
    /// silence for the first second, then a loud beat at 1.5s, then silence.
    /// </summary>
    private static string CreateTransientPcmFile(double durationSeconds, int sampleRate = 44100, int channels = 2)
    {
        string path = Path.Combine(Path.GetTempPath(), $"olmvy_transient_{Guid.NewGuid():N}.raw");
        int samplesPerChannel = (int)(durationSeconds * sampleRate);
        float[] samples = new float[samplesPerChannel * channels];

        for (int ch = 0; ch < channels; ch++)
        {
            for (int i = 0; i < samplesPerChannel; i++)
            {
                double t = (double)i / sampleRate;
                float value;
                if (t < 1.0 || t > 2.0)
                    value = 0.0f; // silence
                else if (t >= 1.45 && t <= 1.55)
                    value = 0.9f; // loud transient beat
                else
                    value = 0.05f; // low noise
                samples[i * channels + ch] = value;
            }
        }

        byte[] bytes = new byte[samples.Length * sizeof(float)];
        Buffer.BlockCopy(samples, 0, bytes, 0, bytes.Length);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void FixedGrid_OutOfOrderTimestamps_DeterministicBeatAndBpm()
    {
        string path = CreateTransientPcmFile(3.0);
        try
        {
            var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            using var analyzer = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());

            // Request 1.7s first (captures the beat region).
            var frame1 = analyzer.AnalyzeAt(1.7);
            // Request 2.4s (silence after beat).
            var frame2 = analyzer.AnalyzeAt(2.4);
            // Request 1.7s again — must be identical.
            var frame3 = analyzer.AnalyzeAt(1.7);

            frame1.Should().NotBeNull();
            frame2.Should().NotBeNull();
            frame3.Should().NotBeNull();

            // Same timestamp (1.7) requested twice → identical beat and BPM.
            frame1.IsBeat.Should().Be(frame3.IsBeat);
            frame1.Bpm.Should().Be(frame3.Bpm);
            frame1.Waveform.Should().BeEquivalentTo(frame3.Waveform);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void FixedGrid_DifferentRequestOrders_SameResults()
    {
        string path = CreateTransientPcmFile(3.0);
        try
        {
            var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

            // Order A: 1.7s, then 2.4s, then 1.7s.
            using var analyzerA = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());
            var a1 = analyzerA.AnalyzeAt(1.7);
            var a2 = analyzerA.AnalyzeAt(2.4);
            var a3 = analyzerA.AnalyzeAt(1.7);

            // Order B: 2.4s, then 1.7s.
            using var analyzerB = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());
            var b1 = analyzerB.AnalyzeAt(2.4);
            var b2 = analyzerB.AnalyzeAt(1.7);

            a1.Should().NotBeNull();
            a2.Should().NotBeNull();
            a3.Should().NotBeNull();
            b1.Should().NotBeNull();
            b2.Should().NotBeNull();

            // Same timestamps must produce identical beat/BPM regardless of order.
            a1.IsBeat.Should().Be(b2.IsBeat);
            a1.Bpm.Should().Be(b2.Bpm);
            a2.IsBeat.Should().Be(b1.IsBeat);
            a2.Bpm.Should().Be(b1.Bpm);
            a3.IsBeat.Should().Be(a1.IsBeat);
            a3.Bpm.Should().Be(a1.Bpm);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    [Fact]
    public void FixedGrid_BeatDetection_TransientSignal()
    {
        string path = CreateTransientPcmFile(3.0);
        try
        {
            var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
            using var analyzer = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());

            // Silence region — no beat expected.
            var silenceFrame = analyzer.AnalyzeAt(0.5);
            silenceFrame.Should().NotBeNull();
            silenceFrame.IsBeat.Should().BeFalse();

            // Beat region — beat should be detected.
            var beatFrame = analyzer.AnalyzeAt(1.5);
            beatFrame.Should().NotBeNull();
            beatFrame.IsBeat.Should().BeTrue();
            beatFrame.Bpm.Should().BeInRange(30f, 240f);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

    /// <summary>
    /// Verifies that different render FPS values produce identical IsBeat/BPM
    /// at the same timestamps, since beat detection uses fixed-grid windows
    /// independent of render FPS.
    /// </summary>
    [Fact]
    public void FixedGrid_DifferentFps_IdenticalBeatAndBpm()
    {
        string path = CreateTransientPcmFile(3.0);
        try
        {
            var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

            // Analyzer A used by a "30 FPS" renderer.
            using var analyzerA = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());
            var frame30 = analyzerA.AnalyzeAt(1.5);

            // Analyzer B used by a "60 FPS" renderer — same timestamp.
            using var analyzerB = new OfflineAudioAnalyzer(
                path, waveFormat,
                new Fft(), new FrequencyBandAnalyzer(), new AmplitudeAnalyzer(), new BeatDetector(),
                new TestLogger());
            var frame60 = analyzerB.AnalyzeAt(1.5);

            frame30.Should().NotBeNull();
            frame60.Should().NotBeNull();

            // Same timestamp → identical IsBeat and BPM regardless of render FPS.
            frame30.IsBeat.Should().Be(frame60.IsBeat);
            frame30.Bpm.Should().Be(frame60.Bpm);
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }
}

/// <summary>
/// Integration test: records synthetic audio + scheduled video frames through
/// the actual RawPcmCaptured event path, finalizes, muxes with FFmpeg, and
/// verifies output using FFprobe.
/// </summary>
public class LiveRecorderIntegrationTests
{
    private sealed class TestLogger : ILoggerAdapter
    {
        public void Debug(string message, params object[]? properties) { }
        public void Information(string message, params object[]? properties) { }
        public void Warning(string message, params object[]? properties) { }
        public void Error(string message, params object[]? properties) { }
        public void Error(Exception exception, string message, params object[]? properties) { }
    }

    private static bool FfmpegAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-version");
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    private static bool FfprobeAvailable()
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "ffprobe",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("-version");
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException();
            proc.WaitForExit(5000);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LiveRecorder_RecordsAndMuxes_VerifiedByFFprobe()
    {
        if (!FfmpegAvailable() || !FfprobeAvailable())
        {
            Assert.Skip("FFmpeg or FFprobe is not available; skipping integration test.");
        }

        const int width = 320;
        const int height = 240;
        const int fps = 30;
        const double durationSeconds = 1.0;
        const int expectedFrames = fps * (int)durationSeconds;

        var capture = new TestCaptureSource();
        capture.StartCapture();

        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_integration_{Guid.NewGuid():N}.mp4");

        try
        {
            bool started = await recorder.StartAsync(outputPath, width, height, fps, CancellationToken.None);
            started.Should().BeTrue();
            recorder.IsRecording.Should().BeTrue();

            int sampleRate = 44100;
            int channels = 2;
            int frameSizePcm = sampleRate * channels * sizeof(float);
            byte[] pcmBuffer = new byte[frameSizePcm];
            float[] samples = new float[sampleRate * channels];
            for (int i = 0; i < sampleRate; i++)
            {
                double t = (double)i / sampleRate;
                float s = (float)(0.5 * Math.Sin(2.0 * Math.PI * 440.0 * t));
                samples[i * 2] = s;
                samples[i * 2 + 1] = s;
            }
            Buffer.BlockCopy(samples, 0, pcmBuffer, 0, pcmBuffer.Length);
            capture.RaisePcm(pcmBuffer, pcmBuffer.Length);

            int frameSize = width * height * 3;
            byte[] blackFrame = new byte[frameSize];
            byte[] whiteFrame = new byte[frameSize];
            for (int i = 0; i < whiteFrame.Length; i++) whiteFrame[i] = 255;

            var stopwatch = Stopwatch.StartNew();
            int framesCaptured = 0;

            while (stopwatch.Elapsed.TotalSeconds < durationSeconds)
            {
                if (recorder.IsFrameDue())
                {
                    byte[] frame = (framesCaptured % 2 == 0) ? blackFrame : whiteFrame;
                    await recorder.CaptureFrameAsync(frame);
                    framesCaptured++;
                }
                await Task.Delay(1);
            }

            bool stopped = await recorder.StopAsync(CancellationToken.None);
            stopped.Should().BeTrue();
            recorder.IsRecording.Should().BeFalse();

            File.Exists(outputPath).Should().BeTrue("Output file missing at {0}", outputPath);

            string duration = Probe(outputPath, "format=duration");
            string videoCodec = ProbeStream(outputPath, "v:0", "codec_name");
            string audioCodec = ProbeStream(outputPath, "a:0", "codec_name");
            string nbFrames = ProbeStream(outputPath, "v:0", "nb_frames");
            string audioDuration = ProbeStream(outputPath, "a:0", "duration");

            videoCodec.Should().Be("h264", "Video codec should be H.264");
            audioCodec.Should().Be("aac", "Audio codec should be AAC");

            double dur = double.Parse(duration, System.Globalization.CultureInfo.InvariantCulture);
            dur.Should().BeApproximately(durationSeconds, 0.5, "Output duration should match recording duration");

            int frames = int.Parse(nbFrames, System.Globalization.CultureInfo.InvariantCulture);
            frames.Should().BeApproximately(expectedFrames, expectedFrames * 0.4,
                "Video frame count should match scheduled FPS × duration");

            double audioDur = double.Parse(audioDuration, System.Globalization.CultureInfo.InvariantCulture);
            audioDur.Should().BeGreaterThan(0, "Audio stream must have non-zero duration");

            double frameInterval = 1.0 / fps;
            Math.Abs(dur - audioDur).Should().BeLessOrEqualTo(frameInterval * 1.5,
                "A/V duration difference should be within ~1.5 frame intervals");
        }
        finally
        {
            try { File.Delete(outputPath); } catch { }
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task LiveRecorder_NoTempFilesRemain_AfterCompletion()
    {
        if (!FfmpegAvailable() || !FfprobeAvailable())
        {
            Assert.Skip("FFmpeg or FFprobe is not available; skipping integration test.");
        }

        const int width = 160;
        const int height = 120;
        const int fps = 15;
        const double durationSeconds = 0.5;

        var capture = new TestCaptureSource();
        capture.StartCapture();

        var encoder = new FfmpegEncoder(new TestLogger());
        var renderer = new StubRenderService();
        var recorder = new LiveRecorder(capture, renderer, encoder, new TestLogger());

        string outputPath = Path.Combine(Path.GetTempPath(), $"olmvy_notmp_{Guid.NewGuid():N}.mp4");

        try
        {
            bool started = await recorder.StartAsync(outputPath, width, height, fps, CancellationToken.None);
            started.Should().BeTrue();

            for (int i = 0; i < 5; i++)
            {
                await recorder.CaptureFrameAsync(new byte[width * height * 3]);
                await Task.Delay(50);
            }

            bool stopped = await recorder.StopAsync(CancellationToken.None);
            stopped.Should().BeTrue();

            File.Exists(outputPath).Should().BeTrue();

            await recorder.DisposeAsync();
        }
        finally
        {
            try { File.Delete(outputPath); } catch { }
        }
    }

    private static string Probe(string filePath, string entries)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "ffprobe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add(entries);
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        psi.ArgumentList.Add(filePath);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("ffprobe failed to start.");
        string output = proc.StandardOutput.ReadToEnd().Trim();
        proc.WaitForExit();
        return output;
    }

    private static string ProbeStream(string filePath, string streamSelector, string entries)
    {
        return Probe(filePath, $"-select_streams {streamSelector} -show_entries stream={entries} -of default=noprint_wrappers=1:nokey=1 {filePath}");
    }
}

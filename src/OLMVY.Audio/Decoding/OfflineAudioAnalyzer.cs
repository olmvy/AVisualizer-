namespace OLMVY.Audio.Decoding;

using NAudio.Wave;
using OLMVY.Core.Audio;
using OLMVY.Core.Analysis;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

/// <summary>
/// Provides deterministic, timestamp-based audio analysis for export.
/// Reads PCM samples directly from the decoded temp file without requiring
/// playback to be active. Timestamp T always produces the same analysis frame
/// for the same source file.
///
/// Beat detection uses exact sample-offset checkpoints with a FIXED analysis
/// grid: all beat-detector state advancement uses the same window boundaries
/// (fixed hop), independent of the requested AnalyzeAt timestamp or render FPS.
/// AnalyzeAt obtains the target visual/audio data separately from the fixed
/// beat-analysis timeline. Checkpoints store the next fixed-grid analysis
/// position; replay never changes window segmentation based on the requested
/// timestamp.
///
/// Thread-safe: AnalyzeAt can be called concurrently from multiple threads.
/// </summary>
public sealed class OfflineAudioAnalyzer : IDisposable
{
    /// <summary>
    /// Fixed analysis hop in samples. All beat-detector state advancement uses
    /// this same window size, independent of render FPS or requested timestamp.
    /// 1024 samples at 44.1kHz ≈ 23.2ms per analysis frame.
    /// </summary>
    private const int FixedAnalysisHopSamples = 1024;

    private readonly IFftAnalyzer _fftAnalyzer;
    private readonly IFrequencyBandAnalyzer _bandAnalyzer;
    private readonly IAmplitudeAnalyzer _amplitudeAnalyzer;
    private readonly IBeatDetector _beatDetector;
    private readonly ILoggerAdapter _logger;
    private readonly string _tempPcmPath;
    private readonly WaveFormat _waveFormat;
    private readonly int _sampleRate;
    private readonly int _channels;
    private readonly int _bytesPerSample;
    private readonly int _frameSize; // bytes per PCM frame (all channels)
    private readonly double _durationSeconds;
    private readonly long _fileLength;
    private readonly long _fileFrameCount; // total PCM frames in file
    private readonly object _lock = new();

    // Exact checkpoints: fixed-grid index -> BeatDetectorCheckpoint.
    // Grid index = sampleOffset / FixedAnalysisHopSamples.
    private readonly SortedList<long, BeatDetectorCheckpoint> _beatCheckpoints = new();

    // Shared open file handle for replay — avoids reopening on every call.
    private FileStream? _replayStream;
    private bool _disposed;

    public OfflineAudioAnalyzer(
        string tempPcmPath,
        WaveFormat waveFormat,
        IFftAnalyzer fftAnalyzer,
        IFrequencyBandAnalyzer bandAnalyzer,
        IAmplitudeAnalyzer amplitudeAnalyzer,
        IBeatDetector beatDetector,
        ILoggerAdapter logger)
    {
        _tempPcmPath = tempPcmPath;
        _waveFormat = waveFormat;
        _fftAnalyzer = fftAnalyzer;
        _bandAnalyzer = bandAnalyzer;
        _amplitudeAnalyzer = amplitudeAnalyzer;
        _beatDetector = beatDetector;
        _logger = logger;

        _sampleRate = waveFormat.SampleRate;
        _channels = waveFormat.Channels;
        _bytesPerSample = waveFormat.WaveFormatTag == WaveFormatEncoding.IeeeFloat ? 4 : 2;
        _frameSize = _bytesPerSample * _channels;

        var fileInfo = new FileInfo(tempPcmPath);
        _fileLength = fileInfo.Length;
        _fileFrameCount = _fileLength / _frameSize;
        _durationSeconds = (double)_fileFrameCount / _sampleRate;
    }

    /// <summary>
    /// Gets the total duration of the audio in seconds.
    /// </summary>
    public double DurationSeconds => _durationSeconds;

    /// <summary>
    /// Seeks to the given timestamp and returns the AudioFrame at that position.
    /// Deterministic: the same timestamp always returns the same frame, regardless
    /// of the order or history of previous AnalyzeAt() calls.
    ///
    /// Beat detection state is reconstructed from exact fixed-grid checkpoints:
    /// the analyzer restores the nearest checkpoint at or before the requested
    /// position, advances the detector along the fixed grid to that position,
    /// then reads the target analysis window separately from the beat timeline.
    /// Checkpoints store the next fixed-grid position; replay never changes
    /// window segmentation based on the requested timestamp.
    /// </summary>
    public AudioFrame? AnalyzeAt(double timestampSeconds, int windowSamples = FixedAnalysisHopSamples)
    {
        lock (_lock)
        {
            if (_disposed) return null;

            // Clamp timestamp to valid range.
            if (timestampSeconds < 0) timestampSeconds = 0;
            if (timestampSeconds >= _durationSeconds)
                timestampSeconds = Math.Max(0, _durationSeconds - 0.01);
            if (timestampSeconds < 0) timestampSeconds = 0;

            // Compute target sample index for this timestamp, aligned to frameSize.
            long targetSampleIndex = (long)(timestampSeconds * _sampleRate);
            if (targetSampleIndex < 0) targetSampleIndex = 0;
            if (targetSampleIndex >= _fileFrameCount) targetSampleIndex = _fileFrameCount - 1;

            // Read the target analysis window (channel 0, de-interleaved) for
            // visual data (FFT, bands, RMS, peak, waveform). This window is
            // independent of the beat-detector timeline.
            float[] samples = ReadSamplesAt(targetSampleIndex, windowSamples);
            if (samples.Length == 0) return null;

            long targetGridIndex = targetSampleIndex / FixedAnalysisHopSamples;

            // Reconstruct beat detector state deterministically from fixed-grid
            // checkpoints, advancing strictly along the grid to the target grid
            // index. After replay, detector state represents cells 0 through
            // targetGridIndex - 1 having been processed.
            ReplayBeatDetectorStateToGridIndex(targetGridIndex);

            // Advance the detector ONE fixed-grid step at the target grid
            // position. This is the fixed-grid detection that produces IsBeat
            // and BPM for this timestamp. Only fixed-grid windows ever feed
            // the stateful beat detector — never arbitrary render-FPS windows.
            long gridSampleOffset = targetGridIndex * FixedAnalysisHopSamples;
            bool beat = false;
            float bpm = 0f;
            if (gridSampleOffset < _fileFrameCount)
            {
                float[] gridSamples = ReadSamplesAt(gridSampleOffset, FixedAnalysisHopSamples);
                if (gridSamples.Length > 0)
                {
                    var (gridRms, _) = _amplitudeAnalyzer.Analyze(gridSamples);
                    double gridTimeSeconds = gridSampleOffset / (double)_sampleRate;
                    beat = _beatDetector.Detect(gridSamples, gridRms, gridTimeSeconds, out bpm);
                }
            }

            // Analyze the target visual window independently (RMS, peak, FFT,
            // bands, waveform). This window does not affect beat-detector state.
            var (rms, peak) = _amplitudeAnalyzer.Analyze(samples);
            float[] spectrum = _fftAnalyzer.ComputeMagnitude(samples);
            var bands = _bandAnalyzer.Analyze(spectrum, _sampleRate, samples.Length);

            // Cache a checkpoint at the exact next fixed-grid index, storing
            // the detector state after processing the target grid cell. The
            // NextSampleOffset is the exact PCM offset of the next cell to
            // process — never a floored timestamp.
            long nextGridIndex = targetGridIndex + 1;
            CacheCheckpoint(nextGridIndex);

            return new AudioFrame
            {
                TimestampSeconds = timestampSeconds,
                SubBass = bands.SubBass,
                Bass = bands.Bass,
                LowMid = bands.LowMid,
                Mid = bands.Mid,
                HighMid = bands.HighMid,
                Treble = bands.Treble,
                RMS = rms,
                Peak = peak,
                IsBeat = beat,
                Bpm = bpm,
                Spectrum = spectrum,
                Waveform = samples,
            };
        }
    }

    /// <summary>
    /// Reads a window of PCM samples (channel 0, de-interleaved) starting at the
    /// given sample index. Returns up to count samples.
    /// </summary>
    private float[] ReadSamplesAt(long startSampleIndex, int count)
    {
        if (startSampleIndex < 0) startSampleIndex = 0;
        if (startSampleIndex >= _fileFrameCount) return Array.Empty<float>();

        long availableFrames = _fileFrameCount - startSampleIndex;
        int framesToRead = (int)Math.Min(availableFrames, count);
        int bytesToRead = framesToRead * _frameSize;

        EnsureReplayStreamOpen();
        _replayStream!.Position = startSampleIndex * _frameSize;
        byte[] buffer = new byte[bytesToRead];
        int read = _replayStream.Read(buffer, 0, bytesToRead);
        if (read <= 0) return Array.Empty<float>();

        int samplesRead = read / _frameSize;
        float[] samples = new float[samplesRead];
        for (int i = 0; i < samplesRead; i++)
        {
            int baseOffset = i * _frameSize;
            float sample;
            if (_waveFormat.WaveFormatTag == WaveFormatEncoding.IeeeFloat)
            {
                sample = BitConverter.ToSingle(buffer, baseOffset);
            }
            else
            {
                short raw = BitConverter.ToInt16(buffer, baseOffset);
                sample = raw / 32768.0f;
            }
            samples[i] = sample;
        }
        return samples;
    }

    /// <summary>
    /// Ensures the shared replay file stream is opened exactly once.
    /// </summary>
    private void EnsureReplayStreamOpen()
    {
        if (_replayStream == null)
        {
            _replayStream = new FileStream(_tempPcmPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
    }

    /// <summary>
    /// Replays beat detector state deterministically up to the given fixed-grid
    /// index. Restores the nearest cached checkpoint at or before the target
    /// grid index, then advances the detector frame-by-frame along the fixed
    /// grid to that index. Because checkpoints store exact grid positions and
    /// immutable state snapshots, state restoration is correct: no grid cell is
    /// processed twice, and no future state is restored for an earlier request.
    /// </summary>
    private void ReplayBeatDetectorStateToGridIndex(long targetGridIndex)
    {
        // Find the latest checkpoint at or before the target grid index.
        long resumeGridIndex = 0;
        BeatDetectorCheckpoint? resumeCheckpoint = null;
        lock (_lock)
        {
            foreach (var kvp in _beatCheckpoints)
            {
                if (kvp.Key <= targetGridIndex)
                {
                    resumeGridIndex = kvp.Key;
                    resumeCheckpoint = kvp.Value;
                }
                else
                {
                    break;
                }
            }
        }

        // Restore checkpoint state (or reset if none).
        if (resumeCheckpoint != null)
        {
            _beatDetector.RestoreState(resumeCheckpoint.DetectorState);
        }
        else
        {
            _beatDetector.Reset();
        }

        // Advance the detector frame-by-frame along the fixed grid from
        // resumeGridIndex to targetGridIndex.
        for (long gridIndex = resumeGridIndex; gridIndex < targetGridIndex; gridIndex++)
        {
            long sampleOffset = gridIndex * FixedAnalysisHopSamples;
            if (sampleOffset >= _fileFrameCount) break;

            float[] samples = ReadSamplesAt(sampleOffset, FixedAnalysisHopSamples);
            if (samples.Length == 0) break;

            var (rms, _) = _amplitudeAnalyzer.Analyze(samples);
            double frameTimeSeconds = sampleOffset / (double)_sampleRate;
            _beatDetector.Detect(samples, rms, frameTimeSeconds, out _);
        }
    }

    /// <summary>
    /// Caches a checkpoint at the exact fixed-grid index, storing the current
    /// beat-detector state and the time it represents. Storing under the exact
    /// grid index (not a floored timestamp) ensures that restoring a checkpoint
    /// always resumes from the correct fixed-grid position and detector state.
    /// </summary>
    private void CacheCheckpoint(long nextGridIndex)
    {
        lock (_lock)
        {
            if (!_beatCheckpoints.ContainsKey(nextGridIndex))
            {
                double nextTimeSeconds = nextGridIndex * FixedAnalysisHopSamples / (double)_sampleRate;
                _beatCheckpoints[nextGridIndex] = new BeatDetectorCheckpoint(
                    nextGridIndex,
                    nextTimeSeconds,
                    _beatDetector.SnapshotState());
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        try
        {
            _replayStream?.Dispose();
        }
        catch { }
        _replayStream = null;
    }
}

namespace OLMVY.Audio.Capture;

using NAudio.CoreAudioApi;
using NAudio.Wave;
using OLMVY.Core.Audio;
using OLMVY.Core.Analysis;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using System;
using System.Linq;

/// <summary>
/// Event arguments for raw PCM data captured from WASAPI loopback.
/// </summary>
public sealed class RawPcmCapturedEventArgs : EventArgs
{
    public byte[] Buffer { get; }
    public int BytesRecorded { get; }
    public WaveFormat WaveFormat { get; }

    public RawPcmCapturedEventArgs(byte[] buffer, int bytesRecorded, WaveFormat waveFormat)
    {
        Buffer = buffer;
        BytesRecorded = bytesRecorded;
        WaveFormat = waveFormat;
    }
}

/// <summary>
/// Captures system audio using Windows WASAPI loopback capture.
/// Runs on a dedicated capture thread and never blocks the UI or render threads.
/// </summary>
public sealed class WasapiLoopbackCaptureService : IAudioSourceService, IAudioCaptureSource, IDisposable
{
    private readonly ILoggerAdapter _logger;
    private readonly IFftAnalyzer _fftAnalyzer;
    private readonly IFrequencyBandAnalyzer _bandAnalyzer;
    private readonly IAmplitudeAnalyzer _amplitudeAnalyzer;
    private readonly IBeatDetector _beatDetector;
    private readonly ISmoother _smoother;

    private WasapiLoopbackCapture? _wasapiCapture;
    private MMDevice? _captureDevice;
    private readonly float[] _ringBuffer = new float[8192];
    private int _ringWritePos;
    private int _channelCount;
    private int _sampleRate;
    private bool _disposed;

    public event EventHandler<AudioFrame>? FrameReady;
    public event EventHandler? DeviceDisconnected;
    public event EventHandler? SilenceDetected;
    public event EventHandler<RawPcmCapturedEventArgs>? RawPcmCaptured;

    /// <summary>
    /// The device's native mix format (sample rate, channels, encoding).
    /// </summary>
    public WaveFormat? WaveFormat => _wasapiCapture?.WaveFormat;

    public AudioSourceMode CurrentMode => AudioSourceMode.LiveLoopback;
    public PlaybackState State { get; private set; } = PlaybackState.Stopped;
    public double PositionSeconds { get; private set; }
    public double DurationSeconds => 0; // live capture has no fixed duration
    public float Volume { get; set; } = 1.0f;

    public WasapiLoopbackCaptureService(
        ILoggerAdapter logger,
        IFftAnalyzer fftAnalyzer,
        IFrequencyBandAnalyzer bandAnalyzer,
        IAmplitudeAnalyzer amplitudeAnalyzer,
        IBeatDetector beatDetector,
        ISmoother smoother)
    {
        _logger = logger;
        _fftAnalyzer = fftAnalyzer;
        _bandAnalyzer = bandAnalyzer;
        _amplitudeAnalyzer = amplitudeAnalyzer;
        _beatDetector = beatDetector;
        _smoother = smoother;
    }

    public void LoadFile(string filePath) => throw new NotSupportedException("Use file playback service for files.");

    public void Play()
    {
        if (State == PlaybackState.Playing) return;
        StartCapture();
        State = PlaybackState.Playing;
    }

    public void Pause()
    {
        if (State != PlaybackState.Playing) return;
        StopCapture();
        State = PlaybackState.Paused;
    }

    public void Stop()
    {
        StopCapture();
        State = PlaybackState.Stopped;
        PositionSeconds = 0;
    }

    public void Seek(double seconds) => throw new NotSupportedException("Live loopback cannot seek.");

    public void SetVolume(float volume) => Volume = Math.Clamp(volume, 0f, 1f);

    public void SwitchToLiveLoopback(string? deviceId = null)
    {
        Stop();
        StartCapture(deviceId);
        State = PlaybackState.Playing;
    }

    public void SwitchToFile(string filePath) => throw new NotSupportedException("Use file playback service for files.");

    public void StartCapture(string? deviceId = null)
    {
        try
        {
            var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            MMDevice? target = null;

            // Resolve the target device: explicit selection first, then the Windows default
            // render device, then fall back to the first active endpoint.
            if (!string.IsNullOrEmpty(deviceId))
                target = devices.FirstOrDefault(d => d.ID == deviceId);

            if (target == null)
                target = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);

            if (target == null)
                target = devices.FirstOrDefault();

            if (target == null)
            {
                _logger.Warning("No WASAPI output device found for loopback capture.");
                return;
            }

            _captureDevice = target;

            // In NAudio 2.2.1, WasapiLoopbackCapture is in the NAudio.Wave namespace.
            // WaveFormat is read-only and provides the device's native mix format.
            _wasapiCapture = new WasapiLoopbackCapture(target);
            _wasapiCapture.DataAvailable += OnDataAvailable;
            _wasapiCapture.RecordingStopped += OnRecordingStopped;
            _wasapiCapture.StartRecording();

            var waveFormat = _wasapiCapture.WaveFormat;
            _sampleRate = waveFormat.SampleRate;
            _channelCount = waveFormat.Channels;
            _logger.Information("WASAPI loopback capture started on {Device} ({SampleRate} Hz, {Channels} ch, {Encoding}).",
                target.FriendlyName ?? target.ID, waveFormat.SampleRate, waveFormat.Channels, waveFormat.Encoding);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to start WASAPI loopback capture.");
            State = PlaybackState.Stopped;
        }
    }

    public void StopCapture()
    {
        try
        {
            if (_wasapiCapture != null)
            {
                _wasapiCapture.StopRecording();
                _wasapiCapture.DataAvailable -= OnDataAvailable;
                _wasapiCapture.RecordingStopped -= OnRecordingStopped;
                _wasapiCapture.Dispose();
                _wasapiCapture = null;
            }
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error stopping capture.");
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        try
        {
            var waveFormat = _wasapiCapture?.WaveFormat;
            if (waveFormat == null) return;

            // Raise raw PCM event for live recording consumers.
            RawPcmCaptured?.Invoke(this, new RawPcmCapturedEventArgs(e.Buffer, e.BytesRecorded, waveFormat));

            // Handle IEEE float and 16-bit PCM device formats.
            int bytesPerSample = waveFormat.WaveFormatTag == WaveFormatEncoding.IeeeFloat ? 4 : 2;
            int frameSize = bytesPerSample * _channelCount; // bytes per frame (all channels)
            int frames = e.BytesRecorded / frameSize;

            // De-interleave: write only channel 0 (left) to the ring buffer for mono analysis.
            // This preserves correct timing (duration = frames / sampleRate, not samples / sampleRate).
            for (int f = 0; f < frames; f++)
            {
                float sample;
                int baseOffset = f * frameSize;
                if (waveFormat.WaveFormatTag == WaveFormatEncoding.IeeeFloat)
                {
                    sample = BitConverter.ToSingle(e.Buffer, baseOffset);
                }
                else
                {
                    short raw = BitConverter.ToInt16(e.Buffer, baseOffset);
                    sample = raw / 32768.0f;
                }

                _ringBuffer[_ringWritePos] = sample;
                _ringWritePos = (_ringWritePos + 1) % _ringBuffer.Length;
            }

            // Duration = frames / sampleRate (correct for multichannel interleaved data).
            PositionSeconds += frames / (double)_sampleRate;

            // Build an AudioFrame from the latest window of the ring buffer.
            var frame = BuildFrame(_sampleRate);
            FrameReady?.Invoke(this, frame);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error processing captured audio data.");
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        if (e.Exception != null)
        {
            _logger.Error(e.Exception, "WASAPI capture stopped due to error.");
            DeviceDisconnected?.Invoke(this, EventArgs.Empty);
        }
    }

    private AudioFrame BuildFrame(int sampleRate)
    {
        // Take a snapshot window from the ring buffer (most recent 1024 samples).
        int window = Math.Min(1024, _ringBuffer.Length);
        float[] windowSamples = new float[window];
        for (int i = 0; i < window; i++)
        {
            int idx = (_ringWritePos - window + i + _ringBuffer.Length) % _ringBuffer.Length;
            windowSamples[i] = _ringBuffer[idx];
        }

        var (rms, peak) = _amplitudeAnalyzer.Analyze(windowSamples);
        float[] spectrum = _fftAnalyzer.ComputeMagnitude(windowSamples);
        var bands = _bandAnalyzer.Analyze(spectrum, sampleRate, window);
        bool beat = _beatDetector.Detect(windowSamples, rms, PositionSeconds, out float bpm);

        return new AudioFrame
        {
            TimestampSeconds = PositionSeconds,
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
            Waveform = windowSamples,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _disposed = true;
    }
}

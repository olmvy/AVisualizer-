namespace OLMVY.Audio.Playback;

using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using OLMVY.Core.Audio;
using OLMVY.Core.Analysis;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Audio.Decoding;
using PlaybackState = OLMVY.Core.Interfaces.PlaybackState;
using System;
using System.IO;

/// <summary>
/// WASAPI playback engine for local audio files.
/// Uses a tee architecture: two independent FileStreams read from the same decoded PCM
/// temp file - one for playback via WASAPI output device, one for analysis via PullFrame.
/// Neither consumer blocks the other; neither shares stream position.
/// </summary>
public sealed class WasapiPlaybackEngine : IAudioSourceService, IDisposable
{
    private readonly ILoggerAdapter _logger;
    private readonly IFftAnalyzer _fftAnalyzer;
    private readonly IFrequencyBandAnalyzer _bandAnalyzer;
    private readonly IAmplitudeAnalyzer _amplitudeAnalyzer;
    private readonly IBeatDetector _beatDetector;
    private readonly ISmoother _smoother;

    private IWavePlayer? _outputDevice;
    private WaveStream? _playbackStream;
    private WaveStream? _analysisStream;
    private SampleChannel? _sampleChannel;
    private readonly byte[] _readBuffer = new byte[4096 * sizeof(float)];
    private string? _tempPcmPath;
    private bool _disposed;

    // Bytes already consumed from the analysis stream. Tracks analysis progress
    // independently of playback so PullFrame() only reads newly-played data.
    private long _analysisBytesRead;

    public event EventHandler<AudioFrame>? FrameReady;
    public event EventHandler? PlaybackStopped;

    public AudioSourceMode CurrentMode => AudioSourceMode.File;
    public PlaybackState State { get; private set; } = PlaybackState.Stopped;

    /// <summary>
    /// Actual playback position derived from the playback stream position, not
    /// from analysis reads. Accounts for the output device's buffering because
    /// the stream position reflects what WASAPI has pulled.
    /// </summary>
    public double PositionSeconds
    {
        get
        {
            if (_playbackStream != null)
                return _playbackStream.Position / (44100.0 * 2 * sizeof(float));
            return 0;
        }
    }

    public double DurationSeconds => _playbackStream?.TotalTime.TotalSeconds ?? 0;

    public float Volume
    {
        get => _sampleChannel?.Volume ?? 1.0f;
        set
        {
            float clamped = Math.Clamp(value, 0f, 1f);
            if (_sampleChannel != null)
                _sampleChannel.Volume = clamped;
        }
    }

    public WasapiPlaybackEngine(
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

    public void LoadFile(string filePath)
    {
        Stop();
        try
        {
            // Decode to a temporary raw f32le PCM file.
            _tempPcmPath = FfmpegDecoder.DecodeToTempFile(filePath);
            var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);

            // Open TWO independent streams from the same temp file:
            // one for playback, one for analysis. They do not share position.
            _playbackStream = new RawPcmWaveStream(_tempPcmPath, waveFormat);
            _analysisStream = new RawPcmWaveStream(_tempPcmPath, waveFormat);
            _analysisBytesRead = 0;

            // Playback path: stream → SampleChannel → WasapiOut.
            _sampleChannel = new SampleChannel(_playbackStream, true);
            _sampleChannel.Volume = 1.0f;
            _outputDevice = new WasapiOut(AudioClientShareMode.Shared, false, 100);
            _outputDevice.Init(_sampleChannel);
            _outputDevice.PlaybackStopped += OnPlaybackStopped;

            State = PlaybackState.Stopped;
            _logger.Information("Loaded audio file: {File}.", filePath);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to load audio file: {File}.", filePath);
            throw;
        }
    }

    public void Play()
    {
        if (State == PlaybackState.Playing) return;
        if (_outputDevice == null) throw new InvalidOperationException("No file loaded.");
        _outputDevice.Play();
        State = PlaybackState.Playing;
    }

    public void Pause()
    {
        if (State != PlaybackState.Playing) return;
        _outputDevice?.Pause();
        State = PlaybackState.Paused;
    }

    public void Stop()
    {
        _outputDevice?.Stop();
        State = PlaybackState.Stopped;
        if (_analysisStream != null)
        {
            _analysisStream.Position = 0;
            _analysisBytesRead = 0;
        }
    }

    public void Seek(double seconds)
    {
        if (_playbackStream == null || _analysisStream == null) return;
        long byteOffset = (long)(seconds * 44100.0 * 2 * sizeof(float));
        byteOffset = Math.Clamp(byteOffset, 0, _playbackStream.Length - 1);
        _playbackStream.Position = byteOffset;
        _analysisStream.Position = byteOffset;
        _analysisBytesRead = byteOffset;
    }

    public void SetVolume(float volume) => Volume = volume;

    public void SwitchToLiveLoopback(string? deviceId = null) => throw new NotSupportedException("Use capture service for live mode.");
    public void SwitchToFile(string filePath) => LoadFile(filePath);

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        State = PlaybackState.Stopped;
        PlaybackStopped?.Invoke(this, EventArgs.Empty);
    }

    // Called periodically by the analysis host to pull frames during playback.
    // Reads from the independent analysis stream only the data that playback has
    // already consumed, keeping analysis in sync with the actual playback timeline.
    // Stereo frame accounting: interleaved float samples -> frames = samples / 2.
    public AudioFrame? PullFrame()
    {
        if (_analysisStream == null || _playbackStream == null || State != PlaybackState.Playing)
            return null;

        // Determine how much data playback has consumed that we haven't analyzed yet.
        long playbackPosition = _playbackStream.Position;
        long bytesToAnalyze = playbackPosition - _analysisBytesRead;
        if (bytesToAnalyze <= 0) return null;

        // Read only the newly-played data, bounded by our read buffer.
        int bytesToRead = (int)Math.Min(bytesToAnalyze, _readBuffer.Length);
        int bytesRead = _analysisStream.Read(_readBuffer, 0, bytesToRead);
        if (bytesRead <= 0) return null;

        _analysisBytesRead += bytesRead;

        int samplesRead = bytesRead / sizeof(float);
        int framesRead = samplesRead / 2; // interleaved stereo: frames = samples / 2

        // Timestamp from the actual playback stream position, not analysis read count.
        double timestampSeconds = playbackPosition / (44100.0 * 2 * sizeof(float));

        float[] samples = new float[samplesRead];
        Buffer.BlockCopy(_readBuffer, 0, samples, 0, bytesRead);

        var (rms, peak) = _amplitudeAnalyzer.Analyze(samples);
        float[] spectrum = _fftAnalyzer.ComputeMagnitude(samples);
        var bands = _bandAnalyzer.Analyze(spectrum, 44100, samplesRead);
        bool beat = _beatDetector.Detect(samples, rms, timestampSeconds, out float bpm);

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

    public void Dispose()
    {
        if (_disposed) return;
        Stop();
        _sampleChannel = null;
        _playbackStream?.Dispose();
        _analysisStream?.Dispose();
        _outputDevice?.Dispose();

        // Delete the temp PCM file if it still exists.
        if (_tempPcmPath != null)
        {
            try { File.Delete(_tempPcmPath); } catch { }
        }

        _disposed = true;
    }
}

namespace OLMVY.Audio;

using OLMVY.Core.Audio;
using OLMVY.Core.Analysis;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Audio.Playback;
using OLMVY.Audio.Capture;
using System;
using System.Threading;

/// <summary>
/// Aggregates the audio engine: file playback and live loopback capture, exposing a unified
/// audio source service and analysis service to the application.
///
/// Audio flow:
///   Audio Source -> Audio Samples -> AudioAnalyzer -> Latest AudioFrame -> Visualizer
///
/// File playback and live loopback each produce samples independently.
/// Analysis never blocks playback; rendering never blocks analysis.
/// </summary>
public sealed class AudioEngine : IAudioSourceService, IAudioAnalysisService, IDisposable
{
    private readonly WasapiPlaybackEngine _playback;
    private readonly WasapiLoopbackCaptureService _capture;
    private readonly AudioAnalyzer _analyzer;
    private readonly ILoggerAdapter _logger;
    private IAudioSourceService _active;
    private AudioFrame _currentFrame = AudioFrame.Empty;
    private Timer? _analysisTimer;
    private readonly object _timerLock = new();

    public IAudioSourceService Active => _active;
    public AudioSourceMode CurrentMode => _active.CurrentMode;
    public PlaybackState State => _active.State;
    public double PositionSeconds => _active.PositionSeconds;
    public double DurationSeconds => _active.DurationSeconds;
    public float Volume { get => _active.Volume; set => _active.SetVolume(value); }

    /// <summary>Latest analyzed audio frame; AudioFrame.Empty if no audio is active.</summary>
    public AudioFrame CurrentFrame => _currentFrame;

    public event EventHandler<AudioFrame>? FrameReady;
    public event EventHandler<PlaybackState>? StateChanged;

    public AudioEngine(
        WasapiPlaybackEngine playback,
        WasapiLoopbackCaptureService capture,
        AudioAnalyzer analyzer,
        ILoggerAdapter logger)
    {
        _playback = playback;
        _capture = capture;
        _analyzer = analyzer;
        _logger = logger;
        _active = playback;

        // Wire playback analysis: PullFrame produces frames during file playback.
        // The timer (started on Play) periodically pulls frames and raises FrameReady.
        playback.FrameReady += (s, f) => { _currentFrame = f; FrameReady?.Invoke(this, f); };
        // Wire live capture analysis: capture service already produces fully analyzed
        // AudioFrames. Pass them through without re-analysis to avoid double-processing
        // through the BeatDetector.
        capture.FrameReady += (s, f) =>
        {
            _currentFrame = f ?? AudioFrame.Empty;
            FrameReady?.Invoke(this, _currentFrame);
        };
    }

    public void LoadFile(string filePath)
    {
        Stop();
        _playback.LoadFile(filePath);
        _active = _playback;
    }

    public void Play()
    {
        _active.Play();
        StateChanged?.Invoke(this, State);
        if (_active is WasapiPlaybackEngine)
            StartAnalysisTimer();
    }

    public void Pause()
    {
        _active.Pause();
        StateChanged?.Invoke(this, State);
        StopAnalysisTimer();
    }

    public void Stop()
    {
        _active.Stop();
        StateChanged?.Invoke(this, State);
        StopAnalysisTimer();
    }

    public void Seek(double seconds)
    {
        _active.Seek(seconds);
        StateChanged?.Invoke(this, State);
    }

    /// <summary>
    /// Pulls the next audio frame for analysis at the current position.
    /// Only supported during file playback; returns AudioFrame.Empty during live loopback.
    /// </summary>
    public AudioFrame PullFrame()
    {
        if (_active is WasapiPlaybackEngine playback)
            return playback.PullFrame() ?? AudioFrame.Empty;
        return AudioFrame.Empty;
    }

    public void SetVolume(float volume) => _active.SetVolume(volume);

    public void SwitchToLiveLoopback(string? deviceId = null)
    {
        Stop();
        _active = _capture;
        _capture.SwitchToLiveLoopback(deviceId);
        _logger.Information("Switched to live loopback audio source.");
    }

    public void SwitchToFile(string filePath)
    {
        Stop();
        _playback.LoadFile(filePath);
        _active = _playback;
        _logger.Information("Switched to file audio source: {File}.", filePath);
    }

    private void StartAnalysisTimer()
    {
        lock (_timerLock)
        {
            StopAnalysisTimerLocked();
            // ~30 FPS analysis tick: bounded, deterministic, independent of render frequency.
            _analysisTimer = new Timer(OnAnalysisTick, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(33));
        }
    }

    private void StopAnalysisTimer()
    {
        lock (_timerLock)
        {
            StopAnalysisTimerLocked();
        }
    }

    private void StopAnalysisTimerLocked()
    {
        _analysisTimer?.Dispose();
        _analysisTimer = null;
    }

    private void OnAnalysisTick(object? state)
    {
        try
        {
            if (_active is not WasapiPlaybackEngine playback) return;
            if (playback.State != PlaybackState.Playing) return;

            var frame = playback.PullFrame();
            if (frame == null)
            {
                // EOF reached — stop playback and analysis.
                StopAnalysisTimer();
                playback.Stop();
                StateChanged?.Invoke(this, playback.State);
                return;
            }

            _currentFrame = frame;
            FrameReady?.Invoke(this, frame);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Error during playback analysis tick.");
        }
    }

    public void Dispose()
    {
        StopAnalysisTimer();
        _playback.Dispose();
        _capture.Dispose();
    }
}

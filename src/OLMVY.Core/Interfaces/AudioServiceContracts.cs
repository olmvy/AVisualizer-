namespace OLMVY.Core.Interfaces;

using NAudio.Wave;
using OLMVY.Core.Audio;

/// <summary>
/// Audio source mode: file playback or live loopback capture.
/// </summary>
public enum AudioSourceMode
{
    File,
    LiveLoopback,
}

/// <summary>
/// Playback states exposed to the UI.
/// </summary>
public enum PlaybackState
{
    Stopped,
    Playing,
    Paused,
}

/// <summary>
/// Service for managing the active audio source.
/// </summary>
public interface IAudioSourceService
{
    AudioSourceMode CurrentMode { get; }
    PlaybackState State { get; }
    double PositionSeconds { get; }
    double DurationSeconds { get; }
    float Volume { get; set; }

    void LoadFile(string filePath);
    void Play();
    void Pause();
    void Stop();
    void Seek(double seconds);
    void SetVolume(float volume);
    void SwitchToLiveLoopback(string? deviceId = null);
    void SwitchToFile(string filePath);
}

/// <summary>
/// Testable abstraction for a PCM capture source used by LiveRecorder.
/// Exposes the capture state, wave format, and raw PCM event without requiring
/// real audio hardware.
/// </summary>
public interface IAudioCaptureSource
{
    /// <summary>Current capture state.</summary>
    PlaybackState State { get; }

    /// <summary>Device's native mix format (sample rate, channels, encoding).</summary>
    WaveFormat? WaveFormat { get; }

    /// <summary>Raised when raw PCM data is available.</summary>
    event EventHandler<RawPcmCapturedEventArgs>? RawPcmCaptured;

    /// <summary>Starts capture.</summary>
    void StartCapture();

    /// <summary>Stops capture.</summary>
    void StopCapture();
}

/// <summary>
/// Service that provides the latest analyzed AudioFrame to consumers.
/// </summary>
public interface IAudioAnalysisService
{
    /// <summary>Latest frame; null if no audio is active.</summary>
    AudioFrame? CurrentFrame { get; }

    /// <summary>Event raised when a new frame is available (on the analysis thread).</summary>
    event EventHandler<AudioFrame>? FrameReady;

    /// <summary>
    /// Seeks the audio analysis to the given timestamp so subsequent frames
    /// reflect the audio at that point in time. Used by deterministic export.
    /// </summary>
    void Seek(double seconds);

    /// <summary>
    /// Pulls the next audio frame for analysis at the current position.
    /// Used by deterministic export after Seek().
    /// </summary>
    AudioFrame? PullFrame();
}

/// <summary>
/// Service for GPU rendering.
/// </summary>
public interface IRenderService : IDisposable
{
    void Start(IntPtr hostWindowHandle);
    void Stop();
    void SetEffect(string effectTypeId);
    void ConfigureEffect(OLMVY.Core.Visualization.EffectConfig config);

    /// <summary>
    /// Update effect state from the latest audio frame. Must be called before Render().
    /// </summary>
    void Update(OLMVY.Core.Audio.AudioFrame frame, float deltaSeconds);

    /// <summary>
    /// Handle resize of the render surface. Must be called when the control size changes.
    /// </summary>
    void Resize(int width, int height);

    void Render();
}

/// <summary>
/// Service for MP4 export.
/// </summary>
public interface IExportService : IDisposable
{
    /// <summary>Exports audio+video to MP4 and reports progress (0–1).</summary>
    System.Threading.Tasks.Task<bool> ExportAsync(
        string sourceAudioPath,
        string outputMp4Path,
        System.Threading.CancellationToken cancellationToken,
        IProgress<double>? progress = null);
}

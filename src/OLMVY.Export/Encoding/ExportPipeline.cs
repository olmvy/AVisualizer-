namespace OLMVY.Export.Encoding;

using NAudio.Wave;
using OLMVY.Audio.Decoding;
using OLMVY.Core.Audio;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Core.Visualization;
using OLMVY.Export.FFmpeg;
using System;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Builds a deterministic export timeline: decodes audio, analyzes it per timestamp,
/// and provides frames to render at exact timestamps for synchronized export.
///
/// Uses an offline audio analyzer that reads PCM directly from the decoded file,
/// independent of playback state. Timestamp T always produces the same analysis
/// frame for the same source file.
/// </summary>
public sealed class ExportTimeline
{
    private readonly IRenderService _render;
    private readonly ILoggerAdapter _logger;

    public ExportTimeline(IRenderService render, ILoggerAdapter logger)
    {
        _render = render;
        _logger = logger;
    }

    /// <summary>
    /// Seeks the offline analyzer to the given timestamp and updates the renderer
    /// so the effect reflects that exact point in time.
    /// </summary>
    public void SeekAndUpdate(
        OfflineAudioAnalyzer analyzer,
        double timestampSeconds,
        int width,
        int height)
    {
        var frame = analyzer.AnalyzeAt(timestampSeconds);
        if (frame != null)
        {
            _render.Update(frame, 1f / 60f);
        }
        else
        {
            _render.Update(AudioFrame.Empty, 1f / 60f);
        }
    }

    /// <summary>
    /// Renders the current effect state and returns RGB24 bytes.
    /// Must be called after SeekAndUpdate() so the effect reflects the target timestamp.
    /// </summary>
    public byte[] RenderFrameAt(int width, int height)
    {
        _render.Render();
        return Export.FFmpeg.FrameCapture.CaptureRgb24(width, height);
    }
}

/// <summary>
/// Orchestrates the full export pipeline: render frames at timestamps, encode video+audio,
/// mux into MP4, verify output.
/// </summary>
public sealed class ExportPipeline
{
    private readonly FfmpegEncoder _encoder;
    private readonly ExportTimeline _timeline;
    private readonly ILoggerAdapter _logger;
    private readonly IFftAnalyzer _fftAnalyzer;
    private readonly IFrequencyBandAnalyzer _bandAnalyzer;
    private readonly IAmplitudeAnalyzer _amplitudeAnalyzer;
    private readonly IBeatDetector _beatDetector;

    public ExportPipeline(
        FfmpegEncoder encoder,
        ExportTimeline timeline,
        ILoggerAdapter logger,
        IFftAnalyzer fftAnalyzer,
        IFrequencyBandAnalyzer bandAnalyzer,
        IAmplitudeAnalyzer amplitudeAnalyzer,
        IBeatDetector beatDetector)
    {
        _encoder = encoder;
        _timeline = timeline;
        _logger = logger;
        _fftAnalyzer = fftAnalyzer;
        _bandAnalyzer = bandAnalyzer;
        _amplitudeAnalyzer = amplitudeAnalyzer;
        _beatDetector = beatDetector;
    }

    public async Task<bool> ExportAsync(
        string sourceAudioPath,
        string outputMp4Path,
        int width,
        int height,
        int fps,
        CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        // Get real audio duration from FFprobe instead of hardcoded value.
        double duration = AudioProbe.GetDurationSeconds(sourceAudioPath);
        if (duration <= 0)
        {
            _logger.Error("Cannot determine audio duration for {Path}. FFprobe failed or returned invalid duration.", sourceAudioPath);
            return false;
        }

        int totalFrames = (int)Math.Ceiling(duration * fps);
        int frameCount = 0;

        _logger.Information("Starting export: {Output}, duration={Duration}s, frames={TotalFrames}, fps={Fps}.",
            outputMp4Path, duration, totalFrames, fps);

        // Decode source audio to a temporary PCM file for offline analysis.
        string tempPcmPath;
        try
        {
            tempPcmPath = FfmpegDecoder.DecodeToTempFile(sourceAudioPath);
        }
        catch (Exception ex)
        {
            _logger.Error(ex, "Failed to decode source audio for export: {Path}.", sourceAudioPath);
            return false;
        }

        // Create offline analyzer for deterministic timestamp-based analysis.
        var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        using var offlineAnalyzer = new OfflineAudioAnalyzer(
            tempPcmPath, waveFormat,
            _fftAnalyzer, _bandAnalyzer, _amplitudeAnalyzer, _beatDetector, _logger);

        // Verify analyzer duration matches probe duration (within tolerance).
        if (Math.Abs(offlineAnalyzer.DurationSeconds - duration) > 1.0)
        {
            _logger.Warning(
                "Analyzer duration ({AnalyzerDuration}s) differs from FFprobe duration ({ProbeDuration}s). Using FFprobe duration.",
                offlineAnalyzer.DurationSeconds, duration);
        }

        try
        {
            // Render frames at exact timestamps with matching audio analysis state.
            bool success = await _encoder.EncodeAsync(
                outputMp4Path,
                width, height, fps,
                async () =>
                {
                    if (cancellationToken.IsCancellationRequested) return false;
                    if (frameCount >= totalFrames) return false;

                    double timestamp = frameCount / (double)fps;

                    // Seek audio analysis to this exact timestamp and update effect state.
                    _timeline.SeekAndUpdate(offlineAnalyzer, timestamp, width, height);

                    // Render the frame with the audio-matched effect state.
                    var pixels = _timeline.RenderFrameAt(width, height);
                    await _encoder.WriteVideoFrameAsync(pixels, cancellationToken);
                    frameCount++;

                    double p = frameCount / (double)totalFrames;
                    progress?.Report(p);

                    if (frameCount % 30 == 0)
                        _logger.Debug("Export progress: {Frame}/{TotalFrames} frames ({P:P1}).", frameCount, totalFrames, p);

                    return true;
                },
                cancellationToken,
                audioFilePath: sourceAudioPath);

            if (success)
                _logger.Information("Export complete: {Output} ({Frames} frames at {Fps} fps, {Duration}s duration).",
                    outputMp4Path, frameCount, fps, duration);
            return success;
        }
        finally
        {
            // Clean up temp PCM file.
            try { File.Delete(tempPcmPath); } catch { }
        }
    }
}

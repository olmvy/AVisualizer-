namespace OLMVY.Export;

using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Export.FFmpeg;
using OLMVY.Export.Encoding;

/// <summary>
/// High-level export service implementing IExportService.
/// Produces synchronized 1920x1080 MP4 (H.264 + AAC) at 30 or 60 FPS.
/// </summary>
public sealed class ExportService : IExportService
{
    private readonly FfmpegEncoder _encoder;
    private readonly ExportTimeline _timeline;
    private readonly ExportPipeline _pipeline;
    private readonly ILoggerAdapter _logger;
    private bool _disposed;

    public ExportService(
        FfmpegEncoder encoder,
        ExportTimeline timeline,
        ExportPipeline pipeline,
        ILoggerAdapter logger)
    {
        _encoder = encoder;
        _timeline = timeline;
        _pipeline = pipeline;
        _logger = logger;
    }

    public async Task<bool> ExportAsync(
        string sourceAudioPath,
        string outputMp4Path,
        CancellationToken cancellationToken,
        IProgress<double>? progress = null)
    {
        // Default to 1080p60; caller may override via pipeline.
        return await _pipeline.ExportAsync(sourceAudioPath, outputMp4Path, 1920, 1080, 60, cancellationToken, progress);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _encoder.Dispose();
        _disposed = true;
    }
}

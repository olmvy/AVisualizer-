namespace OLMVY.Core.Interfaces;

using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Sink for writing raw video frames (e.g. RGB24) to a temporary file.
/// Implementations may throw to simulate disk/write failures during recording.
/// </summary>
public interface IVideoFrameSink
{
    /// <summary>Writes one raw video frame.</summary>
    Task WriteFrameAsync(byte[] frame, CancellationToken cancellationToken);
}

/// <summary>
/// Sink for writing raw PCM audio data to a temporary WAV file.
/// Implementations may throw to simulate disk/write failures during recording.
/// </summary>
public interface IPcmSink
{
    /// <summary>Writes captured PCM bytes.</summary>
    Task WritePcmAsync(byte[] buffer, int bytesRecorded, CancellationToken cancellationToken);
}

/// <summary>
/// Muxes pre-captured video and audio into an MP4 output file.
/// Implementations may fail to simulate FFmpeg errors.
/// </summary>
public interface IFfmpegMuxer
{
    /// <summary>Muxes video and audio into the output MP4. Returns true on success.</summary>
    Task<bool> MuxAsync(string outputPath, string videoPath, string audioPath, int width, int height, int fps, CancellationToken cancellationToken);
}

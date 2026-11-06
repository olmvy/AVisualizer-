namespace OLMVY.Export.FFmpeg;

using OLMVY.Core.Infrastructure;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

/// <summary>
/// Drives the FFmpeg process for H.264 video + AAC audio encoding into MP4.
/// Video frames (RGB24) are sent via pipe:0 stdin. Audio is read from an audio file
/// (WAV or other supported format) via FFmpeg's -i input, avoiding the Windows
/// pipe:0/pipe:1 stdin conflict.
///
/// StandardError is drained asynchronously to avoid pipe deadlocks during long encodes.
/// Cancellation terminates the FFmpeg process cleanly.
/// All arguments are passed via ProcessStartInfo.ArgumentList to avoid quoting issues
/// with paths containing spaces.
/// </summary>
public sealed class FfmpegEncoder : IDisposable
{
    private readonly ILoggerAdapter _logger;
    private Process? _process;
    private Stream? _stdin;
    private bool _disposed;
    private StringBuilder? _stderrBuilder;

    public FfmpegEncoder(ILoggerAdapter logger) => _logger = logger;

    /// <summary>
    /// Encodes video frames (from pipe:0) and audio (from an audio file) into an MP4 file.
    /// </summary>
    /// <param name="outputPath">Output MP4 path.</param>
    /// <param name="width">Video width.</param>
    /// <param name="height">Video height.</param>
    /// <param name="fps">Video frame rate.</param>
    /// <param name="writeNextVideoFrameAsync">Callback that writes the next video frame to stdin and returns false when done.</param>
    /// <param name="audioFilePath">Path to the audio file (WAV or other) to mux. If null, no audio is encoded.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task<bool> EncodeAsync(
        string outputPath,
        int width,
        int height,
        int fps,
        Func<Task<bool>> writeNextVideoFrameAsync,
        CancellationToken cancellationToken,
        string? audioFilePath = null)
    {
        string ffmpeg = FindFfmpeg();

        var args = new System.Collections.Generic.List<string>
        {
            "-y",
            "-hide_banner",
            "-loglevel",
            "error",
            "-f",
            "rawvideo",
            "-pixel_format",
            "rgb24",
            "-video_size",
            $"{width}x{height}",
            "-framerate",
            fps.ToString(),
            "-i",
            "pipe:0"
        };

        if (!string.IsNullOrEmpty(audioFilePath))
        {
            args.Add("-i");
            args.Add(audioFilePath);
        }

        args.AddRange(new[]
        {
            "-c:v",
            "libx264",
            "-preset",
            "fast",
            "-crf",
            "20",
            "-pix_fmt",
            "yuv420p",
            "-c:a",
            "aac",
            "-b:a",
            "192k",
            "-shortest",
            outputPath
        });

        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in args)
            psi.ArgumentList.Add(arg);

        _process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpeg failed to start.");
        _stdin = _process.StandardInput.BaseStream;
        _stderrBuilder = new StringBuilder();

        // Drain StandardError asynchronously to avoid pipe deadlocks.
        var stderrDrainTask = DrainStandardErrorAsync(cancellationToken);

        try
        {
            // Write video frames to stdin. Audio comes from the file input.
            await WriteVideoFramesAsync(writeNextVideoFrameAsync, cancellationToken);

            await _stdin!.FlushAsync(cancellationToken);
            _stdin.Close();

            await _process.WaitForExitAsync(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Cancellation requested: terminate FFmpeg cleanly.
            try { _process?.Kill(); } catch { }
            throw;
        }
        finally
        {
            // Wait for stderr drain to complete.
            try { await stderrDrainTask; } catch { }
        }

        string stderr = _stderrBuilder?.ToString() ?? string.Empty;
        bool success = _process.ExitCode == 0;

        if (!success)
        {
            _logger.Error("FFmpeg export failed (exit {Code}): {Error}", _process.ExitCode, stderr);
        }
        else
        {
            // Verify output file exists and has non-zero size.
            try
            {
                var info = new FileInfo(outputPath);
                if (!info.Exists || info.Length == 0)
                {
                    _logger.Error("FFmpeg export produced no output file or empty file: {Path}.", outputPath);
                    success = false;
                }
                else
                {
                    _logger.Information("FFmpeg export succeeded: {Path} ({Size} bytes).", outputPath, info.Length);
                }
            }
            catch
            {
                _logger.Warning("Could not verify output file: {Path}.", outputPath);
            }
        }

        return success;
    }

    /// <summary>
    /// Drains FFmpeg's StandardError stream asynchronously to prevent pipe deadlocks.
    /// </summary>
    private async Task DrainStandardErrorAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var reader = _process!.StandardError;
            while (!reader.EndOfStream)
            {
                string line = await reader.ReadLineAsync();
                if (line != null)
                {
                    _stderrBuilder?.AppendLine(line);
                }
            }
        }
        catch (Exception)
        {
            // Stream may be closed when process exits.
        }
    }

    /// <summary>
    /// Writes video frames by repeatedly calling the callback until it returns false
    /// or cancellation is requested.
    /// </summary>
    private async Task WriteVideoFramesAsync(
        Func<Task<bool>> writeNextVideoFrameAsync,
        CancellationToken cancellationToken)
    {
        while (true)
        {
            bool hasMore = await writeNextVideoFrameAsync();
            if (!hasMore || cancellationToken.IsCancellationRequested)
                break;
        }
    }

    /// <summary>
    /// Writes one raw RGB24 video frame to the FFmpeg stdin pipe.
    /// </summary>
    public Task WriteVideoFrameAsync(byte[] rgb24Frame, CancellationToken cancellationToken)
    {
        if (_stdin == null)
            throw new InvalidOperationException("FFmpeg process not started.");
        return _stdin.WriteAsync(rgb24Frame, cancellationToken);
    }

    public void Dispose()
    {
        if (_disposed) return;
        try { _stdin?.Close(); } catch { }
        try { _process?.Kill(); } catch { }
        _disposed = true;
    }

    private static string FindFfmpeg()
    {
        string? exeDir = AppContext.BaseDirectory;
        string bundled = Path.Combine(exeDir, "ffmpeg.exe");
        if (File.Exists(bundled)) return bundled;
        return "ffmpeg";
    }
}

/// <summary>
/// Captures a rendered OpenGL frame as RGB24 bytes for export encoding.
/// </summary>
public static class FrameCapture
{
    public static byte[] CaptureRgb24(int width, int height)
    {
        int size = width * height * 3;
        byte[] pixels = new byte[size];
        OpenTK.Graphics.OpenGL4.GL.ReadPixels(0, 0, width, height, OpenTK.Graphics.OpenGL4.PixelFormat.Rgb, OpenTK.Graphics.OpenGL4.PixelType.UnsignedByte, pixels);
        // OpenGL origin is bottom-left; flip vertically for video.
        byte[] flipped = new byte[size];
        int rowBytes = width * 3;
        for (int y = 0; y < height; y++)
        {
            Array.Copy(pixels, (height - 1 - y) * rowBytes, flipped, y * rowBytes, rowBytes);
        }
        return flipped;
    }
}

/// <summary>
/// Probes audio file duration using FFprobe.
/// </summary>
public static class AudioProbe
{
    /// <summary>
    /// Gets the duration of an audio file in seconds using FFprobe.
    /// </summary>
    public static double GetDurationSeconds(string audioFilePath)
    {
        if (!File.Exists(audioFilePath))
            return 0.0;

        string ffprobe = FindFfprobe();

        var psi = new ProcessStartInfo
        {
            FileName = ffprobe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-v");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-show_entries");
        psi.ArgumentList.Add("format=duration");
        psi.ArgumentList.Add("-of");
        psi.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        psi.ArgumentList.Add(audioFilePath);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("FFprobe failed to start.");
        string output = proc.StandardOutput.ReadToEnd().Trim();
        proc.WaitForExit();

        if (proc.ExitCode != 0)
            return 0.0;

        if (double.TryParse(output, out double duration))
            return duration;

        return 0.0;
    }

    private static string FindFfprobe()
    {
        string? exeDir = AppContext.BaseDirectory;
        string bundled = Path.Combine(exeDir, "ffprobe.exe");
        if (File.Exists(bundled)) return bundled;
        return "ffprobe";
    }
}

/// <summary>
/// Provides FFmpeg decoder arguments using ArgumentList for safe path handling.
/// </summary>
public static class FfmpegArguments
{
    /// <summary>
    /// Builds FFmpeg decode arguments for converting an audio file to raw f32le PCM.
    /// </summary>
    public static void AddDecodeArguments(System.Collections.Generic.List<string> args, string inputPath, string outputPath, int sampleRate, int channels)
    {
        args.Add("-hide_banner");
        args.Add("-loglevel");
        args.Add("error");
        args.Add("-i");
        args.Add(inputPath);
        args.Add("-f");
        args.Add("f32le");
        args.Add("-ar");
        args.Add(sampleRate.ToString());
        args.Add("-ac");
        args.Add(channels.ToString());
        args.Add(outputPath);
    }
}

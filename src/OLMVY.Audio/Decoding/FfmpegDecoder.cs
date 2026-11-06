namespace OLMVY.Audio.Decoding;

using NAudio.Wave;
using System;
using System.Diagnostics;
using System.IO;

/// <summary>
/// Decodes audio files to PCM floating-point samples using FFmpeg.
/// The decoded PCM is made available to both playback and analysis engines
/// without repeated decoding or unnecessary memory copies.
/// </summary>
public static class FfmpegDecoder
{
    /// <summary>
    /// Decodes the given audio file to a temporary raw f32le PCM file.
    /// Returns the path to the temporary file. The caller owns cleanup of the file.
    /// </summary>
    public static string DecodeToTempFile(string filePath)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException("Audio file not found.", filePath);

        string ffmpeg = FindFfmpeg();
        string tempPcm = Path.Combine(Path.GetTempPath(), $"olmvy_{Guid.NewGuid():N}.raw");

        // Decode to raw f32le PCM at 44.1kHz stereo for consistent analysis/playback.
        // All arguments via ArgumentList to safely handle paths with spaces.
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(filePath);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("f32le");
        psi.ArgumentList.Add("-ar");
        psi.ArgumentList.Add("44100");
        psi.ArgumentList.Add("-ac");
        psi.ArgumentList.Add("2");
        psi.ArgumentList.Add(tempPcm);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("FFmpeg failed to start.");
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();

        if (proc.ExitCode != 0)
        {
            try { File.Delete(tempPcm); } catch { }
            throw new InvalidOperationException($"FFmpeg decode failed (exit {proc.ExitCode}): {stderr}");
        }

        return tempPcm;
    }

    /// <summary>
    /// Decodes the given audio file into a WaveStream of IEEE float PCM samples.
    /// The caller owns the returned stream and must dispose it (which deletes the temp file).
    /// </summary>
    public static WaveStream DecodeToPcm(string filePath)
    {
        string tempPcm = DecodeToTempFile(filePath);
        var waveFormat = WaveFormat.CreateIeeeFloatWaveFormat(44100, 2);
        return new RawPcmWaveStream(tempPcm, waveFormat, deleteOnDispose: true);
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
/// A WaveStream that reads raw IEEE float PCM from a file.
/// Optionally deletes the file on disposal.
/// </summary>
internal sealed class RawPcmWaveStream : WaveStream
{
    private readonly FileStream _fileStream;
    private readonly WaveFormat _waveFormat;
    private readonly string? _tempFilePath;
    private readonly bool _deleteOnDispose;
    private long _position;

    public RawPcmWaveStream(string path, WaveFormat waveFormat, bool deleteOnDispose = false)
    {
        _fileStream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _waveFormat = waveFormat;
        _tempFilePath = path;
        _deleteOnDispose = deleteOnDispose;
    }

    public override WaveFormat WaveFormat => _waveFormat;
    public override long Length => _fileStream.Length;
    public override long Position
    {
        get => _position;
        set
        {
            _position = value;
            _fileStream.Position = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        int toRead = (int)Math.Min(count, Length - Position);
        int read = _fileStream.Read(buffer, offset, toRead);
        Position += read;
        return read;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            try { _fileStream.Dispose(); } catch { }
            if (_deleteOnDispose && _tempFilePath != null)
            {
                try { File.Delete(_tempFilePath); } catch { }
            }
        }
        base.Dispose(disposing);
    }
}

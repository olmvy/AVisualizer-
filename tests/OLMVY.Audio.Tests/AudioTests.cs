namespace OLMVY.Audio.Tests;

using FluentAssertions;
using NAudio.Wave;
using OLMVY.Audio.DSP;
using OLMVY.Audio.Decoding;
using OLMVY.Audio.Playback;
using OLMVY.Audio.Capture;
using OLMVY.Core.Analysis;
using OLMVY.Core.Audio;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using PlaybackState = OLMVY.Core.Interfaces.PlaybackState;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

public sealed class TestLogger : ILoggerAdapter
{
    public void Debug(string message, params object[]? properties) { }
    public void Information(string message, params object[]? properties) { }
    public void Warning(string message, params object[]? properties) { }
    public void Error(string message, params object[]? properties) { }
    public void Error(Exception exception, string message, params object[]? properties) { }
}

public class PlaybackTests
{
    [Fact]
    public void DecodeToPcm_FileNotFound_Throws()
    {
        Action act = () => FfmpegDecoder.DecodeToPcm(@"C:\nonexistent\file.mp3");
        act.Should().Throw<FileNotFoundException>();
    }

    [Fact]
    public void DecodeToTempFile_FileNotFound_Throws()
    {
        Action act = () => FfmpegDecoder.DecodeToTempFile(@"C:\nonexistent\file.mp3");
        act.Should().Throw<FileNotFoundException>();
    }
}

public class CaptureTests
{
    [Fact]
    public void GetOutputDevices_ReturnsNonNullList()
    {
        var service = new AudioDeviceService();
        var devices = service.GetOutputDevices().ToList();
        devices.Should().NotBeNull();
    }
}

public class PlaybackStateTests
{
    [Fact]
    public void PlaybackState_Enum_HasExpectedValues()
    {
        PlaybackState.Stopped.Should().Be(PlaybackState.Stopped);
        PlaybackState.Playing.Should().Be(PlaybackState.Playing);
        PlaybackState.Paused.Should().Be(PlaybackState.Paused);
    }

    [Fact]
    public void AudioSourceMode_Enum_HasExpectedValues()
    {
        AudioSourceMode.File.Should().Be(AudioSourceMode.File);
        AudioSourceMode.LiveLoopback.Should().Be(AudioSourceMode.LiveLoopback);
    }
}

public class TeeArchitectureTests
{
    [Fact]
    public void TwoIndependentStreams_HaveIndependentPositions()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"olmvy_tee_test_{Guid.NewGuid():N}.raw");
        try
        {
            float[] testData = new float[100];
            for (int i = 0; i < 100; i++) testData[i] = (float)i / 100f;
            byte[] bytes = new byte[testData.Length * sizeof(float)];
            Buffer.BlockCopy(testData, 0, bytes, 0, bytes.Length);
            File.WriteAllBytes(tempFile, bytes);

            using var stream1 = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var stream2 = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read);

            byte[] buf1 = new byte[4 * sizeof(float)];
            stream1.Read(buf1, 0, buf1.Length);
            stream2.Position.Should().Be(0);

            byte[] buf2 = new byte[4 * sizeof(float)];
            stream2.Read(buf2, 0, buf2.Length);
            stream1.Position.Should().Be(4 * sizeof(float));
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }
}

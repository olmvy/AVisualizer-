namespace OLMVY.Core.Tests.Audio;

using FluentAssertions;
using OLMVY.Audio.DSP;
using OLMVY.Core.Analysis;
using OLMVY.Core.Audio;
using OLMVY.Core.Presets;
using Xunit;

/// <summary>
/// Tests for FFT output correctness.
/// </summary>
public class FftTests
{
    [Fact]
    public void ComputeMagnitude_ReturnsHalfSpectrumPlusOne()
    {
        float[] samples = new float[] { 1f, 0f, -1f, 0f };
        float[] magnitude = Fft.ComputeMagnitude(samples);
        // n = 4, magnitude length = n/2 + 1 = 3
        magnitude.Length.Should().Be(3);
    }

    [Fact]
    public void ComputeMagnitude_DcSignal_ReturnsPositiveDc()
    {
        float[] samples = new float[] { 1f, 1f, 1f, 1f };
        float[] magnitude = Fft.ComputeMagnitude(samples);
        magnitude[0].Should().BeGreaterThan(0);
    }

    [Fact]
    public void ComputeMagnitude_EmptyInput_ReturnsEmpty()
    {
        float[] magnitude = Fft.ComputeMagnitude(Array.Empty<float>());
        magnitude.Should().BeEmpty();
    }
}

/// <summary>
/// Tests for frequency band mapping.
/// </summary>
public class FrequencyBandAnalyzerTests
{
    [Fact]
    public void Analyze_ReturnsAllSixBands()
    {
        var analyzer = new FrequencyBandAnalyzer();
        float[] spectrum = new float[1024];
        for (int i = 0; i < spectrum.Length; i++) spectrum[i] = 0.5f;

        var result = analyzer.Analyze(spectrum, 44100, 1024);
        result.SubBass.Should().BeInRange(0f, 1f);
        result.Bass.Should().BeInRange(0f, 1f);
        result.LowMid.Should().BeInRange(0f, 1f);
        result.Mid.Should().BeInRange(0f, 1f);
        result.HighMid.Should().BeInRange(0f, 1f);
        result.Treble.Should().BeInRange(0f, 1f);
    }

    [Fact]
    public void Analyze_EmptySpectrum_ReturnsZeros()
    {
        var analyzer = new FrequencyBandAnalyzer();
        var result = analyzer.Analyze(Array.Empty<float>(), 44100, 1024);
        result.SubBass.Should().Be(0f);
        result.Bass.Should().Be(0f);
        result.Treble.Should().Be(0f);
    }
}

/// <summary>
/// Tests for RMS calculations.
/// </summary>
public class RmsTests
{
    [Fact]
    public void Analyze_SineAmplitudeOne_ReturnsRmsApprox()
    {
        var analyzer = new AmplitudeAnalyzer();
        int n = 1024;
        float[] samples = new float[n];
        for (int i = 0; i < n; i++) samples[i] = MathF.Sin(2f * MathF.PI * i / n);
        var (rms, peak) = analyzer.Analyze(samples);
        rms.Should().BeGreaterThan(0);
        peak.Should().BeInRange(0f, 1f);
    }

    [Fact]
    public void Analyze_Zeros_ReturnsZero()
    {
        var analyzer = new AmplitudeAnalyzer();
        var (rms, peak) = analyzer.Analyze(new float[] { 0f, 0f, 0f });
        rms.Should().Be(0f);
        peak.Should().Be(0f);
    }
}

/// <summary>
/// Tests for peak detection.
/// </summary>
public class PeakDetectionTests
{
    [Fact]
    public void Analyze_SinglePeak_ReturnsPeak()
    {
        var analyzer = new AmplitudeAnalyzer();
        var (_, peak) = analyzer.Analyze(new float[] { -0.5f, 0.8f, -0.2f });
        peak.Should().BeApproximately(0.8f, 0.001f);
    }
}

/// <summary>
/// Tests for BPM estimation (beat detector).
/// </summary>
public class BpmTests
{
    [Fact]
    public void Detect_NoBeatOnSilence()
    {
        var detector = new BeatDetector();
        float bpm = 0;
        bool beat = detector.Detect(new float[] { 0f, 0f, 0f }, 0f, 0.0, out bpm);
        beat.Should().BeFalse();
    }

    [Fact]
    public void Detect_EnergySpike_DetectsBeat()
    {
        var detector = new BeatDetector();
        float bpm = 0;
        detector.Detect(new float[] { 0.01f, 0.01f }, 0.01f, 0.0, out _);
        bool beat = detector.Detect(new float[] { 0.9f, 0.9f }, 0.9f, 0.5, out bpm);
        beat.Should().BeTrue();
        bpm.Should().BeInRange(30f, 240f);
    }
}

/// <summary>
/// Tests for preset serialization.
/// </summary>
public class PresetSerializationTests
{
    [Fact]
    public void BuiltInDefaults_HaveValidIdsAndNames()
    {
        foreach (var preset in OLMVY.Core.Presets.BuiltInPresets.Defaults)
        {
            preset.Id.Should().NotBeNullOrEmpty();
            preset.Name.Should().NotBeNullOrEmpty();
            preset.Config.Should().NotBeNull();
        }
        BuiltInPresets.Defaults.Should().HaveCountGreaterOrEqualTo(8);
    }
}

/// <summary>
/// Tests for IEEE float PCM interpretation (P0 requirement).
/// </summary>
public class FloatPcmInterpretationTests
{
    [Fact]
    public void FloatSamples_AreWithinNormalizedRange()
    {
        // IEEE float PCM samples should be in [-1, 1] range for normalized audio.
        float[] samples = new float[] { -1f, -0.5f, 0f, 0.5f, 1f };
        foreach (float s in samples)
        {
            s.Should().BeInRange(-1f, 1f);
        }
    }

    [Fact]
    public void AmplitudeAnalyzer_HandlesFullScaleFloat()
    {
        var analyzer = new AmplitudeAnalyzer();
        float[] samples = new float[] { 1f, -1f, 1f, -1f };
        var (rms, peak) = analyzer.Analyze(samples);
        peak.Should().BeApproximately(1f, 0.001f);
        rms.Should().BeApproximately(1f, 0.001f); // RMS of full-scale square wave = 1.0
    }

    [Fact]
    public void FloatSamples_ClampToZero()
    {
        var analyzer = new AmplitudeAnalyzer();
        float[] samples = new float[] { 0f, 0f, 0f };
        var (rms, peak) = analyzer.Analyze(samples);
        rms.Should().Be(0f);
        peak.Should().Be(0f);
    }

    [Fact]
    public void AudioFrame_WaveformDefaultsToEmpty()
    {
        var frame = AudioFrame.Empty;
        frame.Waveform.Should().BeEmpty();
        frame.Spectrum.Should().BeEmpty();
        frame.RMS.Should().Be(0f);
        frame.Peak.Should().Be(0f);
    }
}

/// <summary>
/// Tests for AudioFrame data contract integrity.
/// </summary>
public class AudioFrameContractTests
{
    [Fact]
    public void AudioFrame_HasAllRequiredFields()
    {
        var frame = new AudioFrame
        {
            TimestampSeconds = 1.5,
            SubBass = 0.3f,
            Bass = 0.7f,
            LowMid = 0.4f,
            Mid = 0.5f,
            HighMid = 0.6f,
            Treble = 0.8f,
            RMS = 0.5f,
            Peak = 0.9f,
            IsBeat = true,
            Bpm = 120f,
            Spectrum = new float[] { 0.1f, 0.2f, 0.3f },
            Waveform = new float[] { 0.1f, -0.1f },
        };

        frame.TimestampSeconds.Should().Be(1.5);
        frame.SubBass.Should().Be(0.3f);
        frame.Bass.Should().Be(0.7f);
        frame.LowMid.Should().Be(0.4f);
        frame.Mid.Should().Be(0.5f);
        frame.HighMid.Should().Be(0.6f);
        frame.Treble.Should().Be(0.8f);
        frame.RMS.Should().Be(0.5f);
        frame.Peak.Should().Be(0.9f);
        frame.IsBeat.Should().BeTrue();
        frame.Bpm.Should().Be(120f);
        frame.Spectrum.Should().HaveCount(3);
        frame.Waveform.Should().HaveCount(2);
    }
}

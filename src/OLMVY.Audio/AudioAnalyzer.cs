namespace OLMVY.Audio;

using OLMVY.Core.Audio;
using OLMVY.Core.Analysis;
using OLMVY.Core.Interfaces;
using System;

/// <summary>
/// Analyzes raw PCM audio samples and produces a normalized AudioFrame.
///
/// Responsible for:
///   - FFT magnitude spectrum
///   - Frequency band energies (sub-bass through treble)
///   - RMS and peak amplitude
///   - Beat detection and BPM estimation
///
/// The analyzer is stateless except for the beat detector, which is owned here.
/// Call Analyze() with a block of samples and a timestamp to get a new AudioFrame.
/// The latest result is also available via LatestFrame.
/// </summary>
public sealed class AudioAnalyzer : IDisposable
{
    private readonly IFftAnalyzer _fftAnalyzer;
    private readonly IFrequencyBandAnalyzer _bandAnalyzer;
    private readonly IAmplitudeAnalyzer _amplitudeAnalyzer;
    private readonly IBeatDetector _beatDetector;
    private AudioFrame _latest = AudioFrame.Empty;

    public AudioFrame LatestFrame => _latest;

    public AudioAnalyzer(
        IFftAnalyzer fftAnalyzer,
        IFrequencyBandAnalyzer bandAnalyzer,
        IAmplitudeAnalyzer amplitudeAnalyzer,
        IBeatDetector beatDetector)
    {
        _fftAnalyzer = fftAnalyzer;
        _bandAnalyzer = bandAnalyzer;
        _amplitudeAnalyzer = amplitudeAnalyzer;
        _beatDetector = beatDetector;
    }

    /// <summary>
    /// Analyzes a block of PCM samples and returns a new AudioFrame.
    /// The result is also cached as LatestFrame.
    /// </summary>
    public AudioFrame Analyze(float[] samples, double timestampSeconds)
    {
        if (samples == null || samples.Length == 0)
            return AudioFrame.Empty;

        var (rms, peak) = _amplitudeAnalyzer.Analyze(samples);
        float[] spectrum = _fftAnalyzer.ComputeMagnitude(samples);
        var bands = _bandAnalyzer.Analyze(spectrum, 44100, samples.Length);
        bool beat = _beatDetector.Detect(samples, rms, timestampSeconds, out float bpm);

        _latest = new AudioFrame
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

        return _latest;
    }

    public void Reset()
    {
        _beatDetector.Reset();
        _latest = AudioFrame.Empty;
    }

    public void Dispose()
    {
        // BeatDetector and other analyzers are managed by DI; nothing to dispose here.
    }
}

namespace OLMVY.Core.Analysis;

using System;
using System.Collections.Generic;

/// <summary>
/// Configuration for frequency band analysis.
/// </summary>
public sealed class FrequencyBandConfig
{
    public float SubBassMinHz { get; set; } = 20f;
    public float SubBassMaxHz { get; set; } = 60f;
    public float BassMinHz { get; set; } = 60f;
    public float BassMaxHz { get; set; } = 250f;
    public float LowMidMinHz { get; set; } = 250f;
    public float LowMidMaxHz { get; set; } = 500f;
    public float MidMinHz { get; set; } = 500f;
    public float MidMaxHz { get; set; } = 2000f;
    public float HighMidMinHz { get; set; } = 2000f;
    public float HighMidMaxHz { get; set; } = 6000f;
    public float TrebleMinHz { get; set; } = 6000f;
    public float TrebleMaxHz { get; set; } = 16000f;
}

/// <summary>
/// Result of frequency band analysis for a single frame.
/// </summary>
public sealed class FrequencyBandResult
{
    public float SubBass { get; set; }
    public float Bass { get; set; }
    public float LowMid { get; set; }
    public float Mid { get; set; }
    public float HighMid { get; set; }
    public float Treble { get; set; }
}

/// <summary>
/// Analyzes frequency bands from an FFT spectrum.
/// </summary>
public interface IFrequencyBandAnalyzer
{
    FrequencyBandResult Analyze(float[] spectrum, int sampleRate, int fftSize);
}

/// <summary>
/// Computes FFT on audio samples.
/// </summary>
public interface IFftAnalyzer
{
    /// <summary>Computes the magnitude spectrum of the given samples.</summary>
    float[] ComputeMagnitude(float[] samples);
}

/// <summary>
/// Detects beats in an audio stream.
/// </summary>
public interface IBeatDetector
{
    /// <summary>Processes one audio frame and reports whether a beat occurred.</summary>
    /// <param name="timestampSeconds">Deterministic timestamp for this frame.</param>
    bool Detect(float[] samples, float rms, double timestampSeconds, out float bpm);

    /// <summary>Resets all internal state so the detector can be reused from a clean slate.</summary>
    void Reset();

    /// <summary>Captures an immutable snapshot of the current beat-detector state.</summary>
    BeatDetectorState SnapshotState();

    /// <summary>Restores the beat-detector state from a previously captured snapshot.</summary>
    void RestoreState(BeatDetectorState state);

    /// <summary>
    /// Gets the time (seconds) represented by the current detector state — i.e.
    /// the timestamp of the last frame passed to Detect(), or 0 if none.
    /// </summary>
    double StateTimeSeconds { get; }
}

/// <summary>
/// Immutable snapshot of beat-detector state, enabling deterministic checkpoint/restore.
/// </summary>
public sealed class BeatDetectorState
{
    /// <summary>Timestamp of the last detected beat, or -1 if none.</summary>
    public double LastBeatTime { get; }

    /// <summary>Last measured energy level.</summary>
    public float LastEnergy { get; }

    /// <summary>Current running BPM estimate.</summary>
    public float RunningBpm { get; }

    /// <summary>Historical beat timestamps (most recent last).</summary>
    public IReadOnlyList<double> BeatTimes { get; }

    public BeatDetectorState(double lastBeatTime, float lastEnergy, float runningBpm, IReadOnlyList<double> beatTimes)
    {
        LastBeatTime = lastBeatTime;
        LastEnergy = lastEnergy;
        RunningBpm = runningBpm;
        BeatTimes = beatTimes;
    }
}

/// <summary>
/// A deterministic beat-detector checkpoint. Stores the exact PCM sample offset
/// of the NEXT frame to process and the time represented by the detector state,
/// so replay resumes strictly after the last processed frame — never
/// re-processing the same window and never restoring a future state for an
/// earlier request.
/// </summary>
public sealed class BeatDetectorCheckpoint
{
    /// <summary>PCM sample offset of the next frame to process.</summary>
    public long NextSampleOffset { get; }

    /// <summary>Time (seconds) represented by the detector state.</summary>
    public double StateTimeSeconds { get; }

    /// <summary>Immutable beat-detector state snapshot.</summary>
    public BeatDetectorState DetectorState { get; }

    public BeatDetectorCheckpoint(long nextSampleOffset, double stateTimeSeconds, BeatDetectorState detectorState)
    {
        NextSampleOffset = nextSampleOffset;
        StateTimeSeconds = stateTimeSeconds;
        DetectorState = detectorState;
    }
}

/// <summary>
/// Computes RMS and peak values for audio samples.
/// </summary>
public interface IAmplitudeAnalyzer
{
    (float Rms, float Peak) Analyze(float[] samples);
}

/// <summary>
/// Applies smoothing to audio values with attack/release.
/// </summary>
public interface ISmoother
{
    float Smooth(float current, float previous, float attack, float release);
}

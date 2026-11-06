namespace OLMVY.Core.Audio;

/// <summary>
/// Represents a single frame of analyzed audio data shared between the analysis pipeline,
/// visual effects, and the export pipeline.
/// </summary>
public sealed class AudioFrame
{
    /// <summary>Time in seconds since the start of the audio stream.</summary>
    public double TimestampSeconds { get; set; }

    /// <summary>Sub-bass band energy (20–60 Hz), normalized 0–1.</summary>
    public float SubBass { get; set; }

    /// <summary>Bass band energy (60–250 Hz), normalized 0–1.</summary>
    public float Bass { get; set; }

    /// <summary>Low-mid band energy (250–500 Hz), normalized 0–1.</summary>
    public float LowMid { get; set; }

    /// <summary>Mid band energy (500–2000 Hz), normalized 0–1.</summary>
    public float Mid { get; set; }

    /// <summary>High-mid band energy (2000–6000 Hz), normalized 0–1.</summary>
    public float HighMid { get; set; }

    /// <summary>Treble band energy (6000–16000 Hz), normalized 0–1.</summary>
    public float Treble { get; set; }

    /// <summary>Root-mean-square volume, normalized 0–1.</summary>
    public float RMS { get; set; }

    /// <summary>Peak amplitude, normalized 0–1.</summary>
    public float Peak { get; set; }

    /// <summary>Whether a beat was detected in this frame.</summary>
    public bool IsBeat { get; set; }

    /// <summary>Estimated BPM.</summary>
    public float Bpm { get; set; }

    /// <summary>Normalized frequency spectrum (one value per FFT bin).</summary>
    public float[] Spectrum { get; set; } = Array.Empty<float>();

    /// <summary>Normalized waveform samples for the current window.</summary>
    public float[] Waveform { get; set; } = Array.Empty<float>();

    /// <summary>Creates an empty AudioFrame.</summary>
    public static AudioFrame Empty => new()
    {
        TimestampSeconds = 0,
        Spectrum = Array.Empty<float>(),
        Waveform = Array.Empty<float>(),
    };
}

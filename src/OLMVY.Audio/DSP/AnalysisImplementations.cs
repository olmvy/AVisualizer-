namespace OLMVY.Audio.DSP;

using OLMVY.Core.Analysis;
using OLMVY.Core.Interfaces;
using System;
using System.Collections.Generic;

/// <summary>
/// Maps FFT magnitude bins to normalized frequency band energies.
/// </summary>
public sealed class FrequencyBandAnalyzer : IFrequencyBandAnalyzer
{
    public FrequencyBandResult Analyze(float[] spectrum, int sampleRate, int fftSize)
    {
        var result = new FrequencyBandResult();

        if (spectrum == null || spectrum.Length == 0) return result;

        float nyquist = sampleRate / 2f;
        int bins = spectrum.Length;

        result.SubBass = BandEnergy(spectrum, bins, nyquist, 20, 60);
        result.Bass = BandEnergy(spectrum, bins, nyquist, 60, 250);
        result.LowMid = BandEnergy(spectrum, bins, nyquist, 250, 500);
        result.Mid = BandEnergy(spectrum, bins, nyquist, 500, 2000);
        result.HighMid = BandEnergy(spectrum, bins, nyquist, 2000, 6000);
        result.Treble = BandEnergy(spectrum, bins, nyquist, 6000, 16000);

        return result;
    }

    private static float BandEnergy(float[] spectrum, int bins, float nyquist, float minHz, float maxHz)
    {
        int start = (int)Math.Clamp(minHz / nyquist * bins, 0, bins - 1);
        int end = (int)Math.Clamp(maxHz / nyquist * bins, start + 1, bins);
        float sum = 0f;
        for (int i = start; i < end; i++) sum += spectrum[i];
        // Normalize: energy per bin, log-scaled to 0-1
        float avg = sum / MathF.Max(1, end - start);
        return MathF.Clamp((float)Math.Clamp((double)(avg * 4f), 0d, 1d), 0f, 1f);
    }
}

/// <summary>
/// Computes RMS and peak amplitude from samples.
/// </summary>
public sealed class AmplitudeAnalyzer : IAmplitudeAnalyzer
{
    public (float Rms, float Peak) Analyze(float[] samples)
    {
        if (samples == null || samples.Length == 0) return (0f, 0f);

        float sumSquares = 0f;
        float peak = 0f;
        foreach (float s in samples)
        {
            sumSquares += s * s;
            float abs = MathF.Abs(s);
            if (abs > peak) peak = abs;
        }

        float rms = MathF.Sqrt(sumSquares / samples.Length);
        return ((float)Math.Clamp((double)(rms * 2f), 0d, 1d), MathF.Clamp(peak, 0f, 1f));
    }
}

/// <summary>
/// Simple energy-threshold beat detector with BPM estimation.
/// </summary>
public sealed class BeatDetector : IBeatDetector
{
    private float _lastEnergy = 0f;
    private double _lastBeatTime = -1;
    private float _runningBpm = 120f;
    private readonly Queue<double> _beatTimes = new();
    private double _stateTimeSeconds = 0;

    public bool Detect(float[] samples, float rms, double timestampSeconds, out float bpm)
    {
        lock (_sync)
        {
            bpm = _runningBpm;
            if (samples == null || samples.Length == 0) return false;

            float energy = 0f;
            foreach (float s in samples) energy += s * s;
            energy /= samples.Length;

            bool beat = false;
            const float thresholdMultiplier = 1.6f;

            if (energy > _lastEnergy * thresholdMultiplier && energy > 0.005f)
            {
                if (_lastBeatTime >= 0)
                {
                    double interval = timestampSeconds - _lastBeatTime;
                    if (interval > 0.3 && interval < 2.0)
                    {
                        float instBpm = (float)(60.0 / interval);
                        _beatTimes.Enqueue(timestampSeconds);
                        if (_beatTimes.Count > 8) _beatTimes.Dequeue();
                        _runningBpm = EstimateBpm();
                        bpm = _runningBpm;
                    }
                }
                _lastBeatTime = timestampSeconds;
                beat = true;
            }

            _lastEnergy = energy * 0.7f + _lastEnergy * 0.3f; // decay
            _stateTimeSeconds = timestampSeconds;
            return beat;
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            _lastEnergy = 0f;
            _lastBeatTime = -1;
            _runningBpm = 120f;
            _beatTimes.Clear();
            _stateTimeSeconds = 0;
        }
    }

    public BeatDetectorState SnapshotState()
    {
        lock (_sync)
        {
            return new BeatDetectorState(_lastBeatTime, _lastEnergy, _runningBpm, _beatTimes.ToList());
        }
    }

    public void RestoreState(BeatDetectorState state)
    {
        lock (_sync)
        {
            _lastBeatTime = state.LastBeatTime;
            _lastEnergy = state.LastEnergy;
            _runningBpm = state.RunningBpm;
            _beatTimes.Clear();
            foreach (var t in state.BeatTimes) _beatTimes.Enqueue(t);
        }
    }

    public double StateTimeSeconds
    {
        get
        {
            lock (_sync)
            {
                return _stateTimeSeconds;
            }
        }
    }

    private readonly object _sync = new();

    private float EstimateBpm()
    {
        if (_beatTimes.Count < 2) return _runningBpm;
        double totalInterval = 0;
        int count = 0;
        var times = _beatTimes.ToArray();
        for (int i = 1; i < times.Length; i++)
        {
            totalInterval += times[i] - times[i - 1];
            count++;
        }
        if (count == 0) return _runningBpm;
        return (float)(60.0 / (totalInterval / count));
    }
}

/// <summary>
/// Simple first-order smoother with separate attack and release coefficients.
/// </summary>
public sealed class Smoother : ISmoother
{
    public float Smooth(float current, float previous, float attack, float release)
    {
        float alpha = current > previous ? attack : release;
        return previous + alpha * (current - previous);
    }
}

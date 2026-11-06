namespace OLMVY.Audio.DSP;

using System;

/// <summary>
/// Ring buffer (circular buffer) for reusing audio sample storage without per-frame allocation.
/// </summary>
public sealed class AudioRingBuffer : IDisposable
{
    private readonly float[] _buffer;
    private int _writePos;
    private int _count;
    private bool _disposed;

    public AudioRingBuffer(int capacity)
    {
        Capacity = capacity;
        _buffer = new float[capacity];
    }

    public int Capacity { get; }

    public void Write(float[] samples, int offset, int count)
    {
        for (int i = 0; i < count; i++)
        {
            _buffer[_writePos] = samples[offset + i];
            _writePos = (_writePos + 1) % Capacity;
            if (_count < Capacity) _count++;
        }
    }

    /// <summary>Reads the most recent <paramref name="count"/> samples into <paramref name="out"/>.</summary>
    public void ReadRecent(float[] @out, int count)
    {
        count = Math.Min(count, _count);
        for (int i = 0; i < count; i++)
        {
            int idx = (_writePos - count + i + Capacity) % Capacity;
            @out[i] = _buffer[idx];
        }
    }

    public void Clear()
    {
        Array.Clear(_buffer, 0, Capacity);
        _writePos = 0;
        _count = 0;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}

/// <summary>
/// Hann window function applied in-place to a sample span.
/// </summary>
public static class WindowFunctions
{
    public static void ApplyHann(float[] samples)
    {
        int n = samples.Length;
        for (int i = 0; i < n; i++)
        {
            samples[i] *= 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / MathF.Max(1, n - 1)));
        }
    }
}

/// <summary>
/// Radix-2 FFT implementation producing magnitude spectrum.
/// </summary>
public static class Fft
{
    public static float[] ComputeMagnitude(float[] samples)
    {
        int n = 1;
        while (n < samples.Length) n <<= 1;
        if (n < 2) return Array.Empty<float>();

        float[] real = new float[n];
        float[] imag = new float[n];
        Array.Copy(samples, real, Math.Min(samples.Length, n));

        // Bit-reversal permutation
        int j = 0;
        for (int i = 0; i < n; i++)
        {
            if (i < j) { (real[i], real[j]) = (real[j], real[i]); (imag[i], imag[j]) = (imag[j], imag[i]); }
            int k = n >> 1;
            while (k <= j) { j -= k; k >>= 1; }
            j += k;
        }

        // Cooley-Tukey butterfly
        for (int len = 2; len <= n; len <<= 1)
        {
            float angleStep = -2f * MathF.PI / len;
            for (int i = 0; i < n; i += len)
            {
                float wReal = 1f, wImag = 0f;
                float sReal = MathF.Cos(angleStep), sImag = MathF.Sin(angleStep);
                int half = len / 2;
                for (int m = 0; m < half; m++)
                {
                    int k = i + m;
                    int l = k + half;
                    float tr = wReal * real[l] - wImag * imag[l];
                    float ti = wReal * imag[l] + wImag * real[l];
                    real[l] = real[k] - tr;
                    imag[l] = imag[k] - ti;
                    real[k] += tr;
                    imag[k] += ti;
                    float nextWr = wReal * sReal - wImag * sImag;
                    wImag = wReal * sImag + wImag * sReal;
                    wReal = nextWr;
                }
            }
        }

        float[] magnitude = new float[n / 2 + 1];
        for (int i = 0; i <= n / 2; i++)
            magnitude[i] = MathF.Sqrt(real[i] * real[i] + imag[i] * imag[i]) / n;
        return magnitude;
    }
}

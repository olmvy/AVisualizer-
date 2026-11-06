namespace OLMVY.Audio.Synchronization;

using System;

/// <summary>
/// Aligns audio playback position with the render clock.
/// Keeps rendering synchronized to audio without blocking either thread.
/// </summary>
public sealed class AudioRenderClock : IDisposable
{
    private double _audioSeconds;
    private readonly object _lock = new();

    public double AudioSeconds
    {
        get { lock (_lock) return _audioSeconds; }
        set { lock (_lock) _audioSeconds = value; }
    }

    /// <summary>Returns the delta between audio time and render time in seconds.</summary>
    public double GetLatency(double renderSeconds)
    {
        lock (_lock)
            return _audioSeconds - renderSeconds;
    }

    public void Dispose() { }
}

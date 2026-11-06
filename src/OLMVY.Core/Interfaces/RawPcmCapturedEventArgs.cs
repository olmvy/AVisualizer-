namespace OLMVY.Core.Interfaces;

using NAudio.Wave;

/// <summary>
/// Event arguments for raw PCM data captured from WASAPI loopback.
/// </summary>
public sealed class RawPcmCapturedEventArgs : EventArgs
{
    public byte[] Buffer { get; }
    public int BytesRecorded { get; }
    public WaveFormat WaveFormat { get; }

    public RawPcmCapturedEventArgs(byte[] buffer, int bytesRecorded, WaveFormat waveFormat)
    {
        Buffer = buffer;
        BytesRecorded = bytesRecorded;
        WaveFormat = waveFormat;
    }
}

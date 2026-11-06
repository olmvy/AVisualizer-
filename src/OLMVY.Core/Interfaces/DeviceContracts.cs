namespace OLMVY.Core.Interfaces;

/// <summary>
/// Enumerates available Windows audio output devices for WASAPI loopback capture.
/// </summary>
public interface IAudioDeviceService
{
    /// <summary>All loopback-capable output devices.</summary>
    IEnumerable<AudioOutputDevice> GetOutputDevices();

    /// <summary>The currently selected loopback device, if any.</summary>
    AudioOutputDevice? SelectedDevice { get; }

    void SelectDevice(string deviceId);
}

/// <summary>
/// Represents a Windows audio output device.
/// </summary>
public sealed class AudioOutputDevice
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? FriendlyName { get; set; }
    public bool IsDefault { get; set; }
    public bool SupportsLoopback { get; set; }
}

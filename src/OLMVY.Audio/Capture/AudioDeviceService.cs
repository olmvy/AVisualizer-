namespace OLMVY.Audio.Capture;

using System.Linq;
using OLMVY.Core.Interfaces;

/// <summary>
/// Enumerates Windows audio output devices usable for WASAPI loopback capture.
/// </summary>
public sealed class AudioDeviceService : IAudioDeviceService
{
    private readonly NAudio.CoreAudioApi.MMDeviceEnumerator _enumerator = new();

    public IEnumerable<AudioOutputDevice> GetOutputDevices()
    {
        var devices = _enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active);
        foreach (var d in devices)
        {
            yield return new AudioOutputDevice
            {
                Id = d.ID,
                Name = d.FriendlyName ?? d.ID,
                FriendlyName = d.FriendlyName,
                IsDefault = d.ID == _enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Console)?.ID,
                SupportsLoopback = true,
            };
        }
    }

    public AudioOutputDevice? SelectedDevice { get; private set; }

    public void SelectDevice(string deviceId)
    {
        var dev = GetOutputDevices().FirstOrDefault(d => d.Id == deviceId);
        if (dev != null) SelectedDevice = dev;
    }
}

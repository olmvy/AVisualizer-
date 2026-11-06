namespace OLMVY.Infrastructure.DeviceManagement;

using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using System;
using System.Collections.Generic;

/// <summary>
/// Manages audio output device enumeration and change notification.
/// </summary>
public sealed class DeviceManager : IDeviceManager, IDisposable
{
    private readonly NAudio.CoreAudioApi.MMDeviceEnumerator _enumerator = new();
    private bool _disposed;

    public IEnumerable<AudioOutputDevice> EnumerateOutputDevices()
    {
        var devices = new List<AudioOutputDevice>();
        var endpoints = _enumerator.EnumerateAudioEndPoints(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.DeviceState.Active);
        var defaultEndpoint = _enumerator.GetDefaultAudioEndpoint(NAudio.CoreAudioApi.DataFlow.Render, NAudio.CoreAudioApi.Role.Console);

        foreach (var ep in endpoints)
        {
            devices.Add(new AudioOutputDevice
            {
                Id = ep.ID,
                Name = ep.FriendlyName ?? ep.ID,
                FriendlyName = ep.FriendlyName,
                IsDefault = defaultEndpoint?.ID == ep.ID,
                SupportsLoopback = true,
            });
        }
        return devices;
    }

    public event EventHandler<AudioOutputDevice>? DeviceAdded;
    public event EventHandler<AudioOutputDevice>? DeviceRemoved;
    public event EventHandler? DefaultDeviceChanged;

    public void Dispose()
    {
        if (_disposed) return;
        _enumerator.Dispose();
        _disposed = true;
    }
}

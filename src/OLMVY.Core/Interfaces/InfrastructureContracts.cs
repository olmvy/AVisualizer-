namespace OLMVY.Core.Infrastructure;

/// <summary>
/// Structured logging abstraction.
/// </summary>
public interface ILoggerAdapter
{
    void Debug(string message, params object[]? properties);
    void Information(string message, params object[]? properties);
    void Warning(string message, params object[]? properties);
    void Error(string message, params object[]? properties);
    void Error(Exception exception, string message, params object[]? properties);
}

/// <summary>
/// Manages audio device discovery and change notification.
/// </summary>
public interface IDeviceManager
{
    IEnumerable<OLMVY.Core.Interfaces.AudioOutputDevice> EnumerateOutputDevices();
    event EventHandler<OLMVY.Core.Interfaces.AudioOutputDevice>? DeviceAdded;
    event EventHandler<OLMVY.Core.Interfaces.AudioOutputDevice>? DeviceRemoved;
    event EventHandler? DefaultDeviceChanged;
}

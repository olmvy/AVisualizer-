namespace OLMVY.Infrastructure.Logging;

using OLMVY.Core.Infrastructure;
using Serilog;
using System;

/// <summary>
/// Structured logger adapter backed by Serilog (file + console sinks).
/// </summary>
public sealed class SerilogLoggerAdapter : ILoggerAdapter, IDisposable
{
    private readonly Serilog.Core.Logger _log;
    private bool _disposed;

    public SerilogLoggerAdapter(string logFilePath = "logs/olmvy.log")
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(logFilePath) ?? ".");
        }
        catch { }

        _log = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Console(outputTemplate: "[{HH:mm:ss}] {Level:u3} {Message:lj}{NewLine}{Exception}")
            .WriteTo.File(logFilePath, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7)
            .CreateLogger();
    }

    public void Debug(string message, params object[]? properties) => _log.Debug(message, properties);
    public void Information(string message, params object[]? properties) => _log.Information(message, properties);
    public void Warning(string message, params object[]? properties) => _log.Warning(message, properties);
    public void Error(string message, params object[]? properties) => _log.Error(message, properties);
    public void Error(Exception exception, string message, params object[]? properties) => _log.Error(exception, message, properties);

    public void Dispose()
    {
        if (_disposed) return;
        _log.Dispose();
        _disposed = true;
    }
}

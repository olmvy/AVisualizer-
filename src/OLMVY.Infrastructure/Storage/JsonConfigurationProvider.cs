namespace OLMVY.Infrastructure.Storage;

using OLMVY.Core.Configuration;
using System;
using System.IO;
using System.Text.Json;

/// <summary>
/// Persists application configuration as JSON.
/// </summary>
public sealed class JsonConfigurationProvider : IConfigurationProvider, IDisposable
{
    private readonly string _configPath;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private bool _disposed;

    public JsonConfigurationProvider(string? configPath = null)
    {
        _configPath = configPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OLMVY Visualizer", "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(_configPath) ?? ".");
    }

    public AppConfiguration Load()
    {
        if (!File.Exists(_configPath)) return new AppConfiguration();
        try
        {
            string json = File.ReadAllText(_configPath);
            var config = JsonSerializer.Deserialize<AppConfiguration>(json, _options);
            return config ?? new AppConfiguration();
        }
        catch
        {
            return new AppConfiguration();
        }
    }

    public void Save(AppConfiguration config)
    {
        string json = JsonSerializer.Serialize(config, _options);
        File.WriteAllText(_configPath, json);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}

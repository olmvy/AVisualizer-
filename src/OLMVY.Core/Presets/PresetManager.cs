namespace OLMVY.Core.Presets;

using OLMVY.Core.Configuration;
using OLMVY.Core.Visualization;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

/// <summary>
/// Manages preset loading, saving, duplication, and deletion as JSON files.
/// Presets capture a complete visual + audio configuration.
/// </summary>
public sealed class PresetManager : IDisposable
{
    private readonly string _presetsDir;
    private readonly JsonSerializerOptions _options = new() { WriteIndented = true };
    private bool _disposed;

    public PresetManager(string? presetsDir = null)
    {
        _presetsDir = presetsDir ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "OLMVY Visualizer", "Presets");
        Directory.CreateDirectory(_presetsDir);
    }

    public IEnumerable<Preset> GetAll()
    {
        var result = new List<Preset>();
        if (!Directory.Exists(_presetsDir)) return result;
        foreach (var file in Directory.GetFiles(_presetsDir, "*.json"))
        {
            try
            {
                string json = File.ReadAllText(file);
                var preset = JsonSerializer.Deserialize<Preset>(json, _options);
                if (preset != null) result.Add(preset);
            }
            catch { /* skip corrupt preset files */ }
        }
        return result;
    }

    public Preset? GetById(string id)
    {
        foreach (var preset in GetAll())
        {
            if (preset.Id == id) return preset;
        }
        return null;
    }

    public void Save(Preset preset)
    {
        preset.ModifiedAt = DateTime.UtcNow;
        string json = JsonSerializer.Serialize(preset, _options);
        File.WriteAllText(Path.Combine(_presetsDir, $"{preset.Id}.json"), json);
    }

    public void Delete(string id)
    {
        string path = Path.Combine(_presetsDir, $"{id}.json");
        if (File.Exists(path)) File.Delete(path);
    }

    public Preset Duplicate(string id)
    {
        var original = GetById(id) ?? throw new InvalidOperationException($"Preset not found: {id}");
        var copy = new Preset
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = original.Name + " (Copy)",
            Description = original.Description,
            EffectType = original.EffectType,
            Config = new EffectConfig
            {
                Sensitivity = original.Config.Sensitivity,
                BassResponse = original.Config.BassResponse,
                TrebleResponse = original.Config.TrebleResponse,
                Glow = original.Config.Glow,
                ParticleDensity = original.Config.ParticleDensity,
                Speed = original.Config.Speed,
                Rotation = original.Config.Rotation,
                Color = original.Config.Color,
                Background = original.Config.Background,
                CameraSpeed = original.Config.CameraSpeed,
                CameraDepth = original.Config.CameraDepth,
            },
            CreatedAt = DateTime.UtcNow,
            ModifiedAt = DateTime.UtcNow,
        };
        Save(copy);
        return copy;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
    }
}

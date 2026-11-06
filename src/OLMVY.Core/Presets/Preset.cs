namespace OLMVY.Core.Presets;

/// <summary>
/// A named, JSON-serializable preset that captures a complete visual + audio configuration.
/// </summary>
public sealed class Preset
{
    public string Id { get; set; } = System.Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string EffectType { get; set; } = string.Empty;
    public OLMVY.Core.Visualization.EffectConfig Config { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Manages loading, saving, duplicating, and deleting presets as JSON files.
/// </summary>
public interface IPresetManager
{
    IEnumerable<Preset> GetAll();
    Preset? GetById(string id);
    void Save(Preset preset);
    void Delete(string id);
    Preset Duplicate(string id);
}

/// <summary>
/// Built-in presets shipped with the application.
/// </summary>
public static class BuiltInPresets
{
    public static readonly Preset[] Defaults =
    {
        new Preset
        {
            Id = "cyberpunk",
            Name = "Cyberpunk",
            Description = "High-contrast neon radial spectrum with deep bass response.",
            EffectType = "RadialSpectrum",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 1.2f,
                BassResponse = 1.5f,
                TrebleResponse = 0.8f,
                Glow = 0.9f,
                Color = new System.Numerics.Vector3(0f, 1f, 1f),
                Background = new System.Numerics.Vector3(0.02f, 0.02f, 0.05f),
                Speed = 1.0f,
                Rotation = 0.5f,
            },
        },
        new Preset
        {
            Id = "neon-pulse",
            Name = "Neon Pulse",
            Description = "Bass-driven pulse with magenta/cyan accents.",
            EffectType = "Waveform",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 1.0f,
                BassResponse = 1.8f,
                TrebleResponse = 0.6f,
                Glow = 1.0f,
                Color = new System.Numerics.Vector3(1f, 0f, 1f),
                Background = new System.Numerics.Vector3(0.01f, 0.01f, 0.02f),
                Speed = 1.2f,
            },
        },
        new Preset
        {
            Id = "cosmic-particles",
            Name = "Cosmic Particles",
            Description = "Thousands of GPU particles drifting through deep space.",
            EffectType = "Particles",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 0.8f,
                BassResponse = 1.2f,
                TrebleResponse = 1.0f,
                Glow = 0.7f,
                ParticleDensity = 1.2f,
                Color = new System.Numerics.Vector3(0.6f, 0.4f, 1f),
                Background = new System.Numerics.Vector3(0.005f, 0.005f, 0.015f),
                Speed = 0.6f,
                CameraDepth = 20f,
            },
        },
        new Preset
        {
            Id = "deep-bass",
            Name = "Deep Bass",
            Description = "Sub-bass focused tunnel with heavy low-end pulses.",
            EffectType = "Tunnel",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 1.3f,
                BassResponse = 2.0f,
                TrebleResponse = 0.3f,
                Glow = 0.6f,
                Color = new System.Numerics.Vector3(0f, 0.8f, 1f),
                Background = new System.Numerics.Vector3(0.01f, 0.01f, 0.02f),
                Speed = 1.5f,
                CameraDepth = 12f,
            },
        },
        new Preset
        {
            Id = "synthwave",
            Name = "Synthwave",
            Description = "Retro 80s aesthetic with grid and sunset gradient.",
            EffectType = "Tunnel",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 0.9f,
                BassResponse = 1.0f,
                TrebleResponse = 1.2f,
                Glow = 0.8f,
                Color = new System.Numerics.Vector3(1f, 0.2f, 0.6f),
                Background = new System.Numerics.Vector3(0.05f, 0.02f, 0.08f),
                Speed = 0.9f,
                CameraDepth = 15f,
            },
        },
        new Preset
        {
            Id = "minimal-spectrum",
            Name = "Minimal Spectrum",
            Description = "Clean, subtle radial spectrum for focused listening.",
            EffectType = "RadialSpectrum",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 0.7f,
                BassResponse = 0.8f,
                TrebleResponse = 0.8f,
                Glow = 0.3f,
                Color = new System.Numerics.Vector3(1f, 1f, 1f),
                Background = new System.Numerics.Vector3(0.02f, 0.02f, 0.02f),
                Speed = 0.4f,
            },
        },
        new Preset
        {
            Id = "aurora",
            Name = "Aurora",
            Description = "Fluid, slowly shifting waves with soft color gradients.",
            EffectType = "FluidWaves",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 0.6f,
                BassResponse = 0.9f,
                TrebleResponse = 1.1f,
                Glow = 0.5f,
                Color = new System.Numerics.Vector3(0.2f, 0.9f, 0.7f),
                Background = new System.Numerics.Vector3(0.01f, 0.01f, 0.02f),
                Speed = 0.3f,
            },
        },
        new Preset
        {
            Id = "digital-storm",
            Name = "Digital Storm",
            Description = "High-energy particle storm reacting to treble and beat.",
            EffectType = "Particles",
            Config = new OLMVY.Core.Visualization.EffectConfig
            {
                Sensitivity = 1.4f,
                BassResponse = 1.3f,
                TrebleResponse = 1.6f,
                Glow = 1.0f,
                ParticleDensity = 1.5f,
                Color = new System.Numerics.Vector3(0.1f, 0.9f, 1f),
                Background = new System.Numerics.Vector3(0.005f, 0.005f, 0.01f),
                Speed = 1.8f,
                CameraDepth = 25f,
            },
        },
    };
}

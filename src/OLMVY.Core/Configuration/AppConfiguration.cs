namespace OLMVY.Core.Configuration;

/// <summary>
/// Graphics quality profiles used to scale rendering complexity.
/// </summary>
public enum GraphicsQuality
{
    Low,
    Medium,
    High,
}

/// <summary>
/// Application-wide configuration.
/// </summary>
public sealed class AppConfiguration
{
    public GraphicsQuality GraphicsQuality { get; set; } = GraphicsQuality.Medium;
    public int TargetFps { get; set; } = 60;
    public bool VSync { get; set; } = true;
    public int RadialBarCount { get; set; } = 128;
    public int ParticleCount { get; set; } = 5000;
    public float AudioSmoothingAttack { get; set; } = 0.1f;
    public float AudioSmoothingRelease { get; set; } = 0.3f;
    public int ExportWidth { get; set; } = 1920;
    public int ExportHeight { get; set; } = 1080;
    public int ExportFps { get; set; } = 60;
    public string ExportCodec { get; set; } = "h264";
    public string ExportAudioCodec { get; set; } = "aac";
    public string OutputDirectory { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    public bool EnableLoopbackCapture { get; set; } = true;
    public string LoopbackDeviceId { get; set; } = string.Empty;
}

/// <summary>
/// Interface for reading and writing application configuration.
/// </summary>
public interface IConfigurationProvider
{
    AppConfiguration Load();
    void Save(AppConfiguration config);
}

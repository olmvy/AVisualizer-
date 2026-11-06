namespace OLMVY.Core.Visualization;

using OLMVY.Core.Audio;

/// <summary>
/// Configuration for a visual effect.
/// </summary>
public sealed class EffectConfig
{
    public float Sensitivity { get; set; } = 1f;
    public float BassResponse { get; set; } = 1f;
    public float TrebleResponse { get; set; } = 1f;
    public float Glow { get; set; } = 0.5f;
    public float ParticleDensity { get; set; } = 1f;
    public float Speed { get; set; } = 1f;
    public float Rotation { get; set; } = 0f;
    public System.Numerics.Vector3 Color { get; set; } = new System.Numerics.Vector3(1f, 1f, 1f);
    public System.Numerics.Vector3 Background { get; set; } = new System.Numerics.Vector3(0.05f, 0.05f, 0.08f);
    public float CameraSpeed { get; set; } = 1f;
    public float CameraDepth { get; set; } = 10f;
}

/// <summary>
/// Plugin-style interface for every visual effect.
/// Implementations must be independently initializable, updatable, renderable, resizable,
/// configurable, and disposable.
/// </summary>
public interface IVisualEffect : IDisposable
{
    /// <summary>One-time initialization with the OpenGL context.</summary>
    void Initialize(object glContext);

    /// <summary>Update effect state from the latest audio frame.</summary>
    void Update(AudioFrame audioFrame, float deltaSeconds);

    /// <summary>Render the effect to the current OpenGL context.</summary>
    void Render(object glContext, int width, int height);

    /// <summary>Handle resize of the render target.</summary>
    void Resize(int width, int height);

    /// <summary>Apply a configuration change at runtime.</summary>
    void Configure(EffectConfig config);

    /// <summary>Release all GPU and unmanaged resources.</summary>
    new void Dispose();
}

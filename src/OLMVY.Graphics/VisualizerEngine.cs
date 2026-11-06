namespace OLMVY.Graphics;

using OLMVY.Core.Audio;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Core.Visualization;
using OLMVY.Graphics.Effects;
using OLMVY.Graphics.OpenGL;
using OpenTK.Graphics.OpenGL4;
using System;
using System.Collections.Concurrent;

/// <summary>
/// Visualizer engine: OpenGL initialization, rendering, effect selection,
/// effect configuration, GPU resource management, resizing, and shutdown.
///
/// Merges the former GlRenderer and EffectFactory into a single component.
///
/// OpenGL Context Lifecycle:
/// All OpenGL resource creation, effect initialization, effect switching, and
/// disposal must occur while the GlWpfControl's OpenGL context is current — i.e.
/// from within the control's Render event handler or methods synchronously
/// called from that handler. UI-thread requests (effect switching, disposal) are
/// always queued and applied during the next valid render callback.
/// </summary>
public sealed class VisualizerEngine : IRenderService, IDisposable
{
    private readonly ILoggerAdapter _logger;
    private readonly ShaderManager _shaderManager;
    private readonly GlContext _glContext;
    private bool _disposed;
    private IVisualEffect? _activeEffect;
    private bool _defaultEffectInitialized;
    private int _width;
    private int _height;
    private double _lastFrameTime;
    private readonly ConcurrentQueue<Action> _uiThreadRequests = new();

    public VisualizerEngine(
        ILoggerAdapter logger,
        ShaderManager shaderManager,
        GlContext glContext)
    {
        _logger = logger;
        _shaderManager = shaderManager;
        _glContext = glContext;
    }

    /// <summary>
    /// Called by the host from the GlWpfControl Loaded event. Records that the
    /// engine is started. Does NOT create any OpenGL resources here — the context
    /// may not be current on the Loaded thread. GPU initialization happens on the
    /// first render callback.
    /// </summary>
    public void Start(IntPtr hostWindowHandle)
    {
        _lastFrameTime = DateTime.UtcNow.TimeOfDay.TotalSeconds;
        _logger.Information("Visualizer engine started.");
    }

    public void Stop()
    {
        // Dispose the active effect's GPU resources while the OpenGL context
        // may still be current (e.g. called from GlWpfControl.Unloaded before
        // context destruction). If the context is no longer current, the GL
        // calls inside Dispose() will fail safely and are caught here; the
        // context destruction itself releases remaining GPU resources.
        if (_activeEffect != null)
        {
            try { _activeEffect.Dispose(); } catch { }
            _activeEffect = null;
        }
        _defaultEffectInitialized = false;
    }

    /// <summary>
    /// Queues an effect-switch request from the UI thread. The actual switch
    /// is always applied inside the render callback where the OpenGL context
    /// is current. Never applies directly from the UI thread.
    /// </summary>
    public void SetEffect(string effectTypeId)
    {
        if (_disposed) return;
        _uiThreadRequests.Enqueue(() => SetEffectInternal(effectTypeId));
    }

    private void SetEffectInternal(string effectTypeId)
    {
        var effect = (IVisualEffect)(effectTypeId switch
        {
            "RadialSpectrum" => new RadialSpectrumEffect(_logger),
            "Particles" => new ParticleEffect(_logger),
            "FluidWaves" => new FluidWavesEffect(),
            "Tunnel" => new TunnelEffect(),
            "Waveform" => new WaveformEffect(),
            _ => throw new NotSupportedException($"Unknown effect type: {effectTypeId}")
        });

        // Dispose the previous effect while the OpenGL context is current.
        if (_activeEffect != null)
        {
            try { _activeEffect.Dispose(); } catch { }
        }

        _activeEffect = effect;
        if (_activeEffect != null)
        {
            _glContext.MakeCurrent();
            _activeEffect.Initialize(_glContext);
        }

        _logger.Information("Activated visual effect: {Effect}.", effectTypeId);
    }

    public void ConfigureEffect(EffectConfig config)
    {
        _activeEffect?.Configure(config);
    }

    /// <summary>
    /// Applies any queued UI-thread requests (effect switches, resizes) before
    /// rendering. Must be called from the GlWpfControl render callback where
    /// the context is current.
    /// </summary>
    public void ApplyPendingRequests()
    {
        while (_uiThreadRequests.TryDequeue(out var action))
        {
            try { action(); }
            catch (Exception ex) { _logger.Error(ex, "Failed to apply pending UI-thread request."); }
        }
    }

    /// <summary>
    /// Update effect state from the latest audio frame. Called by host before Render.
    /// Initializes the default RadialSpectrum effect on the first call, when the
    /// OpenGL context is guaranteed current.
    /// </summary>
    public void Update(AudioFrame frame, float deltaSeconds)
    {
        ApplyPendingRequests();

        // Initialize the default effect during the first valid render callback.
        if (!_defaultEffectInitialized && _activeEffect == null)
        {
            try
            {
                SetEffectInternal("RadialSpectrum");
                _defaultEffectInitialized = true;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Failed to activate default visual effect.");
            }
        }

        _activeEffect?.Update(frame, deltaSeconds);
    }

    /// <summary>
    /// Render the active effect. Called by host from GlWpfControl's Render event.
    /// </summary>
    public void Render()
    {
        if (_activeEffect == null) return;

        double now = DateTime.UtcNow.TimeOfDay.TotalSeconds;
        float delta = (float)(now - _lastFrameTime);
        _lastFrameTime = now;

        _glContext.MakeCurrent();

        GL.Viewport(0, 0, _width, _height);
        GL.ClearColor(0.02f, 0.02f, 0.04f, 1f);
        GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        GL.Enable(EnableCap.Blend);
        GL.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);

        _activeEffect.Render(_glContext, _width, _height);
    }

    public void Resize(int width, int height)
    {
        _width = Math.Max(1, width);
        _height = Math.Max(1, height);
        // Queue the effect resize so it runs with the GL context current.
        _uiThreadRequests.Enqueue(() => _activeEffect?.Resize(_width, _height));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        Stop();
        _glContext.Dispose();
    }
}

using System;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using System.Windows.Controls;
using System.Windows.Interop;
using OLMVY.Core.Audio;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OpenTK.Wpf;

namespace OLMVY.App.Views;

public partial class VisualizerView : Page
{
    private readonly GlWpfControl _glControl;
    private readonly IRenderService _renderer;
    private readonly IAudioAnalysisService _analysis;
    private readonly ILoggerAdapter? _logger;
    private AudioFrame _latestFrame = AudioFrame.Empty;

    // Monotonic clock for frame delta — avoids wall-clock jumps at midnight or
    // from system time adjustments.
    private long _lastFrameTimestamp = 0;
    private readonly double _timestampFrequency = 1.0 / Stopwatch.Frequency;
    private bool _audioSubscribed;

    public VisualizerView()
    {
        InitializeComponent();

        // OpenTK.Wpf GlWpfControl is a native WPF control; add it directly to the grid.
        _glControl = new GlWpfControl();
        GlRoot.Children.Add(_glControl);

        // Resolve services from DI (set by Program via App.SetServiceProvider).
        _renderer = App.Services?.GetRequiredService<IRenderService>()
            ?? throw new InvalidOperationException("IRenderService not registered.");
        _analysis = App.Services?.GetRequiredService<IAudioAnalysisService>()
            ?? throw new InvalidOperationException("IAudioAnalysisService not registered.");
        _logger = App.Services?.GetService<ILoggerAdapter>();

        // Hook into the OpenTK.Wpf render lifecycle so OpenGL calls
        // occur with the correct context current.
        // The handler is async void because the GlWpfControl.Render event
        // signature is EventHandler and cannot return Task. All exceptions
        // are caught at the boundary to avoid unhandled async-void crashes.
        _glControl.Render += async (s, e) =>
        {
            // If the OpenGL context is lost, stop all GL work immediately.
            if (!_glContextValid) return;

            try
            {
                // Normal render loop: only Update + Render. No GPU readback,
                // no frame capture — recording is deferred to Version 1.1.
                double now = Stopwatch.GetTimestamp();
                float delta = (float)((now - _lastFrameTimestamp) * _timestampFrequency);
                _lastFrameTimestamp = now;

                // Clamp abnormal delta values (e.g. after debugger break or
                // process suspension) to a documented safe range.
                if (delta < 0f || delta > 1f)
                    delta = 1f / 60f;

                _renderer.Update(_latestFrame, delta);
                if (_renderer is OLMVY.Graphics.VisualizerEngine visualizer)
                    visualizer.ApplyPendingRequests();
                _renderer.Render();
            }
            catch (OperationCanceledException)
            {
                // Cancellation at the top-level boundary: stop gracefully.
                _logger?.Information("Render event cancelled; stopping gracefully.");
            }
            catch (Exception ex) when (IsGlContextFailure(ex))
            {
                // Actual OpenGL context/device/render failure — disable GL.
                _glContextValid = false;
                _logger?.Error(ex, "OpenGL context failure; rendering disabled.");
            }
            catch (Exception ex)
            {
                // Any other unexpected exception at the render boundary: log and
                // continue rendering on the next frame.
                _logger?.Error(ex, "Unexpected render boundary exception; rendering continues.");
            }
        };

        // Connect control size changes to IRenderService.Resize so the viewport
        // and effect geometry match the actual render surface dimensions.
        _glControl.Resized += (s, e) =>
        {
            _renderer.Resize((int)e.Width, (int)e.Height);
        };

        _glControl.Loaded += (s, e) =>
        {
            // OpenGL context is available after the control is loaded.
            // Effect activation (default RadialSpectrum) happens in GlRenderer.Start().
            var mainWindow = System.Windows.Application.Current?.MainWindow
                ?? throw new InvalidOperationException("MainWindow not available.");

            var handle = new WindowInteropHelper(mainWindow).Handle;
            _renderer.Start(handle);
            _glContextValid = true;

            // Re-subscribe to audio frames when the view becomes active again.
            // Guard against duplicate subscriptions if Loaded fires more than once.
            if (!_audioSubscribed)
            {
                _analysis.FrameReady += OnAudioFrameReady;
                _audioSubscribed = true;
            }
        };

        _glControl.Unloaded += (s, e) =>
        {
            // Stop rendering first so no further GL work is queued.
            _renderer.Stop();
            _glContextValid = false;

            // Unsubscribe from audio frames when the view becomes inactive.
            if (_audioSubscribed)
            {
                _analysis.FrameReady -= OnAudioFrameReady;
                _audioSubscribed = false;
            }
        };
    }

    /// <summary>Switches the active visual effect by effect type ID.</summary>
    public void SetEffect(string effectTypeId)
    {
        try
        {
            if (_renderer is OLMVY.Graphics.VisualizerEngine visualizer)
                visualizer.SetEffect(effectTypeId);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Failed to switch visual effect to {Effect}.", effectTypeId);
        }
    }

    /// <summary>Applies configuration changes to the active effect.</summary>
    public void ConfigureEffect(OLMVY.Core.Visualization.EffectConfig config)
    {
        try
        {
            if (_renderer is OLMVY.Graphics.VisualizerEngine visualizer)
                visualizer.ConfigureEffect(config);
        }
        catch (Exception ex)
        {
            _logger?.Error(ex, "Failed to configure visual effect.");
        }
    }

    // Recording is deferred to Version 1.1; the GL context validity flag is
    // retained for render-failure handling but no recording state is tracked.
    private bool _glContextValid = true;

    /// <summary>
    /// Determines whether an exception represents an actual OpenGL context/
    /// device/render failure (as opposed to a transient rendering error).
    /// </summary>
    private static bool IsGlContextFailure(Exception ex)
    {
        var msg = (ex.Message ?? string.Empty).ToLowerInvariant();
        return msg.Contains("opengl") ||
               msg.Contains("glcontext") ||
               msg.Contains("graphics device") ||
               msg.Contains("device lost") ||
               msg.Contains("device removed") ||
               ex is InvalidOperationException ioe &&
               (ioe.Message.Contains("context") || ioe.Message.Contains("device"));
    }

    private void OnAudioFrameReady(object? sender, AudioFrame frame)
    {
        _latestFrame = frame;
    }
}

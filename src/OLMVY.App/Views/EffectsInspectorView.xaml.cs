using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using OLMVY.App.ViewModels;
using OLMVY.Core.Visualization;
using System.Collections.Generic;

namespace OLMVY.App.Views;

public partial class EffectsInspectorView : Page
{
    private MainViewModel? _vm;
    private EffectConfig _currentConfig = new();

    public EffectsInspectorView()
    {
        InitializeComponent();
    }

    protected override void OnInitialized(System.EventArgs e)
    {
        base.OnInitialized(e);
        Loaded += EffectsInspectorView_Loaded;
    }

    private void EffectsInspectorView_Loaded(object? sender, System.Windows.RoutedEventArgs e)
    {
        _vm = DataContext as MainViewModel;
        if (_vm == null) return;

        // When the active effect changes, reconfigure the inspector defaults.
        _vm.PropertyChanged += (s, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.ActiveEffect))
            {
                ApplyDefaultsForEffect(_vm.ActiveEffect);
            }
        };

        ApplyDefaultsForEffect(_vm.ActiveEffect);
    }

    private void ApplyDefaultsForEffect(string? effectId)
    {
        _currentConfig = effectId switch
        {
            "RadialSpectrum" => new EffectConfig { Sensitivity = 1.2f, BassResponse = 1.5f, TrebleResponse = 0.8f, Glow = 0.9f },
            "Particles" => new EffectConfig { Sensitivity = 0.8f, BassResponse = 1.2f, TrebleResponse = 1.0f, ParticleDensity = 1.2f, Speed = 0.6f },
            "FluidWaves" => new EffectConfig { Sensitivity = 0.6f, BassResponse = 0.9f, TrebleResponse = 1.1f, Glow = 0.5f, Speed = 0.3f },
            "Tunnel" => new EffectConfig { Sensitivity = 1.3f, BassResponse = 2.0f, TrebleResponse = 0.3f, Glow = 0.6f, Speed = 1.5f },
            "Waveform" => new EffectConfig { Sensitivity = 1.0f, BassResponse = 1.0f, TrebleResponse = 1.0f, Speed = 1.0f },
            _ => new EffectConfig(),
        };
    }

    // Slider change handlers forward configuration to the active effect via the renderer.
    private void OnSliderValueChanged(object? sender, System.Windows.RoutedPropertyChangedEventArgs<double> e)
    {
        if (_vm == null) return;

        // Map each slider to an EffectConfig property by name/tag.
        var slider = sender as System.Windows.Controls.Slider;
        if (slider == null) return;

        var config = new EffectConfig
        {
            Sensitivity = _currentConfig.Sensitivity,
            BassResponse = _currentConfig.BassResponse,
            TrebleResponse = _currentConfig.TrebleResponse,
            Glow = _currentConfig.Glow,
            ParticleDensity = _currentConfig.ParticleDensity,
            Speed = _currentConfig.Speed,
            Rotation = _currentConfig.Rotation,
            Color = _currentConfig.Color,
            Background = _currentConfig.Background,
            CameraSpeed = _currentConfig.CameraSpeed,
            CameraDepth = _currentConfig.CameraDepth,
        };
        switch (slider.Name)
        {
            case "SldSensitivity": config.Sensitivity = (float)e.NewValue; break;
            case "SldBass": config.BassResponse = (float)e.NewValue; break;
            case "SldTreble": config.TrebleResponse = (float)e.NewValue; break;
            case "SldGlow": config.Glow = (float)e.NewValue; break;
            case "SldParticleDensity": config.ParticleDensity = (float)e.NewValue; break;
            case "SldSpeed": config.Speed = (float)e.NewValue; break;
            case "SldRotation": config.Rotation = (float)e.NewValue; break;
            case "SldCameraSpeed": config.CameraSpeed = (float)e.NewValue; break;
            case "SldCameraDepth": config.CameraDepth = (float)e.NewValue; break;
            default: return;
        }

        _currentConfig = config;

        // Apply to the active effect through VisualizerView.
        if (System.Windows.Application.Current?.MainWindow is OLMVY.App.Views.MainWindow mainWindow)
        {
            // Find VisualizerView within MainWindow's content.
            foreach (var child in FindVisualChildren<OLMVY.App.Views.VisualizerView>(mainWindow))
            {
                child.ConfigureEffect(config);
                break;
            }
        }
    }

    private static IEnumerable<T> FindVisualChildren<T>(DependencyObject depObj) where T : DependencyObject
    {
        if (depObj == null) yield break;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(depObj); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(depObj, i);
            if (child is T t) yield return t;
            foreach (var grandchild in FindVisualChildren<T>(child))
                yield return grandchild;
        }
    }
}

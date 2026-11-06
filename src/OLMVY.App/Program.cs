namespace OLMVY.App;

using Microsoft.Extensions.DependencyInjection;
using OLMVY.Core.Infrastructure;
using OLMVY.Core.Interfaces;
using OLMVY.Audio;
using OLMVY.Audio.Capture;
using OLMVY.Audio.Decoding;
using OLMVY.Audio.DSP;
using OLMVY.Audio.Playback;
using OLMVY.Graphics;
using OLMVY.Graphics.OpenGL;
using OLMVY.Infrastructure.Logging;
using OLMVY.Infrastructure.Storage;
using OLMVY.Infrastructure.DeviceManagement;
using OLMVY.Native;
using OLMVY.App.ViewModels;
using OLMVY.App.Views;
using System;

/// <summary>
/// Application entry point. Builds the application service container,
/// configures logging, and launches the WPF shell.
///
/// Recording (LiveRecorder) and MP4 export are Version 1.1 features and are
/// intentionally not registered in Version 1.0.
/// </summary>
public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        try
        {
            var services = new ServiceCollection();

            // Logging
            var logger = new SerilogLoggerAdapter("logs/olmvy.log");
            services.AddSingleton<ILoggerAdapter>(logger);

            // Configuration & storage
            services.AddSingleton<IConfigurationProvider, JsonConfigurationProvider>();
            services.AddSingleton<PresetManager>();
            services.AddSingleton<IDeviceManager, DeviceManager>();
            services.AddSingleton<IAudioDeviceService, AudioDeviceService>();

            // DSP
            services.AddSingleton<IFftAnalyzer>(sp => new FftAnalyzerWrapper());
            services.AddSingleton<IFrequencyBandAnalyzer, FrequencyBandAnalyzer>();
            services.AddSingleton<IAmplitudeAnalyzer, AmplitudeAnalyzer>();
            services.AddSingleton<IBeatDetector, BeatDetector>();
            services.AddSingleton<ISmoother, Smoother>();

            // Audio analysis
            services.AddSingleton<AudioAnalyzer>();

            // Audio engine
            services.AddSingleton<WasapiPlaybackEngine>();
            services.AddSingleton<WasapiLoopbackCaptureService>();
            services.AddSingleton<AudioEngine>();

            // Register IAudioAnalysisService as the AudioEngine
            services.AddSingleton<IAudioAnalysisService>(sp => sp.GetRequiredService<AudioEngine>());

            // Graphics
            services.AddSingleton<GlContext>(sp => new GlContext(3, 3));
            services.AddSingleton<ShaderManager>();
            services.AddSingleton<VisualizerEngine>();

            // Register IRenderService as the VisualizerEngine
            services.AddSingleton<IRenderService>(sp => sp.GetRequiredService<VisualizerEngine>());

            // Views
            services.AddSingleton<MainViewModel>();
            services.AddSingleton<MainWindow>(sp => new MainWindow(sp.GetRequiredService<MainViewModel>()));

            var provider = services.BuildServiceProvider();
            App.SetServiceProvider(provider);

            var app = new App();
            app.InitializeComponent();
            var mainWindow = provider.GetRequiredService<MainWindow>();
            app.Run(mainWindow);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Fatal startup error: {ex}");
            return 1;
        }
    }

    /// <summary>
    /// Managed FFT analyzer wrapper around the OLMVY.Audio.DSP.Fft static class.
    /// </summary>
    internal sealed class FftAnalyzerWrapper : IFftAnalyzer
    {
        public float[] ComputeMagnitude(float[] samples) => Fft.ComputeMagnitude(samples);
    }
}

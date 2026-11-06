namespace OLMVY.App.ViewModels;

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OLMVY.Core.Audio;
using OLMVY.Core.Interfaces;
using OLMVY.Core.Visualization;
using OLMVY.Core.Presets;
using OLMVY.Audio;
using OLMVY.Audio.Capture;
using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

/// <summary>
/// Shell view model for the OLMVY Visualizer main window.
/// Holds playback state, audio source info, active effect, and available effects.
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly AudioEngine _audio;
    private readonly IAudioDeviceService _deviceService;
    private readonly IRenderService _renderer;
    private readonly ILoggerAdapter? _logger;
    private readonly PresetManager? _presets;

    [ObservableProperty]
    private string _title = "OLMVY VISUALIZER";

    [ObservableProperty]
    private PlaybackState _playbackState = PlaybackState.Stopped;

    [ObservableProperty]
    private double _positionSeconds;

    [ObservableProperty]
    private double _durationSeconds;

    [ObservableProperty]
    private string _currentTrack = "No track loaded";

    [ObservableProperty]
    private string _positionText = "0:00";

    [ObservableProperty]
    private string _durationText = "0:00";

    [ObservableProperty]
    private string _audioSource = "File";

    [ObservableProperty]
    private string _activeEffect = "RadialSpectrum";

    [ObservableProperty]
    private ObservableCollection<string> _availableEffects = new()
    {
        "RadialSpectrum",
        "Particles",
        "FluidWaves",
        "Tunnel",
        "Waveform",
    };

    [ObservableProperty]
    private ObservableCollection<AudioOutputDevice> _audioDevices = new();

    [ObservableProperty]
    private string _selectedDeviceId = string.Empty;

    public ICommand PlayCommand { get; }
    public ICommand PauseCommand { get; }
    public ICommand StopCommand { get; }
    public ICommand OpenFileCommand { get; }
    public ICommand SwitchToFileCommand { get; }
    public ICommand SwitchToLiveCommand { get; }
    public ICommand SelectEffectCommand { get; }

    public MainViewModel(AudioEngine audio, IAudioDeviceService deviceService, IRenderService renderer,
        ILoggerAdapter? logger = null, PresetManager? presets = null)
    {
        _audio = audio;
        _deviceService = deviceService;
        _renderer = renderer;
        _logger = logger;
        _presets = presets;

        PlayCommand = new RelayCommand(() => _audio.Play());
        PauseCommand = new RelayCommand(() => _audio.Pause());
        StopCommand = new RelayCommand(() => _audio.Stop());
        OpenFileCommand = new RelayCommand(OpenFile);
        SwitchToFileCommand = new RelayCommand(() =>
        {
            if (!string.IsNullOrEmpty(CurrentTrack))
            {
                _audio.SwitchToFile(CurrentTrack);
            }
            AudioSource = "File";
        });
        SwitchToLiveCommand = new RelayCommand(() =>
        {
            _audio.SwitchToLiveLoopback(SelectedDeviceId);
            AudioSource = "Live";
        });
        SelectEffectCommand = new RelayCommand<string>(effectId =>
        {
            ActiveEffect = effectId;
            _renderer.SetEffect(effectId);
        });

        UpdateDevices();
    }

    private void UpdateDevices()
    {
        var devices = _deviceService.GetOutputDevices();
        AudioDevices = new ObservableCollection<AudioOutputDevice>(devices);
        var defaultDev = AudioDevices.FirstOrDefault(d => d.IsDefault);
        if (defaultDev != null)
            SelectedDeviceId = defaultDev.Id;
    }

    private void OpenFile()
    {
        var dlg = new OpenFileDialog
        {
            Filter = "Audio files (*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac)|*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac|All files (*.*)|*.*",
            Multiselect = false,
        };
        if (dlg.ShowDialog() == true)
        {
            try
            {
                _audio.SwitchToFile(dlg.FileName);
                CurrentTrack = Path.GetFileName(dlg.FileName);
                AudioSource = "File";
                _logger?.Information("Opened audio file: {File}.", dlg.FileName);
            }
            catch (Exception ex)
            {
                _logger?.Error(ex, "Failed to open audio file: {File}.", dlg.FileName);
                MessageBox.Show($"Failed to open file: {ex.Message}", "OLMVY Visualizer",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }

    public void UpdatePlaybackState(PlaybackState state)
    {
        PlaybackState = state;
    }

    public void UpdatePosition(double position, double duration)
    {
        PositionSeconds = position;
        DurationSeconds = duration;
        PositionText = FormatTime(position);
        DurationText = FormatTime(duration);
    }

    private static string FormatTime(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            return "0:00";
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{ts.Hours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes}:{ts.Seconds:D2}";
    }

    /// <summary>
    /// Simple ICommand implementation for RelayCommand.
    /// </summary>
    private sealed class RelayCommand : ICommand
    {
        private readonly Action _action;
        public event EventHandler? CanExecuteChanged;
        public RelayCommand(Action action) => _action = action;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _action();
    }

    private sealed class RelayCommand<T> : ICommand
    {
        private readonly Action<T> _action;
        public event EventHandler? CanExecuteChanged;
        public RelayCommand(Action<T> action) => _action = action;
        public bool CanExecute(object? parameter) => true;
        public void Execute(object? parameter) => _action((T)parameter!);
    }
}

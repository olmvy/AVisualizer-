using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Extensions.DependencyInjection;
using OLMVY.App.ViewModels;

namespace OLMVY.App.Views;

public partial class AudioPlayerView : Page
{
    private Slider? _timelineSlider;
    private bool _dragCompletedSubscribed;

    public AudioPlayerView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object? sender, RoutedEventArgs e)
    {
        // TimelineSlider is defined by x:Name in the XAML, so it is available
        // as a generated field once the page is loaded.
        _timelineSlider = FindName("TimelineSlider") as Slider;
        if (_timelineSlider != null && !_dragCompletedSubscribed)
        {
            _timelineSlider.DragCompleted += OnTimelineDragCompleted;
            _dragCompletedSubscribed = true;
        }
    }

    private void OnTimelineDragCompleted(object? sender, DragCompletedEventArgs e)
    {
        if (sender is Slider slider && DataContext is MainViewModel vm)
        {
            // Notify the audio engine to seek to the dragged position.
            var engine = App.Services?.GetService<OLMVY.Audio.AudioEngine>();
            engine?.Seek(slider.Value);
        }
    }
}

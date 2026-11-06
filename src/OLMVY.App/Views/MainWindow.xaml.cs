using Microsoft.Extensions.DependencyInjection;
using System.Windows;
using OLMVY.App.ViewModels;
using OLMVY.Core.Audio;

namespace OLMVY.App.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;

        // Wire audio engine state changes to the view model.
        var audio = App.Services?.GetService<OLMVY.Audio.AudioEngine>();
        if (audio != null)
        {
            audio.StateChanged += (s, state) => _viewModel.UpdatePlaybackState(state);
        }
    }
}

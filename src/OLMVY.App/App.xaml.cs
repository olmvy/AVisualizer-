using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace OLMVY.App;

public partial class App : Application
{
    internal static IServiceProvider? Services { get; private set; }

    public App()
    {
        DispatcherUnhandledException += (s, e) =>
        {
            System.Console.WriteLine($"Unhandled UI exception: {e.Exception}");
            e.Handled = true;
        };
    }

    internal static void SetServiceProvider(IServiceProvider services) => Services = services;
}

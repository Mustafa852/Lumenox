using ControlCenter.App.Services;
using ControlCenter.App.Views;
using ControlCenter.App.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ControlCenter.Core.Abstractions;
using ControlCenter.Infrastructure;
using System.Windows;
using Wpf.Ui.Appearance;
using Application = System.Windows.Application;

namespace ControlCenter.App;

public partial class App : Application
{
    private readonly IHost _host;
    private readonly bool _advancedSensorsRequested;

    public App()
    {
        InitializeComponent();
        _advancedSensorsRequested = Environment.GetCommandLineArgs().Any(argument =>
            string.Equals(argument, "--advanced-sensors", StringComparison.OrdinalIgnoreCase));

        _host = Host.CreateDefaultBuilder()
            .ConfigureServices((_, services) =>
            {
                services.AddSingleton<IHardwareMonitorService>(_ => new WindowsHardwareMonitorService(_advancedSensorsRequested));
                services.AddSingleton<IDisplayControlService, WindowsDisplayControlService>();
                services.AddSingleton<IWindowsTweakService, WindowsTweakService>();
                services.AddSingleton<ILocalizationService, LocalizationService>();
                services.AddSingleton<IAppearanceService, AppearanceService>();
                services.AddSingleton<IUserPreferencesService, UserPreferencesService>();
                services.AddSingleton<IUpdateService, GitHubReleaseUpdateService>();
                services.AddSingleton<MainWindow>();
                services.AddTransient<OverviewPage>();
                services.AddTransient<MonitorsPage>();
                services.AddTransient<HardwarePage>();
                services.AddTransient<CustomizationPage>();
                services.AddTransient<SettingsPage>();
            })
            .Build();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        await _host.StartAsync();
        _host.Services.GetRequiredService<IAppearanceService>().ApplySystemTheme();
        _host.Services.GetRequiredService<MainWindow>().Show();
        base.OnStartup(e);
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        await _host.StopAsync();
        _host.Dispose();
        base.OnExit(e);
    }
}

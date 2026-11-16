using ControlCenter.App.Services;
using ControlCenter.App.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using WpfButton = System.Windows.Controls.Button;

namespace ControlCenter.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly IServiceProvider _services;
    private readonly ILocalizationService _localization;
    private readonly IAppearanceService _appearance;
    private readonly IUpdateService _updateService;
    private Type _currentPageType = typeof(OverviewPage);
    private AvailableUpdate? _availableUpdate;
    private bool _isCheckingForUpdate;
    private string? _updateStatusKey;

    public MainWindow(
        IServiceProvider services,
        ILocalizationService localization,
        IAppearanceService appearance,
        IUpdateService updateService)
    {
        _services = services;
        _localization = localization;
        _appearance = appearance;
        _updateService = updateService;
        InitializeComponent();
        NavigateTo(typeof(OverviewPage));
        UpdateLocalizedText();
        Loaded += MainWindow_Loaded;
    }

    private void Navigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is WpfButton { Tag: Type pageType })
        {
            NavigateTo(pageType);
        }
    }

    private void NavigateTo(Type pageType)
    {
        PageHost.Content = _services.GetRequiredService(pageType);
        _currentPageType = pageType;
        PageTitleText.SetResourceReference(TextBlock.TextProperty, GetPageTitleKey(pageType));

        var selected = pageType switch
        {
            var type when type == typeof(OverviewPage) => OverviewNav,
            var type when type == typeof(MonitorsPage) => MonitorsNav,
            var type when type == typeof(HardwarePage) => HardwareNav,
            var type when type == typeof(CustomizationPage) => CustomizationNav,
            _ => SettingsNav
        };

        foreach (WpfButton button in new[] { OverviewNav, MonitorsNav, HardwareNav, CustomizationNav, SettingsNav })
        {
            button.Background = ReferenceEquals(button, selected)
                ? (System.Windows.Media.Brush)FindResource("App.AccentSoft")
                : System.Windows.Media.Brushes.Transparent;
            button.Foreground = (System.Windows.Media.Brush)FindResource(
                ReferenceEquals(button, selected) ? "App.Accent" : "App.SecondaryForeground");
        }
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        _localization.ToggleLanguage();
        UpdateLocalizedText();
    }

    private void Theme_Click(object sender, RoutedEventArgs e) => _appearance.ToggleTheme();

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e) => await CheckForUpdatesAsync();

    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (_availableUpdate is not null)
        {
            await DownloadAndInstallUpdateAsync(_availableUpdate);
            return;
        }

        await CheckForUpdatesAsync();
    }

    private async Task CheckForUpdatesAsync()
    {
        if (_isCheckingForUpdate)
        {
            return;
        }

        _isCheckingForUpdate = true;
        UpdateButton.IsEnabled = false;
        UpdateButton.ToolTip = null;
        UpdateButton.Content = FindResource("Update.Button.Checking");
        SetUpdateStatus("Update.Status.Checking");

        try
        {
            _availableUpdate = await _updateService.CheckForUpdateAsync();
            if (_availableUpdate is null)
            {
                UpdateButton.Content = FindResource("Update.Button.UpToDate");
                SetUpdateStatus("Update.Status.UpToDate");
                return;
            }

            var buttonFormat = (string)FindResource("Update.Button.Available");
            UpdateButton.Content = string.Format(buttonFormat, _availableUpdate.Tag);
            SetUpdateStatus("Update.Status.Available");
        }
        catch (InvalidOperationException exception)
        {
            _availableUpdate = null;
            UpdateButton.Content = FindResource("Update.Button.Check");
            SetUpdateStatus("Update.Status.NotPublished");
            UpdateButton.ToolTip = exception.Message;
        }
        catch (Exception exception) when (
            exception is HttpRequestException or
            TaskCanceledException or
            IOException or
            InvalidDataException or
            System.Text.Json.JsonException)
        {
            _availableUpdate = null;
            UpdateButton.Content = FindResource("Update.Button.Check");
            SetUpdateStatus("Update.Status.Error");
            UpdateButton.ToolTip = exception.Message;
        }
        finally
        {
            UpdateButton.IsEnabled = true;
            _isCheckingForUpdate = false;
        }
    }

    private async Task DownloadAndInstallUpdateAsync(AvailableUpdate update)
    {
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = FindResource("Update.Button.Downloading");
        SetUpdateStatus("Update.Status.Installing");

        try
        {
            var installerPath = await _updateService.DownloadAndVerifyInstallerAsync(update);
            var process = Process.Start(new ProcessStartInfo(installerPath) { UseShellExecute = true });
            if (process is null)
            {
                throw new InvalidOperationException("Windows did not start the downloaded installer.");
            }

            Application.Current.Shutdown();
        }
        catch (Exception exception) when (
            exception is HttpRequestException or
            TaskCanceledException or
            IOException or
            UnauthorizedAccessException or
            InvalidOperationException or
            InvalidDataException or
            System.ComponentModel.Win32Exception)
        {
            UpdateButton.IsEnabled = true;
            UpdateButton.Content = string.Format(
                (string)FindResource("Update.Button.Available"),
                update.Tag);
            SetUpdateStatus("Update.Status.InstallError");
            UpdateButton.ToolTip = exception.Message;
        }
    }

    private void UpdateLocalizedText()
    {
        LanguageButtonText.Text = _localization.CurrentLanguage == "tr" ? "EN" : "TR";
        PageTitleText.SetResourceReference(TextBlock.TextProperty, GetPageTitleKey(_currentPageType));
        FooterStatusText.SetResourceReference(TextBlock.TextProperty, "Shell.ReadOnlyStatus");

        if (_isCheckingForUpdate)
        {
            UpdateButton.Content = FindResource("Update.Button.Checking");
        }
        else if (_availableUpdate is not null)
        {
            UpdateButton.Content = string.Format(
                (string)FindResource("Update.Button.Available"),
                _availableUpdate.Version);
        }
        else if (_updateStatusKey == "Update.Status.UpToDate")
        {
            UpdateButton.Content = FindResource("Update.Button.UpToDate");
        }
        else
        {
            UpdateButton.Content = FindResource("Update.Button.Check");
        }

        if (_updateStatusKey is not null)
        {
            SetUpdateStatus(_updateStatusKey);
        }
    }

    private void SetUpdateStatus(string resourceKey)
    {
        _updateStatusKey = resourceKey;
        UpdateStatusText.SetResourceReference(TextBlock.TextProperty, resourceKey);
    }

    private static string GetPageTitleKey(Type pageType) => pageType switch
    {
        var type when type == typeof(OverviewPage) => "Page.Overview.Title",
        var type when type == typeof(MonitorsPage) => "Page.Monitors.Title",
        var type when type == typeof(HardwarePage) => "Page.Hardware.Title",
        var type when type == typeof(CustomizationPage) => "Page.Customization.Title",
        _ => "Page.Settings.Title"
    };
}

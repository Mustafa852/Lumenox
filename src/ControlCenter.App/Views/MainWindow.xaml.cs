using ControlCenter.App.Services;
using ControlCenter.App.Views.Pages;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Application = System.Windows.Application;
using FluentWindow = Wpf.Ui.Controls.FluentWindow;
using DrawingIcon = System.Drawing.Icon;
using WinFormsContextMenu = System.Windows.Forms.ContextMenuStrip;
using WinFormsMouseButtons = System.Windows.Forms.MouseButtons;
using WinFormsNotifyIcon = System.Windows.Forms.NotifyIcon;
using WinFormsToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;
using WpfButton = System.Windows.Controls.Button;

namespace ControlCenter.App.Views;

public partial class MainWindow : FluentWindow
{
    private readonly IServiceProvider _services;
    private readonly ILocalizationService _localization;
    private readonly IAppearanceService _appearance;
    private readonly IUpdateService _updateService;
    private readonly IUserPreferencesService _preferences;
    private Type _currentPageType = typeof(OverviewPage);
    private AvailableUpdate? _availableUpdate;
    private bool _isCheckingForUpdate;
    private string? _updateStatusKey;
    private WinFormsNotifyIcon? _trayIcon;
    private WinFormsContextMenu? _trayMenu;
    private WinFormsToolStripMenuItem? _trayOpenItem;
    private WinFormsToolStripMenuItem? _trayExitItem;
    private DrawingIcon? _trayDrawingIcon;

    public MainWindow(
        IServiceProvider services,
        ILocalizationService localization,
        IAppearanceService appearance,
        IUpdateService updateService,
        IUserPreferencesService preferences)
    {
        _services = services;
        _localization = localization;
        _appearance = appearance;
        _updateService = updateService;
        _preferences = preferences;
        InitializeComponent();
        Icon = (ImageSource)FindResource("LumenoxAppIcon");
        NavigateTo(typeof(OverviewPage));
        UpdateLocalizedText();
        Loaded += MainWindow_Loaded;
        StateChanged += MainWindow_StateChanged;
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
            var isSelected = ReferenceEquals(button, selected);
            button.Background = isSelected
                ? (System.Windows.Media.Brush)FindResource("App.AccentSoft")
                : System.Windows.Media.Brushes.Transparent;
            button.Foreground = (System.Windows.Media.Brush)FindResource(
                isSelected ? "App.Accent" : "App.SecondaryForeground");
            button.ApplyTemplate();
            if (button.Template.FindName("Indicator", button) is Border indicator)
            {
                indicator.Visibility = isSelected ? Visibility.Visible : Visibility.Collapsed;
            }
        }
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        _localization.ToggleLanguage();
        UpdateLocalizedText();
        UpdateTrayMenuText();
    }

    private void Theme_Click(object sender, RoutedEventArgs e) => _appearance.ToggleTheme();

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _preferences.Current.MinimizeToTray)
        {
            MinimizeToTray();
        }
    }

    private void MinimizeToTray()
    {
        EnsureTrayIcon();
        ShowInTaskbar = false;
        Hide();
    }

    private void EnsureTrayIcon()
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = true;
            return;
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Lumenox.ico");
        DrawingIcon trayIcon;
        if (File.Exists(iconPath))
        {
            trayIcon = new DrawingIcon(iconPath);
        }
        else if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            trayIcon = DrawingIcon.ExtractAssociatedIcon(Environment.ProcessPath)
                ?? new DrawingIcon(System.Drawing.SystemIcons.Application, new System.Drawing.Size(32, 32));
        }
        else
        {
            trayIcon = new DrawingIcon(System.Drawing.SystemIcons.Application, new System.Drawing.Size(32, 32));
        }

        _trayDrawingIcon = trayIcon;
        _trayIcon = new WinFormsNotifyIcon
        {
            Icon = trayIcon,
            Text = "Lumenox",
            Visible = true
        };
        _trayIcon.MouseClick += TrayIcon_MouseClick;
        _trayMenu = new WinFormsContextMenu();
        _trayOpenItem = new WinFormsToolStripMenuItem();
        _trayExitItem = new WinFormsToolStripMenuItem();
        _trayOpenItem.Click += (_, _) => RestoreFromTray();
        _trayExitItem.Click += (_, _) => Close();
        _trayMenu.Items.Add(_trayOpenItem);
        _trayMenu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        _trayMenu.Items.Add(_trayExitItem);
        _trayIcon.ContextMenuStrip = _trayMenu;
        UpdateTrayMenuText();
    }

    private void TrayIcon_MouseClick(object? sender, System.Windows.Forms.MouseEventArgs e)
    {
        if (e.Button == WinFormsMouseButtons.Left)
        {
            RestoreFromTray();
        }
    }

    private void RestoreFromTray()
    {
        ShowInTaskbar = true;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void UpdateTrayMenuText()
    {
        if (_trayOpenItem is null || _trayExitItem is null)
        {
            return;
        }

        _trayOpenItem.Text = _localization.CurrentLanguage == "tr" ? "Lumenox'u aç" : "Open Lumenox";
        _trayExitItem.Text = _localization.CurrentLanguage == "tr" ? "Çıkış" : "Exit";
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }

        _trayDrawingIcon?.Dispose();
        _trayDrawingIcon = null;

        _trayMenu?.Dispose();
        _trayMenu = null;
        base.OnClosed(e);
    }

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

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ControlCenter.App.Services;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using Button = System.Windows.Controls.Button;
using ProgressBar = System.Windows.Controls.ProgressBar;
using TextBlock = System.Windows.Controls.TextBlock;
using Brush = System.Windows.Media.Brush;

namespace ControlCenter.App.Views.Pages;

public partial class OverviewPage : UserControl
{
    private readonly IHardwareMonitorService _hardwareMonitor;
    private readonly IDisplayControlService _displayService;
    private readonly IWindowsTweakService _tweakService;
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<DisplayDescriptor> _displays = Array.Empty<DisplayDescriptor>();
    private bool _refreshing;

    public OverviewPage(
        IHardwareMonitorService hardwareMonitor,
        IDisplayControlService displayService,
        IWindowsTweakService tweakService)
    {
        _hardwareMonitor = hardwareMonitor;
        _displayService = displayService;
        _tweakService = tweakService;
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += Timer_Tick;
        Loaded += OverviewPage_Loaded;
        Unloaded += (_, _) => _timer.Stop();
    }

    private async void OverviewPage_Loaded(object sender, RoutedEventArgs e)
    {
        _timer.Start();
        await RefreshAsync();
    }

    private async void Timer_Tick(object? sender, EventArgs e) => await RefreshAsync();

    private async void Rescan_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        RescanButton.IsEnabled = false;
        SystemHealthText.Text = GetText("Overview.Status.Scanning");
        try
        {
            var snapshotTask = _hardwareMonitor.CaptureAsync();
            var displayTask = _displayService.DiscoverAsync();
            var optimizationTask = _tweakService.GetOptimizationStatusAsync();
            await Task.WhenAll(snapshotTask, displayTask, optimizationTask);
            _displays = displayTask.Result;
            RenderHardware(snapshotTask.Result);
            RenderDisplays(_displays);
            RenderRecommendations(_displays, optimizationTask.Result);
            SystemHealthText.Text = GetText("Overview.Status.Ready");
            SystemSummaryText.Text = GetText("Overview.Status.ReadySummary");
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or DllNotFoundException or TimeoutException)
        {
            AdvisorStatusText.Text = string.Format(GetText("Overview.Status.Error"), exception.Message);
            SystemHealthText.Text = GetText("Overview.Status.ErrorTitle");
            SystemSummaryText.Text = GetText("Overview.Status.ErrorSummary");
        }
        finally
        {
            _refreshing = false;
            RescanButton.IsEnabled = true;
        }
    }

    private void RenderHardware(HardwareSnapshot snapshot)
    {
        CpuNameText.Text = snapshot.ProcessorName ?? GetText("Overview.ValueUnavailable");
        CpuUsageText.Text = snapshot.CpuUsagePercent is { } cpu
            ? string.Format(GetText("Overview.CpuUsage"), cpu.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Overview.ValueUnavailable");
        CpuBadgeText.Text = snapshot.CpuUsagePercent is { } cpuBadge ? $"{cpuBadge:0}%" : "—";
        SetProgress(CpuUsageBar, snapshot.CpuUsagePercent);

        if (snapshot.MemoryUsedBytes is { } used && snapshot.MemoryTotalBytes is { } total)
        {
            var percent = total == 0 ? 0 : used * 100d / total;
            MemoryValueText.Text = $"{FormatBytes(used)} / {FormatBytes(total)}";
            MemoryStatusText.Text = string.Format(GetText("Overview.MemoryUsage"), percent.ToString("0", System.Globalization.CultureInfo.CurrentCulture));
            MemoryBadgeText.Text = $"{percent:0}%";
            SetProgress(MemoryUsageBar, percent);
        }
        else
        {
            MemoryValueText.Text = GetText("Overview.ValueUnavailable");
            MemoryStatusText.Text = string.Empty;
            MemoryBadgeText.Text = "—";
            SetProgress(MemoryUsageBar, null);
        }

        GpuNameText.Text = snapshot.GpuName ?? GetText("Overview.ValueUnavailable");
        var gpuLoad = snapshot.Readings.FirstOrDefault(reading =>
            reading.SensorType == "Load" && reading.Value is not null && reading.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase));
        GpuStatusText.Text = gpuLoad?.Value is { } load
            ? string.Format(GetText("Overview.GpuUsage"), load.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Overview.GpuUsageUnavailable");
        GpuBadgeText.Text = gpuLoad?.Value is { } gpuBadge ? $"{gpuBadge:0}%" : "—";
        SetProgress(GpuUsageBar, gpuLoad?.Value);
    }

    private void RenderDisplays(IReadOnlyList<DisplayDescriptor> displays)
    {
        if (displays.Count == 0)
        {
            DisplayValueText.Text = GetText("Overview.NoDisplays");
            DisplayStatusText.Text = GetText("Overview.DisplayStatusUnavailable");
            DisplayBadgeText.Text = "0";
            DisplayStatusBar.Value = 0;
            return;
        }

        DisplayValueText.Text = string.Format(GetText("Overview.DisplayCount"), displays.Count);
        DisplayBadgeText.Text = displays.Count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        DisplayStatusBar.Value = Math.Min(displays.Count, DisplayStatusBar.Maximum);
        var first = displays[0];
        var resolution = first.Width is { } width && first.Height is { } height ? $"{width} × {height}" : GetText("Overview.ValueUnavailable");
        var rate = first.RefreshRateHz is { } refresh ? $" · {refresh:0.##} Hz" : string.Empty;
        DisplayStatusText.Text = $"{first.FriendlyName} · {resolution}{rate}";
    }

    private void RenderRecommendations(IReadOnlyList<DisplayDescriptor> displays, WindowsOptimizationStatus status)
    {
        AdvisorItems.Children.Clear();
        var recommendations = new List<AdvisorAction>();

        foreach (var display in displays)
        {
            if (display.RefreshRateHz is { } current && display.MaximumRefreshRateHz is { } maximum && maximum > current + 1)
            {
                recommendations.Add(new AdvisorAction(AdvisorActionKind.RefreshRate, display, (int)Math.Round(maximum)));
            }

            if (display.SupportsHdr == true && display.HdrEnabled == false)
            {
                recommendations.Add(new AdvisorAction(AdvisorActionKind.EnableHdr, display));
            }
        }

        if (!status.GameModeEnabled)
        {
            recommendations.Add(new AdvisorAction(AdvisorActionKind.GameMode));
        }

        if (!status.PerformancePlanActive)
        {
            recommendations.Add(new AdvisorAction(AdvisorActionKind.PowerPlan));
        }

        if (recommendations.Count == 0)
        {
            AdvisorStatusText.Text = GetText("Overview.Advisor.None");
            AdvisorItems.Children.Add(CreateRecommendation(GetText("Overview.Advisor.None"), null));
            return;
        }

        AdvisorStatusText.Text = string.Format(GetText("Overview.Advisor.Count"), recommendations.Count);
        foreach (var recommendation in recommendations.Take(8))
        {
            var description = recommendation.Kind switch
            {
                AdvisorActionKind.RefreshRate => string.Format(GetText("Overview.Advisor.Refresh"), recommendation.Display!.FriendlyName, recommendation.Value),
                AdvisorActionKind.EnableHdr => string.Format(GetText("Overview.Advisor.Hdr"), recommendation.Display!.FriendlyName),
                AdvisorActionKind.GameMode => GetText("Overview.Advisor.GameMode"),
                _ => GetText("Overview.Advisor.PowerPlan")
            };
            AdvisorItems.Children.Add(CreateRecommendation(description, recommendation));
        }
    }

    private FrameworkElement CreateRecommendation(string description, AdvisorAction? action)
    {
        var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var symbolName = action?.Kind switch
        {
            AdvisorActionKind.RefreshRate => "ArrowCircleUp24",
            AdvisorActionKind.EnableHdr => "Desktop24",
            AdvisorActionKind.GameMode => "Games24",
            AdvisorActionKind.PowerPlan => "Flash24",
            _ => "CheckmarkCircle24"
        };
        row.Children.Add(new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(10),
            Background = (Brush)FindResource("App.AccentGlow"),
            Margin = new Thickness(0, 0, 10, 0),
            Child = new SymbolIcon
            {
                Symbol = Enum.Parse<SymbolRegular>(symbolName),
                Width = 18,
                Height = 18,
                Foreground = (Brush)FindResource(action is null ? "App.Success" : "App.AccentSecondary"),
                VerticalAlignment = VerticalAlignment.Center
            }
        });
        var text = new TextBlock
        {
            Text = description,
            Foreground = (Brush)FindResource("App.Foreground"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        };
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        if (action is not null)
        {
            var buttonText = action.Kind switch
            {
                AdvisorActionKind.RefreshRate => GetText("Overview.Advisor.ApplyRefresh"),
                AdvisorActionKind.EnableHdr => GetText("Overview.Advisor.ApplyHdr"),
                AdvisorActionKind.GameMode => GetText("Overview.Advisor.ApplyGameMode"),
                _ => GetText("Overview.Advisor.ApplyPowerPlan")
            };
            var button = new Button
            {
                Content = buttonText,
                Tag = action,
                Style = (Style)FindResource("AccentButton"),
                Padding = new Thickness(12, 4, 12, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Click += Recommendation_Click;
            Grid.SetColumn(button, 2);
            row.Children.Add(button);
        }

        return row;
    }

    private async void Recommendation_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: AdvisorAction action })
        {
            return;
        }

        var (confirmation, title) = action.Kind switch
        {
            AdvisorActionKind.RefreshRate => (string.Format(GetText("Monitors.ConfirmRefresh"), action.Display!.FriendlyName, action.Value), GetText("Monitors.ConfirmTitle")),
            AdvisorActionKind.EnableHdr => (string.Format(GetText("Monitors.ConfirmHdr"), GetText("Monitors.Hdr.Enable"), action.Display!.FriendlyName), GetText("Monitors.ConfirmTitle")),
            AdvisorActionKind.GameMode => (GetText("Customization.GameMode.Confirm"), GetText("Customization.Confirm.Title")),
            _ => (GetText("Customization.Power.High.Confirm"), GetText("Customization.Confirm.Title"))
        };

        if (!FluentDialog.Confirm(Window.GetWindow(this), title, confirmation))
        {
            return;
        }

        AdvisorStatusText.Text = GetText("Overview.Advisor.Applying");
        try
        {
            switch (action.Kind)
            {
                case AdvisorActionKind.RefreshRate:
                    await _displayService.SetRefreshRateAsync(action.Display!.DeviceId, action.Value);
                    break;
                case AdvisorActionKind.EnableHdr:
                    await _displayService.SetHdrEnabledAsync(action.Display!.DeviceId, true);
                    break;
                case AdvisorActionKind.GameMode:
                    await _tweakService.EnableGameModeAsync();
                    break;
                case AdvisorActionKind.PowerPlan:
                    await _tweakService.ActivatePowerPlanAsync(PowerPlanChoice.HighPerformance);
                    break;
            }

            await RefreshAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentOutOfRangeException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            AdvisorStatusText.Text = string.Format(GetText("Overview.Status.Error"), exception.Message);
        }
    }

    private string GetText(string key) => Application.Current.TryFindResource(key) as string ?? key;

    private static void SetProgress(ProgressBar progressBar, double? value)
    {
        progressBar.Value = value is { } actual ? Math.Clamp(actual, 0d, 100d) : 0d;
        progressBar.Opacity = value is null ? 0.35 : 1d;
    }

    private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024
        ? $"{value / (1024d * 1024 * 1024):0.0} GB"
        : $"{value / (1024d * 1024):0} MB";

    private enum AdvisorActionKind { RefreshRate, EnableHdr, GameMode, PowerPlan }
    private sealed record AdvisorAction(AdvisorActionKind Kind, DisplayDescriptor? Display = null, int Value = 0);
}

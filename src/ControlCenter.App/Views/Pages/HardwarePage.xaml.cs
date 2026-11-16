using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ControlCenter.App.Services;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using Brush = System.Windows.Media.Brush;
using ProgressBar = System.Windows.Controls.ProgressBar;

namespace ControlCenter.App.Views.Pages;

public partial class HardwarePage : UserControl
{
    private static readonly string[] CategoryOrder = ["Cpu", "Gpu", "Memory", "Drives", "Fans", "Other"];
    private readonly IHardwareMonitorService _hardwareMonitor;
    private readonly SystemMaintenanceService _maintenance = new();
    private readonly bool _advancedMode;
    private readonly DispatcherTimer _timer;
    private bool _refreshing;
    private bool _memoryOperation;
    private bool _diskOperation;

    public HardwarePage(IHardwareMonitorService hardwareMonitor)
    {
        _hardwareMonitor = hardwareMonitor;
        _advancedMode = Environment.GetCommandLineArgs().Any(argument =>
            string.Equals(argument, "--advanced-sensors", StringComparison.OrdinalIgnoreCase)) && IsAdministrator();
        InitializeComponent();
        AdvancedSensorsButton.Visibility = _advancedMode ? Visibility.Collapsed : Visibility.Visible;
        AdvancedModeText.Visibility = _advancedMode ? Visibility.Visible : Visibility.Collapsed;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _timer.Tick += Timer_Tick;
        Loaded += HardwarePage_Loaded;
        Unloaded += HardwarePage_Unloaded;
    }

    private async void HardwarePage_Loaded(object sender, RoutedEventArgs e)
    {
        _timer.Start();
        await RefreshSnapshotAsync();
    }

    private void HardwarePage_Unloaded(object sender, RoutedEventArgs e) => _timer.Stop();

    private async void Timer_Tick(object? sender, EventArgs e) => await RefreshSnapshotAsync();

    private async void RelieveMemoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_memoryOperation)
        {
            return;
        }

        if (!FluentDialog.Confirm(Window.GetWindow(this), GetText("Hardware.Memory.ConfirmTitle"), GetText("Hardware.Memory.Confirm")))
        {
            return;
        }

        _memoryOperation = true;
        RelieveMemoryButton.IsEnabled = false;
        MemoryActionStatusText.Visibility = Visibility.Visible;
        MemoryActionStatusText.Text = GetText("Hardware.Memory.Working");
        try
        {
            var administrator = IsAdministrator();
            var result = await _maintenance.RelieveMemoryAsync(administrator);
            var standbyStatus = result.StandbyListPurged
                ? GetText("Hardware.Memory.StandbyPurged")
                : administrator
                    ? GetText("Hardware.Memory.StandbyFailed")
                    : GetText("Hardware.Memory.StandbyAdmin");
            MemoryActionStatusText.Text = string.Format(
                GetText("Hardware.Memory.Result"),
                FormatBytes(result.AvailableMemoryIncrease),
                result.TrimmedProcesses,
                standbyStatus);
            await RefreshSnapshotAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or OperationCanceledException)
        {
            MemoryActionStatusText.Text = string.Format(GetText("Hardware.Memory.Error"), exception.Message);
        }
        finally
        {
            _memoryOperation = false;
            RelieveMemoryButton.IsEnabled = true;
        }
    }

    private async void DiskCleanupButton_Click(object sender, RoutedEventArgs e)
    {
        if (_diskOperation)
        {
            return;
        }

        _diskOperation = true;
        DiskCleanupButton.IsEnabled = false;
        DiskCleanupStatusText.Visibility = Visibility.Visible;
        DiskCleanupStatusText.Text = GetText("Hardware.Disk.Scanning");
        try
        {
            var scan = await _maintenance.ScanDiskCleanupAsync();
            DiskCleanupStatusText.Text = GetText("Hardware.Disk.Review");
            var selected = DiskCleanupDialog.Show(Window.GetWindow(this), scan, GetText);
            if (selected is null)
            {
                DiskCleanupStatusText.Text = GetText("Hardware.Disk.Cancelled");
                return;
            }

            if (selected.Count == 0)
            {
                DiskCleanupStatusText.Text = GetText("Hardware.Disk.NoneSelected");
                return;
            }

            DiskCleanupStatusText.Text = GetText("Hardware.Disk.Cleaning");
            var result = await _maintenance.CleanSelectedAsync(scan, selected);
            DiskCleanupStatusText.Text = string.Format(
                GetText("Hardware.Disk.Result"),
                FormatBytes(result.ReclaimedBytes),
                result.DeletedFiles,
                result.SkippedFiles);
            await RefreshSnapshotAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or IOException or System.ComponentModel.Win32Exception or OperationCanceledException or System.Security.SecurityException)
        {
            DiskCleanupStatusText.Text = string.Format(GetText("Hardware.Disk.Error"), exception.Message);
        }
        finally
        {
            _diskOperation = false;
            DiskCleanupButton.IsEnabled = true;
        }
    }

    private async Task RefreshSnapshotAsync()
    {
        if (_refreshing)
        {
            return;
        }

        _refreshing = true;
        try
        {
            var snapshot = await _hardwareMonitor.CaptureAsync();
            RenderSnapshot(snapshot);
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            SensorStatusText.Text = GetText("Hardware.Status.Error");
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RenderSnapshot(HardwareSnapshot snapshot)
    {
        ProcessorNameText.Text = snapshot.ProcessorName ?? GetText("Hardware.ValueUnavailable");
        var cpuUsage = snapshot.CpuUsagePercent;
        CpuUsageText.Text = cpuUsage is { } cpu
            ? string.Format(GetText("Hardware.CpuUsage"), cpu.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Hardware.ValueUnavailable");
        SetProgress(CpuUsageBar, cpuUsage);

        GpuNameText.Text = snapshot.GpuName ?? GetText("Hardware.NotDetected");
        MemoryValueText.Text = snapshot.MemoryUsedBytes is { } used && snapshot.MemoryTotalBytes is { } total
            ? $"{FormatBytes(used)} / {FormatBytes(total)}"
            : GetText("Hardware.ValueUnavailable");
        var memoryPercent = snapshot.MemoryUsedBytes is { } memoryUsed && snapshot.MemoryTotalBytes is > 0 and { } memoryTotal
            ? memoryUsed * 100d / memoryTotal
            : (double?)null;
        MemoryPercentText.Text = memoryPercent is { } memoryUsage
            ? string.Format(GetText("Hardware.MemoryUsage"), memoryUsage.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : string.Empty;
        SetProgress(MemoryUsageBar, memoryPercent);

        var cpuTemperature = FindTemperature(snapshot.Readings, "Cpu");
        CpuTemperatureText.Text = cpuTemperature?.Value is { } cpuTemp
            ? $"{GetText("Hardware.Temperature")}: {cpuTemp:0.#} °C"
            : GetText(_advancedMode ? "Hardware.CpuTemperatureUnsupported" : "Hardware.Cpu.AdminRequired");
        AdvancedSensorsButton.Visibility = _advancedMode ? Visibility.Collapsed : Visibility.Visible;
        AdvancedModeText.Visibility = _advancedMode ? Visibility.Visible : Visibility.Collapsed;

        var gpuTemperature = FindTemperature(snapshot.Readings, "Gpu");
        GpuTemperatureText.Text = gpuTemperature?.Value is { } gpuTemp
            ? $"{GetText("Hardware.Temperature")}: {gpuTemp:0.#} °C"
            : GetText("Hardware.GpuTemperatureUnsupported");
        var gpuLoad = snapshot.Readings.FirstOrDefault(reading =>
            reading.Value is not null && reading.SensorType == "Load" && reading.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase));
        GpuLoadText.Text = gpuLoad?.Value is { } load
            ? string.Format(GetText("Hardware.GpuUsage"), load.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Hardware.GpuUsageUnsupported");
        SetProgress(GpuLoadBar, gpuLoad?.Value);

        RenderDrives(snapshot.Drives);
        RenderSensorCards(snapshot.Readings);
        SensorStatusText.Text = snapshot.SensorStatus switch
        {
            "standard" => GetText("Hardware.Status.Standard"),
            "advanced" => GetText("Hardware.Status.Advanced"),
            "error" => GetText("Hardware.Status.Error"),
            _ => GetText("Hardware.StatusUnavailable")
        };
    }

    private void RenderDrives(IReadOnlyList<DriveUsage> drives)
    {
        DriveItems.Children.Clear();
        if (drives.Count == 0)
        {
            DriveItems.Children.Add(CreateValueText(GetText("Hardware.DiskUnavailable")));
            return;
        }

        foreach (var drive in drives)
        {
            var percent = drive.TotalBytes == 0 ? 0 : Math.Clamp(drive.UsedBytes * 100d / drive.TotalBytes, 0d, 100d);
            var item = new StackPanel { Margin = new Thickness(0, 2, 0, 9) };
            item.Children.Add(new DockPanel
            {
                LastChildFill = true,
                Children =
                {
                    new TextBlock
                    {
                        Text = drive.Name.TrimEnd('\\'),
                        FontWeight = FontWeights.SemiBold,
                        Foreground = GetBrush("App.Foreground"),
                        Margin = new Thickness(0, 0, 8, 0)
                    },
                    new TextBlock
                    {
                        Text = $"{FormatBytes(drive.UsedBytes)} / {FormatBytes(drive.TotalBytes)}  ·  {percent:0}%",
                        Foreground = GetBrush("App.SecondaryForeground"),
                        HorizontalAlignment = System.Windows.HorizontalAlignment.Right
                    }
                }
            });
            item.Children.Add(CreateProgressBar(percent));
            DriveItems.Children.Add(item);
        }
    }

    private void RenderSensorCards(IReadOnlyList<SensorReading> readings)
    {
        var supportedReadings = readings
            .Where(reading => reading.Value is not null
                && (reading.SensorType is "Temperature" or "Fan" or "Load" or "Clock" or "Power")
                && (reading.SensorType != "Temperature" || reading.Value > 0))
            .Take(48)
            .ToArray();
        SensorCategories.Children.Clear();
        NoSensorsText.Visibility = supportedReadings.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (supportedReadings.Length == 0)
        {
            return;
        }

        var groups = supportedReadings.GroupBy(GetCategoryKey).ToDictionary(group => group.Key, group => group.ToArray());
        foreach (var category in CategoryOrder)
        {
            if (!groups.TryGetValue(category, out var sensors))
            {
                continue;
            }

            SensorCategories.Children.Add(new TextBlock
            {
                Text = GetText($"Hardware.Category.{category}"),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetBrush("App.Foreground"),
                Margin = new Thickness(1, 14, 0, 4)
            });
            var cards = new WrapPanel { Margin = new Thickness(-4, 0, -4, 0) };
            foreach (var sensor in sensors)
            {
                cards.Children.Add(CreateSensorCard(sensor));
            }

            SensorCategories.Children.Add(cards);
        }
    }

    private Border CreateSensorCard(SensorReading reading)
    {
        var value = reading.Value ?? 0;
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = reading.SensorName,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush("App.SecondaryForeground"),
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 38
        });
        panel.Children.Add(new TextBlock
        {
            Text = $"{value:0.#} {reading.Unit}".Trim(),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush("App.Foreground"),
            Margin = new Thickness(0, 8, 0, 2)
        });
        if (TryGetProgress(reading, out var progress))
        {
            panel.Children.Add(CreateProgressBar(progress));
        }

        return new Border
        {
            Style = (Style)FindResource("CardBorder"),
            Width = 218,
            MinHeight = 92,
            Margin = new Thickness(4, 4, 4, 4),
            Padding = new Thickness(12),
            Child = panel
        };
    }

    private static string GetCategoryKey(SensorReading reading)
    {
        if (reading.SensorType == "Fan")
        {
            return "Fans";
        }

        var type = reading.HardwareType;
        if (type.StartsWith("Cpu", StringComparison.OrdinalIgnoreCase)) return "Cpu";
        if (type.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase)) return "Gpu";
        if (type.Contains("Memory", StringComparison.OrdinalIgnoreCase)) return "Memory";
        if (type.Contains("Storage", StringComparison.OrdinalIgnoreCase) || type.Contains("Disk", StringComparison.OrdinalIgnoreCase)) return "Drives";
        return "Other";
    }

    private static SensorReading? FindTemperature(IReadOnlyList<SensorReading> readings, string hardwarePrefix)
    {
        var candidates = readings
            .Where(reading => reading.HardwareType.StartsWith(hardwarePrefix, StringComparison.OrdinalIgnoreCase)
                && reading.SensorType == "Temperature"
                && reading.Value is > 0 and <= 150)
            .ToArray();
        return candidates
            .OrderByDescending(reading => TemperaturePriority(reading.SensorName, hardwarePrefix))
            .FirstOrDefault();
    }

    private static int TemperaturePriority(string sensorName, string hardwarePrefix)
    {
        if (hardwarePrefix == "Cpu")
        {
            if (sensorName.Contains("Tctl/Tdie", StringComparison.OrdinalIgnoreCase)
                || sensorName.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                || sensorName.Contains("Tdie", StringComparison.OrdinalIgnoreCase)) return 100;
            if (sensorName.Contains("Package", StringComparison.OrdinalIgnoreCase)) return 80;
            if (sensorName.Contains("Die", StringComparison.OrdinalIgnoreCase)) return 70;
            if (sensorName.Contains("Core", StringComparison.OrdinalIgnoreCase)) return 50;
        }

        return 10;
    }

    private static bool TryGetProgress(SensorReading reading, out double progress)
    {
        progress = reading.SensorType switch
        {
            "Load" => reading.Value ?? 0,
            "Temperature" => (reading.Value ?? 0) * 100d / 110d,
            "Fan" => (reading.Value ?? 0) * 100d / 5000d,
            _ => double.NaN
        };
        if (!double.IsFinite(progress)) return false;
        progress = Math.Clamp(progress, 0d, 100d);
        return true;
    }

    private void AdvancedSensorsButton_Click(object sender, RoutedEventArgs e)
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            FluentDialog.ShowMessage(Window.GetWindow(this), GetText("Hardware.Advanced.Title"), GetText("Hardware.Advanced.LaunchError"));
            return;
        }

        try
        {
            var process = Process.Start(new ProcessStartInfo(executablePath)
            {
                Arguments = "--advanced-sensors",
                UseShellExecute = true,
                Verb = "runas"
            });
            if (process is not null)
            {
                Application.Current.Shutdown();
            }
            else
            {
                FluentDialog.ShowMessage(Window.GetWindow(this), GetText("Hardware.Advanced.Title"), GetText("Hardware.Advanced.LaunchError"));
            }
        }
        catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            SensorStatusText.Text = GetText("Hardware.Advanced.Cancelled");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            FluentDialog.ShowMessage(Window.GetWindow(this), GetText("Hardware.Advanced.Title"), GetText("Hardware.Advanced.LaunchError"));
        }
    }

    private ProgressBar CreateProgressBar(double value) => new()
    {
        Minimum = 0,
        Maximum = 100,
        Value = Math.Clamp(value, 0d, 100d),
        Height = 7,
        Background = GetBrush("App.Border"),
        Foreground = GetBrush("App.Accent"),
        BorderThickness = new Thickness(0),
        Margin = new Thickness(0, 6, 0, 0)
    };

    private static void SetProgress(ProgressBar progressBar, double? value)
    {
        progressBar.Value = value is { } actual ? Math.Clamp(actual, 0d, 100d) : 0d;
        progressBar.Opacity = value is null ? 0.35 : 1d;
    }

    private TextBlock CreateValueText(string text) => new()
    {
        Text = text,
        Foreground = GetBrush("App.SecondaryForeground"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 3)
    };

    private Brush GetBrush(string key) => (Brush)FindResource(key);

    private string GetText(string key) => Application.Current.TryFindResource(key) as string ?? key;

    private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024
        ? $"{value / (1024d * 1024 * 1024):0.0} GB"
        : $"{value / (1024d * 1024):0} MB";

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

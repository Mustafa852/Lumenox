using System.Diagnostics;
using System.Security.Principal;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;
using Microsoft.Win32;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using WpfMessageBox = System.Windows.MessageBox;

namespace ControlCenter.App.Views.Pages;

public partial class HardwarePage : UserControl
{
    private readonly IHardwareMonitorService _hardwareMonitor;
    private readonly bool _advancedMode;
    private readonly DispatcherTimer _timer;
    private bool _refreshing;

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
            SensorStatusText.Text = exception.Message;
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RenderSnapshot(HardwareSnapshot snapshot)
    {
        ProcessorNameText.Text = snapshot.ProcessorName ?? GetText("Hardware.ValueUnavailable");
        CpuUsageText.Text = snapshot.CpuUsagePercent is { } cpu
            ? string.Format(GetText("Hardware.CpuUsage"), cpu.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Hardware.ValueUnavailable");
        GpuNameText.Text = snapshot.GpuName ?? GetText("Hardware.NotDetected");
        MemoryValueText.Text = snapshot.MemoryUsedBytes is { } used && snapshot.MemoryTotalBytes is { } total
            ? $"{FormatBytes(used)} / {FormatBytes(total)}"
            : GetText("Hardware.ValueUnavailable");
        MemoryPercentText.Text = snapshot.MemoryUsedBytes is { } memoryUsed && snapshot.MemoryTotalBytes is > 0 and { } memoryTotal
            ? string.Format(GetText("Hardware.MemoryUsage"), (memoryUsed * 100d / memoryTotal).ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : string.Empty;

        var cpuTemperature = snapshot.Readings.FirstOrDefault(reading =>
            reading.Value is not null && reading.SensorType == "Temperature" && reading.HardwareType.StartsWith("Cpu", StringComparison.OrdinalIgnoreCase));
        var gpuTemperature = snapshot.Readings.FirstOrDefault(reading =>
            reading.Value is not null && reading.SensorType == "Temperature" && reading.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase));
        CpuTemperatureText.Text = cpuTemperature?.Value is { } cpuTemp
            ? $"{GetText("Hardware.Temperature")}: {cpuTemp:0.#} °C"
            : GetText("Hardware.CpuTemperatureUnsupported");
        GpuTemperatureText.Text = gpuTemperature?.Value is { } gpuTemp
            ? $"{GetText("Hardware.Temperature")}: {gpuTemp:0.#} °C"
            : GetText("Hardware.GpuTemperatureUnsupported");

        var gpuLoad = snapshot.Readings.FirstOrDefault(reading =>
            reading.Value is not null && reading.SensorType == "Load" && reading.HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase));
        GpuLoadText.Text = gpuLoad?.Value is { } load
            ? string.Format(GetText("Hardware.GpuUsage"), load.ToString("0", System.Globalization.CultureInfo.CurrentCulture))
            : GetText("Hardware.GpuUsageUnsupported");

        DriveItems.Children.Clear();
        if (snapshot.Drives.Count == 0)
        {
            DriveItems.Children.Add(CreateValueText(GetText("Hardware.DiskUnavailable")));
        }
        else
        {
            foreach (var drive in snapshot.Drives)
            {
                var percent = drive.TotalBytes == 0 ? 0 : drive.UsedBytes * 100d / drive.TotalBytes;
                DriveItems.Children.Add(CreateValueText($"{drive.Name}  ·  {FormatBytes(drive.UsedBytes)} / {FormatBytes(drive.TotalBytes)} ({percent:0}%)"));
            }
        }

        var valuedReadings = snapshot.Readings
            .Where(reading => reading.Value is not null && reading.SensorType is "Temperature" or "Fan" or "Load" or "Clock" or "Power")
            .Take(40)
            .ToArray();
        SensorItems.Children.Clear();
        if (valuedReadings.Length == 0)
        {
            SensorItems.Children.Add(CreateValueText(GetText("Hardware.SensorsUnsupported")));
        }
        else
        {
            foreach (var reading in valuedReadings)
            {
                SensorItems.Children.Add(CreateValueText($"{reading.HardwareName} · {reading.SensorName}: {reading.Value:0.#} {reading.Unit}"));
            }
        }

        SensorStatusText.Text = snapshot.SensorStatus ?? GetText("Hardware.StatusUnavailable");
    }

    private async void AdvancedSensorsButton_Click(object sender, RoutedEventArgs e)
    {
        var result = WpfMessageBox.Show(
            GetText("Hardware.Advanced.Confirm"),
            GetText("Hardware.Advanced.Title"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Information);
        if (result != MessageBoxResult.Yes)
        {
            return;
        }

        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            WpfMessageBox.Show(GetText("Hardware.Advanced.LaunchError"), GetText("Hardware.Advanced.Title"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(executablePath)
            {
                Arguments = "--advanced-sensors",
                UseShellExecute = true,
                Verb = "runas"
            });
            Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception exception) when (exception.NativeErrorCode == 1223)
        {
            SensorStatusText.Text = GetText("Hardware.Advanced.Cancelled");
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            SensorStatusText.Text = exception.Message;
        }

        await Task.CompletedTask;
    }

    private TextBlock CreateValueText(string text) => new()
    {
        Text = text,
        Foreground = (System.Windows.Media.Brush)FindResource("App.SecondaryForeground"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 3)
    };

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

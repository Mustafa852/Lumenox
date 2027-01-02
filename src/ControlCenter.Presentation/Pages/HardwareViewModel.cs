using System.Collections.ObjectModel;
using System.Text;
using ControlCenter.Core;
using ControlCenter.Core.Models;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed class SensorRow : ObservableObject
{
    private string _value = string.Empty;
    private string _range = string.Empty;

    public required string Key { get; init; }
    public required string Name { get; init; }

    public string Value
    {
        get => _value;
        set => Set(ref _value, value);
    }

    public string Range
    {
        get => _range;
        set => Set(ref _range, value);
    }
}

public sealed class SensorGroup
{
    public required string Name { get; init; }
    public ObservableCollection<SensorRow> Rows { get; } = new();
}

public sealed class FanItem : ObservableObject
{
    private readonly Action<FanItem, int> _apply;
    private double _percent;
    private bool _isManual;

    public FanItem(string id, string name, int minimum, int maximum, Action<FanItem, int> apply)
    {
        Id = id;
        Name = name;
        Minimum = minimum;
        Maximum = maximum;
        _apply = apply;
    }

    public string Id { get; }
    public string Name { get; }
    public int Minimum { get; }
    public int Maximum { get; }

    public bool IsManual
    {
        get => _isManual;
        set => Set(ref _isManual, value);
    }

    public double Percent
    {
        get => _percent;
        set
        {
            var rounded = Math.Round(value);
            // A slider may push back its own clamped position when the reported speed is below its
            // minimum. That is not a request to take over the fan.
            if (!IsManual && rounded == Math.Clamp(_percent, Minimum, Maximum))
            {
                return;
            }

            if (Set(ref _percent, rounded))
            {
                _apply(this, (int)_percent);
            }
        }
    }

    /// <summary>Shows the value the hardware reports without sending a command.</summary>
    public void Reflect(double percent) => Set(ref _percent, Math.Round(percent), nameof(Percent));
}

public sealed record DriveItem(string Name, string Usage, double Percent);

public sealed class HardwareViewModel : PageViewModel
{
    private static readonly string[] ShownSensorTypes = ["Temperature", "Load", "Fan", "Clock", "Power"];
    private bool _fansLoaded;

    public HardwareViewModel(Shell shell) : base(shell, "Hardware", "DataHistogram24")
    {
        ElevateCommand = Command(ElevateAsync);
        ExportCommand = Command(ExportAsync);
        ResetFansCommand = new RelayCommand(ResetFans);
        DriverCommand = new RelayCommand(() => Services.Shell.Open("https://pawnio.eu"));
    }

    public AsyncCommand ElevateCommand { get; }

    public AsyncCommand ExportCommand { get; }

    public RelayCommand ResetFansCommand { get; }

    public RelayCommand DriverCommand { get; }

    public ObservableCollection<SensorGroup> Groups { get; } = new();

    public ObservableCollection<FanItem> Fans { get; } = new();

    public ObservableCollection<DriveItem> Drives { get; } = new();

    public bool IsAdministrator => Services.Shell.IsAdministrator;

    public bool IsNotAdministrator => !IsAdministrator;

    public bool IsDriverMissing => IsAdministrator && !Services.Fans.IsSensorDriverInstalled;

    public bool HasFans => Fans.Count > 0;

    protected override int HiddenCount => 1;

    public bool HasNoSensors => Groups.Count == 0;

    public string ProcessorName { get; private set; } = "—";

    public string GraphicsName { get; private set; } = "—";

    public string CpuLoadText { get; private set; } = "—";

    public string GpuLoadText { get; private set; } = "—";

    public string CpuTemperatureText { get; private set; } = "—";

    public string GpuTemperatureText { get; private set; } = "—";

    public IReadOnlyList<double> CpuHistory => Shell.Telemetry.Cpu.Values;

    public IReadOnlyList<double> GpuHistory => Shell.Telemetry.Gpu.Values;

    public IReadOnlyList<double> CpuTemperatureHistory => Shell.Telemetry.CpuTemperature.Values;

    public IReadOnlyList<double> GpuTemperatureHistory => Shell.Telemetry.GpuTemperature.Values;

    public override Task ActivateAsync() => TickAsync();

    public override async Task TickAsync()
    {
        await Shell.Telemetry.PollAsync();
        if (Shell.Telemetry.Latest is { } snapshot)
        {
            Update(snapshot);
        }
    }

    public override void OnLanguageChanged()
    {
        Groups.Clear();
        _fansLoaded = false;
        Fans.Clear();
        if (Shell.Telemetry.Latest is { } snapshot)
        {
            Update(snapshot);
        }

        base.OnLanguageChanged();
    }

    /// <summary>Runs from the app's timer even while the page is hidden, so a manual fan speed is always watched.</summary>
    public void EnforceFanSafety()
    {
        if (!Fans.Any(fan => fan.IsManual) || Shell.Telemetry.Latest is not { } snapshot)
        {
            return;
        }

        if (FanSafety.MustReturnToAutomatic(snapshot.CpuTemperature, snapshot.HottestGpuTemperature))
        {
            ResetFans();
            Shell.Toasts.Error(T["Fans.Overheat"]);
        }
    }

    public bool HasManualFan => Fans.Any(fan => fan.IsManual);

    private void Update(HardwareSnapshot snapshot)
    {
        ProcessorName = snapshot.ProcessorName ?? "—";
        GraphicsName = snapshot.GpuName ?? T["Common.Unavailable"];
        CpuLoadText = snapshot.CpuUsagePercent is { } cpu ? $"{cpu:0}%" : "—";
        GpuLoadText = snapshot.GpuLoad is { } gpu ? $"{gpu:0}%" : "—";
        CpuTemperatureText = snapshot.CpuTemperature is { } cpuTemperature ? $"{cpuTemperature:0} °C" : "—";
        GpuTemperatureText = snapshot.GpuTemperature is { } gpuTemperature ? $"{gpuTemperature:0} °C" : "—";

        UpdateSensors(snapshot.Readings);
        UpdateDrives(snapshot.Drives);
        UpdateFans();
        RaiseAll();
    }

    private void UpdateDrives(IReadOnlyList<DriveUsage> drives)
    {
        var items = drives.Select(drive => new DriveItem(
            drive.Name.TrimEnd('\\'),
            $"{Formatting.Bytes(drive.UsedBytes)} / {Formatting.Bytes(drive.TotalBytes)}",
            drive.UsedPercent)).ToArray();
        if (!Drives.SequenceEqual(items))
        {
            Replace(Drives, items);
        }
    }

    private void UpdateSensors(IReadOnlyList<SensorReading> readings)
    {
        var shown = readings.Where(reading => reading.Value is not null
            && ShownSensorTypes.Contains(reading.SensorType)
            && (reading.SensorType != "Temperature" || reading.Value > 0)).ToArray();

        foreach (var hardware in shown.GroupBy(reading => reading.HardwareName))
        {
            var group = Groups.FirstOrDefault(item => item.Name == hardware.Key);
            if (group is null)
            {
                group = new SensorGroup { Name = hardware.Key };
                Groups.Add(group);
            }

            foreach (var reading in hardware)
            {
                var key = $"{reading.SensorType}|{reading.SensorName}";
                var row = group.Rows.FirstOrDefault(item => item.Key == key);
                if (row is null)
                {
                    row = new SensorRow { Key = key, Name = $"{reading.SensorName} · {T["Sensor." + reading.SensorType]}" };
                    group.Rows.Add(row);
                }

                row.Value = $"{reading.Value:0.#} {reading.Unit}";
                row.Range = reading.Minimum is { } minimum && reading.Maximum is { } maximum
                    ? $"{minimum:0.#} – {maximum:0.#}"
                    : string.Empty;
            }
        }
    }

    private void UpdateFans()
    {
        if (!IsAdministrator)
        {
            return;
        }

        var channels = Services.Fans.GetFanChannels();
        if (!_fansLoaded && channels.Count > 0)
        {
            _fansLoaded = true;
            Replace(Fans, channels.Select(channel =>
            {
                var item = new FanItem(channel.Id, $"{channel.HardwareName} · {channel.Name}",
                    Math.Max(FanSafety.MinimumPercent, channel.MinimumPercent), channel.MaximumPercent, ApplyFan);
                item.Reflect(channel.CurrentPercent ?? 0);
                item.IsManual = channel.IsManual;
                return item;
            }));
            return;
        }

        foreach (var channel in channels)
        {
            var item = Fans.FirstOrDefault(fan => fan.Id == channel.Id);
            if (item is { IsManual: false } && channel.CurrentPercent is { } percent)
            {
                item.Reflect(percent);
            }
        }
    }

    private void ApplyFan(FanItem item, int percent)
    {
        try
        {
            Services.Fans.SetFanSpeed(item.Id, FanSafety.Clamp(percent, item.Minimum, item.Maximum));
            item.IsManual = true;
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or UnauthorizedAccessException or IOException)
        {
            Shell.Toasts.Error(exception);
        }
    }

    public void ResetFans()
    {
        Services.Fans.ResetAllFans();
        foreach (var fan in Fans)
        {
            fan.IsManual = false;
        }
    }

    private async Task ElevateAsync()
    {
        if (!await Shell.Dialog.ConfirmAsync(T["Hardware.ElevateTitle"], T["Hardware.ElevateMessage"]))
        {
            return;
        }

        if (!Services.Shell.RestartAsAdministrator())
        {
            Shell.Toasts.Info(T["Hardware.ElevateCancelled"]);
        }
    }

    private async Task ExportAsync()
    {
        await Shell.Telemetry.PollAsync();
        var snapshot = Shell.Telemetry.Latest;
        if (snapshot is null)
        {
            return;
        }

        var report = new StringBuilder();
        report.AppendLine($"Lumenox — {T["Hardware.Report"]}");
        report.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        report.AppendLine();
        report.AppendLine($"{T["System.Os"]}: {Services.System.OperatingSystem}");
        report.AppendLine($"{T["System.Device"]}: {Services.System.Device ?? "—"}");
        report.AppendLine($"{T["System.Motherboard"]}: {Services.System.Motherboard ?? "—"}");
        report.AppendLine($"{T["System.Bios"]}: {Services.System.Bios ?? "—"}");
        report.AppendLine($"{T["System.Processor"]}: {snapshot.ProcessorName ?? "—"}");
        report.AppendLine($"{T["System.Graphics"]}: {snapshot.GpuName ?? "—"}");
        report.AppendLine($"{T["System.Memory"]}: {(snapshot.MemoryTotalBytes is { } total ? Formatting.Bytes(total) : "—")}");
        report.AppendLine();
        foreach (var drive in snapshot.Drives)
        {
            report.AppendLine($"{drive.Name}  {Formatting.Bytes(drive.UsedBytes)} / {Formatting.Bytes(drive.TotalBytes)}");
        }

        foreach (var group in Groups)
        {
            report.AppendLine();
            report.AppendLine($"[{group.Name}]");
            foreach (var row in group.Rows)
            {
                report.AppendLine($"  {row.Name}: {row.Value}");
            }
        }

        if (Services.Shell.SaveTextFile($"lumenox-report-{DateTime.Now:yyyyMMdd-HHmm}.txt", report.ToString()))
        {
            Shell.Toasts.Success(T["Hardware.ReportSaved"]);
        }
    }
}

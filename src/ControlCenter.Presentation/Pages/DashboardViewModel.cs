using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Models;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

public sealed record FindingItem(string Message, string? ActionText, RelayCommand? Command)
{
    public bool HasAction => Command is not null;
}

public sealed record InfoLine(string Label, string Value);

public sealed class DashboardViewModel : PageViewModel
{
    private IReadOnlyList<DisplayDescriptor> _displays = Array.Empty<DisplayDescriptor>();
    private int _enabledStartupEntries;
    private bool _gameModeOff;
    private string _findingsKey = string.Empty;
    private string _ratingKey = string.Empty;
    private bool _checked;
    private bool _hasDrive;

    public DashboardViewModel(Shell shell) : base(shell, "Dashboard", "Home24")
    {
        RelieveMemoryCommand = Command(() => Shell.Cleaner.RelieveMemoryAsync());
        OpenCleanerCommand = Command(() => Shell.NavigateAsync(Shell.Cleaner));
        BoostCommand = Command(BoostAsync);
        FlushDnsCommand = Command(async () =>
        {
            await Services.Shell.FlushDnsAsync();
            Shell.Toasts.Success(T["Network.DnsFlushed"]);
        });
    }

    public AsyncCommand RelieveMemoryCommand { get; }

    public AsyncCommand OpenCleanerCommand { get; }

    public AsyncCommand BoostCommand { get; }

    public AsyncCommand FlushDnsCommand { get; }

    public ObservableCollection<FindingItem> Findings { get; } = new();

    public ObservableCollection<InfoLine> SystemLines { get; } = new();

    public int HealthScore { get; private set; } = 100;

    /// <summary>The score appears only once every check has run.</summary>
    public string HealthText => IsScored ? HealthScore.ToString() : "—";

    public int HealthRing => IsScored ? HealthScore : 0;

    public string HealthRating => T[IsScored ? _ratingKey : "Dashboard.Checking"];

    private bool IsScored => _ratingKey.Length > 0;

    public bool HasFindings => Findings.Count > 0;

    public bool IsHealthy => IsScored && Findings.Count == 0;

    public double CpuPercent { get; private set; }

    public double MemoryPercent { get; private set; }

    public double GpuPercent { get; private set; }

    public string CpuText => Shell.Telemetry.Latest?.CpuUsagePercent is null ? "—" : $"{CpuPercent:0}%";

    public string MemoryText => Shell.Telemetry.Latest?.MemoryPercent is null ? "—" : $"{MemoryPercent:0}%";

    public string DiskText => _hasDrive ? $"{DiskPercent:0}%" : "—";

    public string GpuText => HasGpuLoad ? $"{GpuPercent:0}%" : "—";

    public double DiskPercent { get; private set; }

    public string CpuDetail { get; private set; } = "—";

    public string MemoryDetail { get; private set; } = "—";

    public string GpuDetail { get; private set; } = "—";

    public string DiskDetail { get; private set; } = "—";

    public bool HasGpuLoad { get; private set; }

    public IReadOnlyList<double> CpuHistory => Shell.Telemetry.Cpu.Values;

    public IReadOnlyList<double> MemoryHistory => Shell.Telemetry.Memory.Values;

    public IReadOnlyList<double> GpuHistory => Shell.Telemetry.Gpu.Values;

    public override async Task ActivateAsync()
    {
        await Shell.Telemetry.PollAsync();
        Update();
        try
        {
            try
            {
                _displays = await Services.Displays.DiscoverAsync();
            }
            catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
            {
                _displays = Array.Empty<DisplayDescriptor>();
            }

            _enabledStartupEntries = await Task.Run(() => Services.Startup.List().Count(entry => entry.Enabled));
            var gameMode = TweakCatalog.All.First(tweak => tweak.Id == TweakCatalog.GameModeId);
            _gameModeOff = !Services.Tweaks.IsActive(gameMode);
        }
        finally
        {
            // A check that failed is reported by the page; the others still count.
            _checked = true;
            Update();
        }
    }

    public override async Task TickAsync()
    {
        await Shell.Telemetry.PollAsync();
        Update();
    }

    public override void OnLanguageChanged()
    {
        _findingsKey = string.Empty;
        Update();
    }

    private void Update()
    {
        var snapshot = Shell.Telemetry.Latest;
        if (snapshot is null)
        {
            RaiseAll();
            return;
        }

        CpuPercent = snapshot.CpuUsagePercent ?? 0;
        CpuDetail = snapshot.CpuTemperature is { } cpuTemperature
            ? $"{cpuTemperature:0} °C"
            : snapshot.ProcessorName ?? "—";

        MemoryPercent = snapshot.MemoryPercent ?? 0;
        MemoryDetail = snapshot.MemoryUsedBytes is { } used && snapshot.MemoryTotalBytes is { } total
            ? $"{Formatting.Bytes(used)} / {Formatting.Bytes(total)}"
            : "—";

        HasGpuLoad = snapshot.GpuLoad is not null;
        GpuPercent = snapshot.GpuLoad ?? 0;
        GpuDetail = snapshot.GpuTemperature is { } gpuTemperature
            ? $"{gpuTemperature:0} °C"
            : snapshot.GpuName ?? T["Common.Unavailable"];

        var systemDrive = SystemDrive(snapshot);
        _hasDrive = systemDrive is not null;
        DiskPercent = systemDrive?.UsedPercent ?? 0;
        DiskDetail = systemDrive is null
            ? "—"
            : T.Format("Dashboard.DiskFree", Formatting.Bytes(systemDrive.TotalBytes - systemDrive.UsedBytes));

        if (_checked)
        {
            UpdateHealth(snapshot, systemDrive);
        }

        UpdateSystemLines(snapshot);
        RaiseAll();
    }

    private static DriveUsage? SystemDrive(HardwareSnapshot snapshot)
    {
        var root = Path.GetPathRoot(Environment.SystemDirectory);
        return snapshot.Drives.FirstOrDefault(drive => string.Equals(drive.Name, root, StringComparison.OrdinalIgnoreCase))
            ?? snapshot.Drives.FirstOrDefault();
    }

    private void UpdateHealth(HardwareSnapshot snapshot, DriveUsage? systemDrive)
    {
        var report = HealthAnalyzer.Analyze(new HealthInput(
            snapshot.MemoryPercent,
            systemDrive is null ? null : 100 - systemDrive.UsedPercent,
            snapshot.CpuTemperature,
            snapshot.GpuTemperature,
            _displays.Count(display => display.RefreshRateHz is { } current &&
                display.MaximumRefreshRateHz is { } maximum && maximum > current + 1),
            _enabledStartupEntries,
            TimeSpan.FromMilliseconds(Environment.TickCount64),
            _gameModeOff));

        HealthScore = report.Score;
        _ratingKey = report.RatingKey;

        var messages = report.Findings.Select(finding => (finding, Message: T.Format(finding.MessageKey, finding.Arguments))).ToArray();
        var key = string.Join('|', messages.Select(item => item.Message));
        if (key == _findingsKey)
        {
            return;
        }

        _findingsKey = key;
        Replace(Findings, messages.Select(item => CreateFinding(item.Message, item.finding.Action)));
    }

    private FindingItem CreateFinding(string message, HealthAction action)
    {
        PageViewModel? page = action switch
        {
            HealthAction.OpenCleaner => Shell.Cleaner,
            HealthAction.OpenHardware => Shell.Hardware,
            HealthAction.OpenMonitors => Shell.Monitors,
            HealthAction.OpenStartup => Shell.Startup,
            HealthAction.OpenTweaks => Shell.Tweaks,
            _ => null
        };

        if (action == HealthAction.RelieveMemory)
        {
            return new FindingItem(message, T["Dashboard.FreeMemory"], new RelayCommand(() => RelieveMemoryCommand.Execute(null)));
        }

        return page is null
            ? new FindingItem(message, null, null)
            : new FindingItem(message, T["Common.Review"], new RelayCommand(() => _ = Shell.NavigateAsync(page)));
    }

    private void UpdateSystemLines(HardwareSnapshot snapshot)
    {
        var system = Services.System;
        var lines = new[]
        {
            new InfoLine(T["System.Os"], system.OperatingSystem),
            new InfoLine(T["System.Device"], system.Device ?? "—"),
            new InfoLine(T["System.Processor"], snapshot.ProcessorName ?? "—"),
            new InfoLine(T["System.Graphics"], snapshot.GpuName ?? "—"),
            new InfoLine(T["System.Memory"], snapshot.MemoryTotalBytes is { } total ? Formatting.Bytes(total) : "—"),
            new InfoLine(T["System.Motherboard"], system.Motherboard ?? "—"),
            new InfoLine(T["System.Bios"], system.Bios ?? "—"),
            new InfoLine(T["System.Uptime"], Formatting.Uptime(TimeSpan.FromMilliseconds(Environment.TickCount64),
                T["Time.DayShort"], T["Time.HourShort"], T["Time.MinuteShort"]))
        };

        if (SystemLines.Count != lines.Length)
        {
            Replace(SystemLines, lines);
            return;
        }

        for (var i = 0; i < lines.Length; i++)
        {
            if (SystemLines[i] != lines[i])
            {
                SystemLines[i] = lines[i];
            }
        }
    }

    private async Task BoostAsync()
    {
        if (!await ConfirmChangeAsync(T["Power.ConfirmHigh"]))
        {
            return;
        }

        Shell.History.Announce(T["Power.Activated"],
            await Services.Tweaks.ActivatePowerPlanAsync(Core.Abstractions.WellKnownPowerPlan.HighPerformance));
    }
}

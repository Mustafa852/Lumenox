using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Models;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <param name="Detail">Why it matters, in a few words.</param>
public sealed record FindingItem(string Message, string Detail, string? ActionText, RelayCommand? Command)
{
    public bool HasAction => Command is not null;
}

public enum FigureState
{
    Normal,
    Attention,
    Critical
}

/// <summary>One of the figures around the computer.</summary>
public sealed class HomeFigure(StagePart part, RelayCommand open) : ObservableObject
{
    public StagePart Part { get; } = part;

    public RelayCommand OpenCommand { get; } = open;

    public string Title { get; private set; } = string.Empty;

    public string Value { get; private set; } = "—";

    public string Detail { get; private set; } = "—";

    public FigureState State { get; private set; }

    public string Spoken => $"{Title} {Value}, {Detail}";

    /// <param name="percent">Null when it could not be measured.</param>
    /// <param name="attention">From here on it is worth a look; above <paramref name="critical"/> it needs one.</param>
    internal void Show(string title, double? percent, string detail, double attention = double.MaxValue, double critical = double.MaxValue)
    {
        var (value, state) = (percent is { } known ? $"{known:0}%" : "—",
            percent >= critical ? FigureState.Critical : percent >= attention ? FigureState.Attention : FigureState.Normal);
        if ((title, value, detail, state) != (Title, Value, Detail, State))
        {
            (Title, Value, Detail, State) = (title, value, detail, state);
            RaiseAll();
        }
    }
}

public sealed class DashboardViewModel : PageViewModel
{
    /// <summary>Less than this is not worth anybody's time.</summary>
    private const long WorthCleaning = 200L << 20;

    private IReadOnlyList<DisplayDescriptor> _displays = Array.Empty<DisplayDescriptor>();
    private int _enabledStartupEntries;
    private bool _gameModeOff;
    private string _findingsKey = string.Empty;
    private string _ratingKey = string.Empty;
    private bool _isCalm = true;
    private bool _checked;

    public DashboardViewModel(Shell shell) : base(shell, "Dashboard", "Home24")
    {
        PlayMotionCommand = new RelayCommand(() => ChooseMotion(AnimationModes.On));
        KeepStillCommand = new RelayCommand(() => ChooseMotion(AnimationModes.System));
        AllowStatisticsCommand = new RelayCommand(() => AnswerStatistics(true));
        RefuseStatisticsCommand = new RelayCommand(() => AnswerStatistics(false));
        ShowStatisticsCommand = Command(async () =>
        {
            StatisticsText = await Shell.Statistics.ReadAsync();
            Raise(nameof(StatisticsText));
        });
        HomeFigure Figure(StagePart part, Func<PageViewModel> page) => new(part, new RelayCommand(() => _ = Shell.NavigateAsync(page())));
        Figures =
        [
            _cpu = Figure(StagePart.Processor, () => Shell.Hardware),
            _memory = Figure(StagePart.Memory, () => Shell.Processes),
            _gpu = Figure(StagePart.Graphics, () => Shell.Hardware),
            _disk = Figure(StagePart.Disk, () => Shell.Cleaner)
        ];
    }

    private readonly HomeFigure _cpu;
    private readonly HomeFigure _memory;
    private readonly HomeFigure _gpu;
    private readonly HomeFigure _disk;

    public IReadOnlyList<HomeFigure> Figures { get; }

    public RelayCommand PlayMotionCommand { get; }

    public RelayCommand KeepStillCommand { get; }

    /// <summary>Asked once: Windows is set to stand still, and Lumenox follows unless told otherwise.</summary>
    public bool AsksForMotion => Services.Settings.Current is { Animations: AnimationModes.System, AnimationsAsked: false }
        && Services.Appearance.IsWindowsStill;

    public RelayCommand AllowStatisticsCommand { get; }

    public RelayCommand RefuseStatisticsCommand { get; }

    public AsyncCommand ShowStatisticsCommand { get; }

    /// <summary>Stays until it is answered; an unanswered question counts as a no. One question at a time.</summary>
    public bool AsksForStatistics => Shell.Statistics.Asks && !AsksForMotion;

    /// <summary>Word for word what a yes would send.</summary>
    public string StatisticsText { get; private set; } = string.Empty;

    public override StageScene Scene => StageScene.Home;

    public override string Heading => T[IsScored ? "Dashboard.Heading." + _ratingKey[(_ratingKey.LastIndexOf('.') + 1)..] : "Dashboard.Heading.Checking"];

    public override string Lead => !IsScored ? T["Dashboard.Checking"]
        : Findings.Count == 0 ? T["Dashboard.AllGoodBody"]
        : Findings.Count == 1 ? T[_isCalm ? "Dashboard.OneCalm" : "Dashboard.One"]
        : T.Format(_isCalm ? "Dashboard.SomeCalm" : "Dashboard.Some", Findings.Count);

    public ObservableCollection<FindingItem> Findings { get; } = new();

    public int HealthScore { get; private set; } = 100;

    /// <summary>The score appears only once every check has run.</summary>
    public string HealthText => IsScored ? HealthScore.ToString() : "—";

    private bool IsScored => _ratingKey.Length > 0;

    public bool IsHealthy => IsScored && Findings.Count == 0;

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

        // Only looks; it fills the drive of the drawing and says what could be cleaned.
        await Shell.Cleaner.ActivateAsync();
        Update();
    }

    private void ChooseMotion(string mode)
    {
        Shell.Settings.SetAnimations(mode);
        Raise(nameof(AsksForMotion));
        Raise(nameof(AsksForStatistics));
    }

    private void AnswerStatistics(bool allowed)
    {
        Shell.Settings.ShareStatistics = allowed;
        StatisticsText = string.Empty;
        Raise(nameof(StatisticsText));
        Raise(nameof(AsksForStatistics));
        Shell.Toasts.Success(T[allowed ? "Statistics.Allowed" : "Statistics.Refused"]);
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

        var unknown = T["Common.Unavailable"];
        string Part(string? name, double? temperature) => string.Join(", ", new[]
        {
            name is null ? null : PartNames.Short(name), temperature is { } degrees ? $"{degrees:0} °C" : null
        }.OfType<string>()) is { Length: > 0 } text ? text : unknown;

        _cpu.Show(T["Gauge.Cpu"], snapshot.CpuUsagePercent, Part(snapshot.ProcessorName, snapshot.CpuTemperature));
        _gpu.Show(T["Gauge.Gpu"], snapshot.GpuLoad, Part(snapshot.GpuName, snapshot.GpuTemperature));
        // A busy processor or graphics card is doing its job; a full memory or drive is a problem.
        _memory.Show(T["Gauge.Memory"], snapshot.MemoryPercent,
            snapshot.MemoryUsedBytes is { } used && snapshot.MemoryTotalBytes is { } total
                ? $"{Formatting.Bytes(used)} / {Formatting.Bytes(total)}"
                : unknown, 80, 90);
        Shell.Stage.Memory = snapshot.MemoryPercent ?? 0;

        var systemDrive = SystemDrive(snapshot);
        _disk.Show(T["Gauge.Disk"], systemDrive?.UsedPercent, systemDrive is null ? unknown
            : T.Format("Dashboard.DiskFree", Formatting.Bytes(systemDrive.TotalBytes - systemDrive.UsedBytes)), 85, 92);

        if (_checked)
        {
            UpdateHealth(snapshot, systemDrive);
        }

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

        _isCalm = report.Findings.All(finding => finding.Penalty < 15);
        var rows = report.Findings.Select(finding => (T.Format(finding.MessageKey, finding.Arguments), T[finding.MessageKey + ".Body"], PageFor(finding.Action))).ToList();
        if (Shell.Cleaner.ReclaimableBytes is var junk and >= WorthCleaning)
        {
            rows.Add((T.Format("Dashboard.Junk", Formatting.Bytes(junk)), T["Dashboard.Junk.Body"], Shell.Cleaner));
        }

        if (Services.Tweaks.Available.FirstOrDefault(tweak => tweak.Id == TweakCatalog.CrashRecordsId) is { } records && !Services.Tweaks.IsActive(records))
        {
            rows.Add((T["Dashboard.NoRecords"], T["Dashboard.NoRecords.Body"], Shell.Game));
        }

        var key = string.Join('|', rows.Select(row => row.Item1));
        if (key == _findingsKey)
        {
            return;
        }

        _findingsKey = key;
        Replace(Findings, rows.Select(row => new FindingItem(row.Item1, row.Item2, row.Item3 is null ? null : T["Dashboard.Look"],
            row.Item3 is not { } page ? null : new RelayCommand(() => _ = OpenAsync(page)))));
    }

    private async Task OpenAsync(PageViewModel page)
    {
        await Shell.NavigateAsync(page);
        if (page == Shell.Game)
        {
            await Shell.Game.SelectAsync(Shell.Game.Crashes);
        }
    }

    private PageViewModel? PageFor(HealthAction action) => action switch
    {
        HealthAction.RelieveMemory => Shell.Processes,
        HealthAction.OpenCleaner => Shell.Cleaner,
        HealthAction.OpenHardware => Shell.Hardware,
        HealthAction.OpenMonitors => Shell.Monitors,
        HealthAction.OpenStartup => Shell.Startup,
        HealthAction.OpenTweaks => Shell.Tweaks,
        _ => null
    };
}

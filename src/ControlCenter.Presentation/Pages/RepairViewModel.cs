using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>One repair: when it helps, what it does, how long it takes and what it costs.</summary>
public sealed class RepairToolItem : ObservableObject
{
    private bool _isOpen;

    public required RepairTool Tool { get; init; }
    public required string Title { get; init; }
    public required string When { get; init; }
    public required string What { get; init; }
    public required string Time { get; init; }

    /// <summary>The side effect, and whether it can be undone.</summary>
    public required string Effect { get; init; }
    public required AsyncCommand RunCommand { get; init; }
    public RelayCommand ToggleCommand => new(() => IsOpen = !IsOpen);

    public string Icon => Tool.Icon;

    public bool NeedsPermission => Tool.RequiresAdministrator;

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public bool IsRunning { get; private set; }

    public bool CanRun => !IsRunning;

    /// <summary>0 while the tool does not say how far it is.</summary>
    public int Percent { get; private set; }

    public bool HasPercent => IsRunning && Percent > 0;

    /// <summary>What it is doing now, or how it ended.</summary>
    public string State { get; private set; } = string.Empty;

    public string StateColor { get; private set; } = "Muted";

    internal void Show(bool isRunning, string state, string color, int percent = 0)
    {
        if ((isRunning, state, color, percent) != (IsRunning, State, StateColor, Percent))
        {
            (IsRunning, State, StateColor, Percent) = (isRunning, state, color, percent);
            RaiseAll();
        }
    }
}

public sealed record RepairToolGroup(string Title, IReadOnlyList<RepairToolItem> Tools);

/// <summary>What the check found out about one thing.</summary>
public sealed record CheckItem(FindingState State, string Title, string Text, string ActionText, AsyncCommand? ActionCommand)
{
    public bool HasAction => ActionCommand is not null;
}

/// <summary>Windows' own repair tools. Each one is always asked about first.</summary>
public sealed class RepairViewModel : PageViewModel
{
    private const string NotesPrefix = "network-before-reset-";
    private RepairStatus? _status;
    private bool _isWaiting;
    private bool _isRunning;
    private string? _notes;
    private readonly Dictionary<string, (string Text, string Color)> _ended = [];
    private readonly HashSet<string> _working = [];
    private IReadOnlyList<CheckFinding>? _findings;
    private StagePart? _looking;
    private bool _showsFine;

    /// <summary>In the order the light passes over the computer.</summary>
    private static readonly IReadOnlyDictionary<StagePart, SystemCheck[]> Plan = new Dictionary<StagePart, SystemCheck[]>
    {
        [StagePart.Ports] = [SystemCheck.Internet, SystemCheck.Audio, SystemCheck.PrintQueue],
        [StagePart.Processor] = [SystemCheck.HardwareErrors],
        [StagePart.Graphics] = [SystemCheck.GraphicsResets],
        [StagePart.Board] = [SystemCheck.Devices, SystemCheck.Services, SystemCheck.Clock],
        [StagePart.Memory] = [SystemCheck.MemoryExhausted],
        [StagePart.Disk] = [SystemCheck.DiskHealth, SystemCheck.DiskErrors, SystemCheck.DiskSpace]
    };

    public RepairViewModel(Shell shell) : base(shell, "Repair", "Wrench24")
    {
        RepairCommand = Command(RepairAsync);
        ResetNetworkCommand = Command(ResetNetworkAsync);
        OpenNotesCommand = new RelayCommand(() =>
        {
            if (_notes is not null)
            {
                Services.Shell.Open(_notes);
            }
        });
        CheckCommand = Command(CheckAsync);
        ShowFineCommand = new RelayCommand(() =>
        {
            _showsFine = !_showsFine;
            Raise(nameof(ShowsFine));
        });
        BuildTools();
    }

    /// <summary>Looks at everything and changes nothing.</summary>
    public AsyncCommand CheckCommand { get; }

    public RelayCommand ShowFineCommand { get; }

    /// <summary>The light stays on a part for at least this long, so the eye can follow.</summary>
    public TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(450);

    public IReadOnlyList<RepairToolGroup> Groups { get; private set; } = [];

    /// <summary>What needs attention, and what could not be found out.</summary>
    public ObservableCollection<CheckItem> Findings { get; } = new();

    public ObservableCollection<CheckItem> Fine { get; } = new();

    public bool HasFindings => Findings.Count > 0;

    public bool HasFine => Fine.Count > 0;

    public bool ShowsFine => _showsFine;

    public string FineText => T.Format("Repair.FineCount", Fine.Count);

    public override StageScene Scene => StageScene.Repair;

    public override string Heading => _looking is { } part ? T["Repair.Looking." + part]
        : _findings is not { } findings ? T["Repair.Heading"]
        : findings.Count(finding => finding.State == FindingState.Problem) is > 0 and var count ? T.Format(count == 1 ? "Repair.FoundOne" : "Repair.Found", count)
        : T["Repair.AllFine"];

    public override string Lead => _looking is not null ? T["Repair.LookingBody"]
        : _findings is null ? T["Repair.Lead"]
        : Findings.Count == 0 ? T["Repair.AllFineBody"]
        : Findings.All(item => item.State == FindingState.Unknown) ? T["Repair.SomeUnknownBody"]
        : T["Repair.FoundBody"];

    public override string MainText => T[_findings is null ? "Repair.Check" : "Repair.CheckAgain"];

    public override AsyncCommand MainCommand => CheckCommand;

    public override bool CanRunMain => _looking is null;

    public AsyncCommand RepairCommand { get; }

    public AsyncCommand ResetNetworkCommand { get; }

    public RelayCommand OpenNotesCommand { get; }

    /// <summary>Also true for a repair that was started before Lumenox was closed and opened again.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set => Set(ref _isRunning, value);
    }

    public bool CanRepair => !IsRunning && !_isWaiting;

    public int Percent => _status?.Percent ?? 0;

    public string ProgressText => _status is not { } status ? string.Empty
        : T.Format(status.Step == RepairStep.ComponentStore ? "Repair.StepStore" : "Repair.StepFiles", status.Percent);

    public bool HasResult => _status is not null && !IsRunning;

    public string ResultTitle => _status switch
    {
        null => string.Empty,
        { FinishedAt: { } finished } => T.Format("Repair.Finished", Shell.History.Moment(finished)),
        { StartedAt: var started } => T.Format("Repair.Interrupted", Shell.History.Moment(started))
    };

    public string StoreResult => _status?.ComponentStoreCode is not { } code ? string.Empty
        : _status.ComponentStoreHealthy ? T["Repair.StoreHealthy"]
        : T.Format("Repair.StoreFailed", "0x" + code.ToString("X8", CultureInfo.InvariantCulture));

    public string FilesResult => _status?.FinishedAt is null ? string.Empty : T["Repair.Files." + _status.SystemFiles];

    public string StateColor => _status switch
    {
        { FinishedAt: not null, ComponentStoreHealthy: true, SystemFiles: SystemFileResult.Healthy or SystemFileResult.Repaired } => "Success",
        _ => "Warning"
    };

    /// <summary>A file with the network settings from before the last reset.</summary>
    public bool HasNotes => _notes is not null;

    public override Task ActivateAsync()
    {
        _notes = Directory.Exists(Services.DataDirectory)
            ? Directory.GetFiles(Services.DataDirectory, NotesPrefix + "*.txt").Order(StringComparer.Ordinal).LastOrDefault()
            : null;
        ReadStatus();
        return Task.CompletedTask;
    }

    public override void OnLanguageChanged()
    {
        BuildTools();
        ShowFindings();
        ShowTools();
        base.OnLanguageChanged();
    }

    private async Task CheckAsync()
    {
        var found = new List<CheckFinding>();
        var marks = new Dictionary<StagePart, bool>();
        _findings = null;
        ShowFindings();
        Shell.Stage.Marks = marks;
        try
        {
            foreach (var (part, checks) in Plan)
            {
                _looking = part;
                Shell.Stage.Scan = part;
                RaiseHeader();
                var results = Task.WhenAll(checks.Select(check => Services.Checker.RunAsync(check)));
                await Task.WhenAll(results, Task.Delay(Pause));
                found.AddRange(await results);
                // Something nobody could look at gets no tick.
                if (!found.TakeLast(checks.Length).All(finding => finding.State == FindingState.Unknown))
                {
                    marks = new Dictionary<StagePart, bool>(marks) { [part] = found.TakeLast(checks.Length).All(finding => finding.State != FindingState.Problem) };
                    Shell.Stage.Marks = marks;
                }
            }

            _findings = found;
        }
        finally
        {
            _looking = null;
            Shell.Stage.Scan = null;
            ShowFindings();
        }
    }

    private void ShowFindings()
    {
        var items = (_findings ?? []).OrderBy(finding => finding.State == FindingState.Unknown).Select(finding => (finding.State, Item: Show(finding))).ToArray();
        Replace(Findings, items.Where(entry => entry.State != FindingState.Fine).Select(entry => entry.Item));
        Replace(Fine, items.Where(entry => entry.State == FindingState.Fine).Select(entry => entry.Item));
        RaiseAll();
    }

    private CheckItem Show(CheckFinding finding)
    {
        var text = finding.State == FindingState.Unknown ? T["Repair.CheckUnknown"]
            : T.Format($"Repair.Check.{finding.Check}.{finding.State}", finding.Detail, SystemChecks.Days);
        var (action, command) = finding.State != FindingState.Problem ? (string.Empty, null)
            : SystemChecks.ToolFor(finding.Check) is { } tool ? (T[$"Repair.Tool.{tool}.Start"], Command(() => RunAsync(tool)))
            : SystemChecks.PageFor(finding.Check) is { } page ? (T.Format("Repair.OpenPage", T["Nav." + page]), Command(() => OpenAsync(new Core.Computer.PartLink(page, "page:" + page))))
            : (string.Empty, (AsyncCommand?)null);
        return new CheckItem(finding.State, T[$"Repair.Check.{finding.Check}.Title"], text, action, command);
    }

    protected override int HiddenCount => RepairTools.All.Count - Groups.Sum(group => group.Tools.Count);

    public override void OnViewChanged()
    {
        BuildTools();
        ShowTools();
        Raise(nameof(Groups));
        base.OnViewChanged();
    }

    private void BuildTools() => Groups = RepairTools.All.Where(tool => ShowsAll || !tool.IsExpert || _ended.ContainsKey(tool.Id)).GroupBy(tool => tool.Group).Select(group => new RepairToolGroup(
        T["Repair.Group." + group.Key],
        group.Select(tool => new RepairToolItem
        {
            Tool = tool,
            Title = T[$"Repair.Tool.{tool.Id}.Title"],
            When = T[$"Repair.Tool.{tool.Id}.When"],
            What = T[$"Repair.Tool.{tool.Id}.What"],
            Time = T[$"Repair.Tool.{tool.Id}.Time"],
            Effect = T[$"Repair.Tool.{tool.Id}.Effect"],
            RunCommand = Command(() => RunAsync(tool.Id))
        }).ToArray())).ToArray();

    private void ShowTools()
    {
        var scan = Services.Repair.ReadDiskScan();
        foreach (var item in Groups.SelectMany(group => group.Tools))
        {
            var (text, color) = _ended.GetValueOrDefault(item.Tool.Id, (string.Empty, "Muted"));
            switch (item.Tool.Id)
            {
                case RepairTools.SystemFiles:
                    item.Show(IsRunning || _isWaiting, IsRunning ? ProgressText + "\n" + T["Repair.KeepsRunning"]
                        : string.Join('\n', new[] { ResultTitle, StoreResult, FilesResult }.Where(line => line.Length > 0)), HasResult ? StateColor : "Muted", Percent);
                    break;

                case RepairTools.DiskScan when scan is not null:
                    item.Show(scan.FinishedAt is null, scan.FinishedAt is { } finished
                            ? T.Format(scan.Code == 0 ? "Repair.DiskFine" : "Repair.DiskTrouble", Shell.History.Moment(finished))
                            : T.Format("Repair.DiskScanning", scan.Percent),
                        scan.FinishedAt is null ? "Muted" : scan.Code == 0 ? "Success" : "Warning", scan.Percent);
                    break;

                default:
                    var works = _working.Contains(item.Tool.Id);
                    item.Show(works, works ? T["Repair.Working"] : text, color);
                    break;
            }
        }
    }

    private Task RunAsync(string id) => id switch
    {
        RepairTools.SystemFiles => RepairAsync(),
        RepairTools.Network => ResetNetworkAsync(),
        _ => RunToolAsync(id)
    };

    private async Task RunToolAsync(string id)
    {
        string Text(string part) => T[$"Repair.Tool.{id}.{part}"];
        if (_working.Contains(id) || !await Shell.Dialog.ConfirmAsync(Text("Title"), $"{Text("What")}\n\n{Text("Effect")}", Text("Start")))
        {
            return;
        }

        _working.Add(id);
        ShowTools();
        MachineResult result;
        try
        {
            result = id != RepairTools.Runtime ? await Services.Repair.RunAsync(id)
                : await Shell.Game.Crashes.UpdateRuntimeAsync() ? MachineResult.Done : MachineResult.Partly;
        }
        catch
        {
            _ended[id] = (T["Repair.Failed"], "Warning");
            throw;
        }
        finally
        {
            _working.Remove(id);
            ShowTools();
        }

        switch (result)
        {
            case MachineResult.Done:
                _ended[id] = (T.Format("Repair.DoneAt", Shell.History.Moment(DateTimeOffset.Now)), "Success");
                Shell.Toasts.Success(Text("Done"));
                break;
            case MachineResult.Partly:
                // The update of the runtime has already said itself why nothing was installed.
                break;
            case MachineResult.Declined:
                Shell.Toasts.Info(T["Error.MachineDeclined"]);
                break;
            case MachineResult.Busy:
                Shell.Toasts.Info(T["Repair.Busy"]);
                break;
            case MachineResult.Invalid:
                Shell.Toasts.Info(T["Repair.NotHere"]);
                break;
            default:
                _ended[id] = (T["Repair.Failed"], "Warning");
                Shell.Toasts.Error(T["Repair.Failed"]);
                break;
        }

        ShowTools();
    }

    public override Task TickAsync()
    {
        if (_working.Contains(RepairTools.DiskScan))
        {
            ShowTools();
        }

        if (IsRunning || _isWaiting)
        {
            ReadStatus();
        }

        return Task.CompletedTask;
    }

    private void ReadStatus()
    {
        // Unreadable for a moment while the helper replaces the file; the last known state is better than none.
        _status = Services.Repair.Read() ?? _status;
        IsRunning = _status is not null && Services.Repair.IsRunning(_status);
        ShowTools();
        RaiseAll();
    }

    private async Task RepairAsync()
    {
        if (!CanRepair || !await Shell.Dialog.ConfirmAsync(T["Repair.Tool.system-files.Title"], $"{T["Repair.Tool.system-files.What"]}\n\n{T["Repair.Tool.system-files.Effect"]}", T["Repair.Tool.system-files.Start"]))
        {
            return;
        }

        _isWaiting = true;
        RaiseAll();
        MachineResult result;
        try
        {
            result = await Services.Repair.RepairAsync();
        }
        finally
        {
            _isWaiting = false;
            ReadStatus();
        }

        switch (result)
        {
            case MachineResult.Done:
                // The user may be on another page by now.
                Shell.Toasts.Success(T["Repair.Files.Done"]);
                break;
            case MachineResult.Declined:
                Shell.Toasts.Info(T["Error.MachineDeclined"]);
                break;
            case MachineResult.Busy:
                Shell.Toasts.Info(T["Repair.Busy"]);
                break;
            default:
                Shell.Toasts.Error(T["Repair.Failed"]);
                break;
        }
    }

    private async Task ResetNetworkAsync()
    {
        var adapters = Services.Repair.ReadNetwork();
        var message = T["Repair.Network.Confirm"];
        if (adapters.Where(adapter => adapter.IsManual).Select(adapter => "• " + adapter.Name).ToArray() is { Length: > 0 } manual)
        {
            message += "\n\n" + T.Format("Repair.Network.Manual", string.Join('\n', manual));
        }

        if (!await Shell.Dialog.ConfirmAsync(T["Repair.Tool.network.Title"], message, T["Repair.Tool.network.Start"], isDanger: true))
        {
            return;
        }

        // Written first: if this fails, nothing is reset.
        Directory.CreateDirectory(Services.DataDirectory);
        var notes = Path.Combine(Services.DataDirectory,
            NotesPrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
        await File.WriteAllTextAsync(notes, Describe(adapters), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var result = await Services.Repair.ResetNetworkAsync();
        switch (result)
        {
            case MachineResult.Done or MachineResult.Partly:
                _notes = notes;
                _ended[RepairTools.Network] = (T.Format("Repair.DoneAt", Shell.History.Moment(DateTimeOffset.Now)), "Success");
                ShowTools();
                Raise(nameof(HasNotes));
                Shell.Toasts.Success(T[result == MachineResult.Done ? "Repair.Network.Done" : "Repair.Network.Partly"]);
                break;
            case MachineResult.Declined:
                File.Delete(notes);
                Shell.Toasts.Info(T["Error.MachineDeclined"]);
                break;
            default:
                Shell.Toasts.Error(T["Repair.Failed"]);
                break;
        }
    }

    private string Describe(IReadOnlyList<AdapterNote> adapters)
    {
        var text = new StringBuilder().AppendLine(T.Format("Repair.Notes.Title", Shell.History.Moment(DateTimeOffset.Now)));
        foreach (var adapter in adapters)
        {
            string Mark(bool manual) => manual ? $" ({T["Repair.Notes.Manual"]})" : string.Empty;
            text.AppendLine().AppendLine(adapter.Name)
                .AppendLine($"  IPv4: {string.Join(", ", adapter.Addresses)}{Mark(adapter.HasManualAddress)}")
                .AppendLine($"  {T["Network.Gateway"]}: {string.Join(", ", adapter.Gateways)}")
                .AppendLine($"  DNS: {string.Join(", ", adapter.DnsServers)}{Mark(adapter.HasManualServers)}");
        }

        return text.ToString();
    }
}

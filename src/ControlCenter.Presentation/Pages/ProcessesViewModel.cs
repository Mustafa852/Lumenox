using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public enum ProcessOrder
{
    Memory,
    Cpu,
    Gpu,
    Disk
}

public sealed class ProcessItem : ObservableObject
{
    private bool _isOpen;

    /// <summary>The name Windows knows it by.</summary>
    public required string Name { get; init; }

    public required AsyncCommand EndCommand { get; init; }
    public required AsyncCommand CloseCommand { get; init; }
    public required AsyncCommand SlowCommand { get; init; }
    public required RelayCommand FolderCommand { get; init; }
    public required RelayCommand ToggleCommand { get; init; }

    public ProcessGroup Group { get; private set; } = null!;

    public string Title { get; private set; } = string.Empty;

    /// <summary>What it is, as far as that is known.</summary>
    public string About { get; private set; } = string.Empty;

    public string? Path => Group.Path;

    public string Memory { get; private set; } = string.Empty;
    public string Cpu { get; private set; } = string.Empty;
    public string Gpu { get; private set; } = string.Empty;
    public string Disk { get; private set; } = string.Empty;

    /// <summary>Who made it, how many parts it has and which file it is.</summary>
    public string Details { get; private set; } = string.Empty;

    /// <summary>Why it cannot be closed, or empty.</summary>
    public string Protection { get; private set; } = string.Empty;

    public string SlowText { get; private set; } = string.Empty;

    /// <summary>The colour of its tower, or null when it has none.</summary>
    public string? Color { get; private set; }

    public bool CanEnd { get; private set; }

    public bool CanClose => CanEnd && Group.Kind == ProcessKind.App;

    public bool HasFile => Group.Path is not null;

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    internal void Show(ProcessGroup group, string title, string about, string details, string protection, string slowText, bool canEnd, string? color)
    {
        var after = (title, about, details, protection, slowText, canEnd, color, Formatting.Bytes(group.MemoryBytes),
            Percent(group.CpuPercent), Percent(group.GpuPercent), group.TransferPerSecond < 1024 ? "—" : Formatting.Rate(group.TransferPerSecond));
        var changed = after != (Title, About, Details, Protection, SlowText, CanEnd, Color, Memory, Cpu, Gpu, Disk) || Group?.Kind != group.Kind || Group?.Path != group.Path;
        Group = group;
        (Title, About, Details, Protection, SlowText, CanEnd, Color, Memory, Cpu, Gpu, Disk) = after;
        if (changed)
        {
            RaiseAll();
        }
    }

    private static string Percent(double value) => value < 0.05 ? "—" : $"{value:0.0}%";
}

/// <param name="Kind">Null for all of them.</param>
public sealed class ProcessFilter(ProcessKind? kind, Action<ProcessFilter> select) : ObservableObject
{
    private bool _isSelected;

    public ProcessKind? Kind { get; } = kind;

    public string Title { get; private set; } = string.Empty;

    public RelayCommand SelectCommand => new(() => select(this));

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    internal void Name(string title)
    {
        Title = title;
        Raise(nameof(Title));
    }
}

public sealed class ProcessesViewModel : PageViewModel
{
    private const int MaximumRows = 60;

    private readonly string?[] _slots = new string?[StageTower.Slots];
    private IReadOnlyList<ProcessGroup> _latest = Array.Empty<ProcessGroup>();
    private string _search = string.Empty;
    private string? _pointed;
    private ProcessOrder _order;
    private ProcessFilter _filter;
    private bool _holdOrder;

    public ProcessesViewModel(Shell shell) : base(shell, "Processes", "Apps24")
    {
        SortCommand = new RelayCommand(parameter => Order = Enum.Parse<ProcessOrder>((string)parameter!));
        Filters = new ProcessKind?[] { null, ProcessKind.App, ProcessKind.Background, ProcessKind.Windows }
            .Select(kind => new ProcessFilter(kind, Select)).ToArray();
        _filter = Filters[0];
        _filter.IsSelected = true;
        NameFilters();
    }

    /// <summary>Takes the name of a <see cref="ProcessOrder"/>.</summary>
    public RelayCommand SortCommand { get; }

    public IReadOnlyList<ProcessFilter> Filters { get; }

    public ObservableCollection<ProcessItem> Items { get; } = new();

    public override StageScene Scene => StageScene.Processes;

    public override string Heading => Shell.Telemetry.Latest?.MemoryUsedBytes is { } used
        ? T.Format("Processes.Heading", Formatting.Bytes(used))
        : Title;

    public override string Lead => T["Processes.Lead"];

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? string.Empty))
            {
                Render();
            }
        }
    }

    public ProcessOrder Order
    {
        get => _order;
        set
        {
            _order = value;
            Render();
            Raise();
        }
    }

    public string Summary { get; private set; } = string.Empty;

    /// <summary>Nothing has been read yet.</summary>
    public bool IsLoading => _latest.Count == 0;

    public bool NoMatch => _latest.Count > 0 && Items.Count == 0;

    /// <summary>Set while the pointer is over the list, so a row does not move away from under a click.</summary>
    public bool HoldOrder
    {
        get => _holdOrder;
        set
        {
            if (_holdOrder == value)
            {
                return;
            }

            _holdOrder = value;
            if (!value)
            {
                Render();
            }
        }
    }

    /// <summary>Lights up the tower of the row under the pointer.</summary>
    public void PointAt(ProcessItem? item)
    {
        if (_pointed != item?.Name)
        {
            _pointed = item?.Name;
            ShowTowers();
        }
    }

    public override async Task ActivateAsync()
    {
        _holdOrder = false;
        await TickAsync();
    }

    public override async Task TickAsync()
    {
        await Shell.Telemetry.PollAsync();
        Shell.Stage.Memory = Shell.Telemetry.Latest?.MemoryPercent ?? 0;
        await SampleAsync();
    }

    public override void OnLanguageChanged()
    {
        NameFilters();
        Render();
        base.OnLanguageChanged();
    }

    private async Task SampleAsync()
    {
        _latest = await Services.Processes.SampleAsync();
        Render(HoldOrder);
    }

    private void Select(ProcessFilter filter)
    {
        _filter.IsSelected = false;
        _filter = filter;
        filter.IsSelected = true;
        Render();
    }

    private void NameFilters()
    {
        foreach (var filter in Filters)
        {
            filter.Name(T["Processes.Kind." + (filter.Kind?.ToString() ?? "All")]);
        }
    }

    private bool Matches(ProcessGroup group) => (_filter.Kind is null || group.Kind == _filter.Kind)
        && (Search.Length == 0 || group.Name.Contains(Search, StringComparison.OrdinalIgnoreCase)
            || group.Title?.Contains(Search, StringComparison.CurrentCultureIgnoreCase) == true);

    private void Render(bool keepOrder = false)
    {
        FillSlots();
        var filtered = _latest.Where(Matches);
        Func<ProcessGroup, double> by = Order switch
        {
            ProcessOrder.Cpu => group => group.CpuPercent,
            ProcessOrder.Gpu => group => group.GpuPercent,
            ProcessOrder.Disk => group => group.TransferPerSecond,
            _ => group => group.MemoryBytes
        };
        var ordered = filtered.OrderByDescending(by).ThenByDescending(group => group.MemoryBytes).Take(MaximumRows).ToArray();
        if (keepOrder)
        {
            ordered = InShownOrder(filtered, ordered);
        }

        var existing = Items.ToDictionary(item => item.Name, StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < ordered.Length; i++)
        {
            var group = ordered[i];
            if (!existing.TryGetValue(group.Name, out var item))
            {
                item = Create(group.Name);
                Describe(item, group);
                Items.Insert(i, item);
                continue;
            }

            var at = Items.IndexOf(item);
            if (at != i)
            {
                Items.Move(at, i);
            }

            Describe(item, group);
        }

        while (Items.Count > ordered.Length)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        Summary = T.Format("Processes.Summary", _latest.Count, _latest.Sum(group => group.ProcessIds.Count));
        Raise(nameof(Summary));
        Raise(nameof(IsLoading));
        Raise(nameof(NoMatch));
        RaiseHeader();
        ShowTowers();
    }

    private void Describe(ProcessItem item, ProcessGroup group)
    {
        var isProtected = ProtectedProcesses.Contains(group.Name);
        var about = KnownPrograms.KindOf(group.Name) is { } kind ? T["Processes.About." + kind] : group.Maker ?? T["Processes.About.Unknown"];
        var slot = Array.IndexOf(_slots, group.Name);
        item.Show(group, TitleOf(group), group.IsSlowed ? T.Format("Processes.Slowed", about) : about,
            string.Join("\n", new[]
            {
                group.ProcessIds.Count > 1 ? T.Format("Processes.Parts", group.ProcessIds.Count) : null,
                group.Maker is { } maker && maker != about ? T.Format("Processes.Maker", maker) : null,
                group.Path ?? group.Name
            }.OfType<string>()),
            isProtected ? T["Processes.Protected"] : group.InSession ? string.Empty : T["Processes.Service"],
            T[group.IsSlowed ? "Processes.Faster" : "Processes.Slower"],
            group.InSession && !isProtected,
            slot < 0 ? null : StageState.ColorOf(slot));
    }

    internal static string TitleOf(ProcessGroup group) =>
        // Some makers write a whole sentence, or nothing useful, into the name of their file.
        group.Title is { Length: > 1 and <= 40 } title && !title.Equals(group.Name + ".exe", StringComparison.OrdinalIgnoreCase) ? title : group.Name;

    /// <summary>The largest programs get a tower each and keep their place while they have one.</summary>
    private void FillSlots()
    {
        var largest = _latest.OrderByDescending(group => group.MemoryBytes).Take(_slots.Length).Select(group => group.Name).ToList();
        for (var i = 0; i < _slots.Length; i++)
        {
            if (_slots[i] is { } name && !largest.Remove(name))
            {
                _slots[i] = null;
            }
        }

        for (var i = 0; i < _slots.Length && largest.Count > 0; i++)
        {
            if (_slots[i] is null)
            {
                _slots[i] = largest[0];
                largest.RemoveAt(0);
            }
        }
    }

    private void ShowTowers()
    {
        var groups = _latest.ToDictionary(group => group.Name, StringComparer.OrdinalIgnoreCase);
        Shell.Stage.Towers = _slots.Select((name, slot) => (name, slot))
            .Where(entry => entry.name is not null && groups.ContainsKey(entry.name))
            .Select(entry => new StageTower(entry.name!, TitleOf(groups[entry.name!])[..1].ToUpper(Culture), groups[entry.name!].MemoryBytes,
                entry.slot, entry.name == _pointed))
            .ToArray();
    }

    /// <summary>The rows already on screen stay where they are; newcomers join at the end.</summary>
    private ProcessGroup[] InShownOrder(IEnumerable<ProcessGroup> all, ProcessGroup[] ordered)
    {
        var present = all.ToDictionary(group => group.Name, StringComparer.OrdinalIgnoreCase);
        var kept = Items.Where(item => present.ContainsKey(item.Name)).Select(item => present[item.Name]).ToList();
        var names = kept.Select(group => group.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        kept.AddRange(ordered.Where(group => !names.Contains(group.Name)).Take(Math.Max(0, MaximumRows - kept.Count)));
        return kept.ToArray();
    }

    private ProcessItem Create(string name)
    {
        ProcessItem? item = null;
        item = new ProcessItem
        {
            Name = name,
            EndCommand = Command(() => EndAsync(item!)),
            CloseCommand = Command(() => CloseAsync(item!)),
            SlowCommand = Command(() => SlowAsync(item!)),
            FolderCommand = new RelayCommand(() =>
            {
                if (item!.Path is { } path && File.Exists(path))
                {
                    Services.Shell.ShowInFolder(path);
                }
            }),
            ToggleCommand = new RelayCommand(() =>
            {
                // One at a time keeps the list a list.
                foreach (var other in Items.Where(other => other.IsOpen && other != item))
                {
                    other.IsOpen = false;
                }

                item!.IsOpen = !item.IsOpen;
            })
        };
        return item;
    }

    /// <summary>The program gets the chance to ask about unsaved work.</summary>
    private async Task CloseAsync(ProcessItem item)
    {
        if (!item.CanClose)
        {
            return;
        }

        var asked = await Services.Processes.CloseAsync(item.Group.ProcessIds.ToArray());
        if (asked == 0)
        {
            Shell.Toasts.Info(T.Format("Processes.NoWindow", item.Title));
        }
        else
        {
            Shell.Toasts.Success(T.Format("Processes.Asked", item.Title));
        }

        await SampleAsync();
    }

    private async Task SlowAsync(ProcessItem item)
    {
        if (!item.CanEnd)
        {
            return;
        }

        var slow = !item.Group.IsSlowed;
        var changed = await Services.Processes.SlowDownAsync(item.Group.ProcessIds.ToArray(), slow);
        if (changed == 0)
        {
            Shell.Toasts.Info(T.Format("Processes.SlowFailed", item.Title));
        }
        else
        {
            Shell.Toasts.Success(T.Format(slow ? "Processes.SlowDone" : "Processes.FastDone", item.Title));
        }

        await SampleAsync();
    }

    private async Task EndAsync(ProcessItem item)
    {
        // Capture now: the list keeps refreshing while the question is open.
        var ids = item.Group.ProcessIds.ToArray();
        if (!item.CanEnd ||
            !await Shell.Dialog.ConfirmAsync(T["Processes.EndTitle"], T.Format("Processes.EndMessage", item.Title, ids.Length),
                T["Processes.End"], isDanger: true))
        {
            return;
        }

        var ended = await Services.Processes.EndAsync(ids);
        if (ended == 0)
        {
            Shell.Toasts.Error(T.Format("Processes.EndFailed", item.Title));
        }
        else
        {
            Shell.Toasts.Success(T.Format("Processes.Ended", item.Title, ended));
        }

        await SampleAsync();
    }
}

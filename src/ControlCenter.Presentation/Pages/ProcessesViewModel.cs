using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Presentation.Pages;

public sealed class ProcessItem : ObservableObject
{
    private string _memory = string.Empty;
    private string _cpu = string.Empty;
    private string _count = string.Empty;
    private bool _canEnd;

    public required string Name { get; init; }

    public bool CanEnd
    {
        get => _canEnd;
        set => Set(ref _canEnd, value);
    }

    public required AsyncCommand EndCommand { get; init; }
    public ProcessGroup Group { get; set; } = null!;

    public string Memory
    {
        get => _memory;
        set => Set(ref _memory, value);
    }

    public string Cpu
    {
        get => _cpu;
        set => Set(ref _cpu, value);
    }

    public string Count
    {
        get => _count;
        set => Set(ref _count, value);
    }
}

public sealed class ProcessesViewModel : PageViewModel
{
    private const int MaximumRows = 60;

    /// <summary>Ending these takes Windows, sign-in or security down with them.</summary>
    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "ctfmon", "MsMpEng", "NisSrv",
        "SecurityHealthService", "Lumenox"
    };

    private IReadOnlyList<ProcessGroup> _latest = Array.Empty<ProcessGroup>();
    private string _search = string.Empty;
    private bool _sortByCpu;
    private bool _holdOrder;
    private int _ticks;

    public ProcessesViewModel(Shell shell) : base(shell, "Processes", "Apps24")
    {
        SortByMemoryCommand = new RelayCommand(() => SortByCpu = false);
        SortByCpuCommand = new RelayCommand(() => SortByCpu = true);
    }

    public RelayCommand SortByMemoryCommand { get; }

    public RelayCommand SortByCpuCommand { get; }

    public ObservableCollection<ProcessItem> Items { get; } = new();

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

    public bool SortByCpu
    {
        get => _sortByCpu;
        set
        {
            _sortByCpu = value;
            Render();
            Raise();
            Raise(nameof(SortByMemory));
        }
    }

    public bool SortByMemory => !_sortByCpu;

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

    public override Task ActivateAsync()
    {
        _holdOrder = false;
        return SampleAsync();
    }

    public override Task TickAsync() => ++_ticks % 2 == 0 ? SampleAsync() : Task.CompletedTask;

    public override void OnLanguageChanged()
    {
        Render();
        base.OnLanguageChanged();
    }

    private async Task SampleAsync()
    {
        _latest = await Services.Processes.SampleAsync();
        Render(HoldOrder);
    }

    private void Render(bool keepOrder = false)
    {
        var filtered = _latest
            .Where(group => Search.Length == 0 || group.Name.Contains(Search, StringComparison.OrdinalIgnoreCase));
        var ordered = (SortByCpu
                ? filtered.OrderByDescending(group => group.CpuPercent).ThenByDescending(group => group.MemoryBytes)
                : filtered.OrderByDescending(group => group.MemoryBytes))
            .Take(MaximumRows)
            .ToArray();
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
                Items.Insert(i, item);
            }
            else
            {
                var at = Items.IndexOf(item);
                if (at != i)
                {
                    Items.Move(at, i);
                }
            }

            item.Group = group;
            item.CanEnd = group.InSession && !Protected.Contains(group.Name);
            item.Memory = Formatting.Bytes(group.MemoryBytes);
            item.Cpu = $"{group.CpuPercent:0.0}%";
            item.Count = group.ProcessIds.Count > 1 ? $"× {group.ProcessIds.Count}" : string.Empty;
        }

        while (Items.Count > ordered.Length)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        Summary = T.Format("Processes.Summary",
            _latest.Sum(group => group.ProcessIds.Count),
            Formatting.Bytes(_latest.Sum(group => group.MemoryBytes)));
        Raise(nameof(Summary));
        Raise(nameof(IsLoading));
        Raise(nameof(NoMatch));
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
            EndCommand = Command(() => EndAsync(item!))
        };
        return item;
    }

    private async Task EndAsync(ProcessItem item)
    {
        // Capture now: the list keeps refreshing while the question is open.
        var ids = item.Group.ProcessIds.ToArray();
        if (!item.CanEnd ||
            !await Shell.Dialog.ConfirmAsync(T["Processes.EndTitle"], T.Format("Processes.EndMessage", item.Name, ids.Length),
                T["Processes.End"], isDanger: true))
        {
            return;
        }

        var ended = await Services.Processes.EndAsync(ids);
        if (ended == 0)
        {
            Shell.Toasts.Error(T.Format("Processes.EndFailed", item.Name));
        }
        else
        {
            Shell.Toasts.Success(T.Format("Processes.Ended", item.Name, ended));
        }

        await SampleAsync();
    }
}

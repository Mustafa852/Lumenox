using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Presentation.Pages;

public sealed class ProcessItem : ObservableObject
{
    private string _memory = string.Empty;
    private string _cpu = string.Empty;
    private string _count = string.Empty;

    public required string Name { get; init; }
    public required bool CanEnd { get; init; }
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

    public override Task ActivateAsync() => SampleAsync();

    public override Task TickAsync() => ++_ticks % 2 == 0 ? SampleAsync() : Task.CompletedTask;

    public override void OnLanguageChanged()
    {
        Render();
        base.OnLanguageChanged();
    }

    private async Task SampleAsync()
    {
        _latest = await Services.Processes.SampleAsync();
        Render();
    }

    private void Render()
    {
        var filtered = _latest
            .Where(group => Search.Length == 0 || group.Name.Contains(Search, StringComparison.OrdinalIgnoreCase));
        var ordered = (SortByCpu
                ? filtered.OrderByDescending(group => group.CpuPercent).ThenByDescending(group => group.MemoryBytes)
                : filtered.OrderByDescending(group => group.MemoryBytes))
            .Take(MaximumRows)
            .ToArray();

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
    }

    private ProcessItem Create(string name)
    {
        ProcessItem? item = null;
        item = new ProcessItem
        {
            Name = name,
            CanEnd = !Protected.Contains(name),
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

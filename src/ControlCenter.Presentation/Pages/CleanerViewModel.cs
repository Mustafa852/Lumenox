using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed class CleanupItem : ObservableObject
{
    private readonly Action _changed;
    private bool _isSelected;

    public CleanupItem(CleanupCategoryScan scan, bool? choice, Action changed)
    {
        Scan = scan;
        _changed = changed;
        Choice = choice;
        // Emptying the Recycle Bin is the one choice that destroys something the user may want back.
        _isSelected = choice ?? (scan.FileCount > 0 && scan.Kind != CleanupCategoryKind.RecycleBin);
    }

    /// <summary>What the user set by hand, or null while the default applies.</summary>
    public bool? Choice { get; private set; }

    public CleanupCategoryScan Scan { get; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Size { get; init; }
    public required string Count { get; init; }
    public bool HasFiles => Scan.FileCount > 0;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                Choice = value;
                _changed();
            }
        }
    }
}

public sealed class CleanerViewModel : PageViewModel
{
    private bool _isBusy;
    private string _result = string.Empty;
    private string _memoryResult = string.Empty;

    public CleanerViewModel(Shell shell) : base(shell, "Cleaner", "Broom24")
    {
        ScanCommand = Command(ScanAsync);
        CleanCommand = Command(CleanAsync);
        RelieveMemoryCommand = Command(RelieveMemoryAsync);
    }

    public AsyncCommand ScanCommand { get; }

    public AsyncCommand CleanCommand { get; }

    public AsyncCommand RelieveMemoryCommand { get; }

    public ObservableCollection<CleanupItem> Items { get; } = new();

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public string Result
    {
        get => _result;
        private set
        {
            Set(ref _result, value);
            Raise(nameof(HasResult));
        }
    }

    public bool HasResult => Result.Length > 0;

    public string MemoryResult
    {
        get => _memoryResult;
        private set
        {
            Set(ref _memoryResult, value);
            Raise(nameof(HasMemoryResult));
        }
    }

    public bool HasMemoryResult => MemoryResult.Length > 0;

    public bool HasItems => Items.Count > 0;

    public bool CanClean => Items.Any(item => item.IsSelected && item.HasFiles) && !IsBusy;

    public string SelectedText => T.Format("Cleaner.Selected",
        Formatting.Bytes(Items.Where(item => item.IsSelected).Sum(item => item.Scan.SizeBytes)));

    public override Task ActivateAsync() => Items.Count == 0 && !IsBusy ? ScanAsync() : Task.CompletedTask;

    public override void OnLanguageChanged()
    {
        Replace(Items, Items.Select(item => Create(item.Scan, item.Choice)).ToArray());
        Result = string.Empty;
        MemoryResult = string.Empty;
        base.OnLanguageChanged();
    }

    private async Task ScanAsync()
    {
        IsBusy = true;
        RaiseSelection();
        try
        {
            var scans = await Services.Cleanup.ScanAsync();
            var choices = Items.ToDictionary(item => item.Scan.Kind, item => item.Choice);
            // A new scan keeps the user's ticks, except that the Recycle Bin is never ticked for them again.
            Replace(Items, scans.Select(scan => Create(scan,
                choices.GetValueOrDefault(scan.Kind) is { } choice && !(choice && scan.Kind == CleanupCategoryKind.RecycleBin)
                    ? choice
                    : null)).ToArray());
        }
        finally
        {
            IsBusy = false;
            Raise(nameof(HasItems));
            RaiseSelection();
        }
    }

    private CleanupItem Create(CleanupCategoryScan scan, bool? choice) => new(scan, choice, RaiseSelection)
    {
        Title = T[$"Cleaner.{scan.Kind}.Title"],
        Description = T[$"Cleaner.{scan.Kind}.Body"],
        Size = Formatting.Bytes(scan.SizeBytes),
        Count = T.Format("Cleaner.Files", scan.FileCount)
    };

    private void RaiseSelection()
    {
        Raise(nameof(CanClean));
        Raise(nameof(SelectedText));
    }

    private async Task CleanAsync()
    {
        var selected = Items.Where(item => item.IsSelected && item.HasFiles).Select(item => item.Scan).ToArray();
        if (selected.Length == 0 ||
            !await Shell.Dialog.ConfirmAsync(T["Cleaner.ConfirmTitle"],
                T.Format("Cleaner.ConfirmMessage", Formatting.Bytes(selected.Sum(scan => scan.SizeBytes))) +
                    "\n\n" + string.Join("\n", Items.Where(item => item.IsSelected && item.HasFiles).Select(item => "• " + item.Title)),
                T["Cleaner.Clean"], isDanger: true))
        {
            return;
        }

        IsBusy = true;
        RaiseSelection();
        try
        {
            var result = await Services.Cleanup.CleanAsync(selected);
            Result = T.Format("Cleaner.Result", Formatting.Bytes(result.ReclaimedBytes), result.DeletedFiles, result.SkippedFiles);
            Shell.Toasts.Success(Result);
        }
        finally
        {
            IsBusy = false;
        }

        await ScanAsync();
    }

    public async Task RelieveMemoryAsync()
    {
        if (!await ConfirmChangeAsync(T["Memory.Confirm"]))
        {
            return;
        }

        var result = await Services.Memory.RelieveAsync();
        MemoryResult = T.Format("Memory.Result", Formatting.Bytes(result.AvailableMemoryIncrease), result.TrimmedProcesses);
        Shell.Toasts.Success(MemoryResult);
    }
}

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

/// <summary>What one program or folder left behind. Small ones share a row.</summary>
public sealed class CleanupPartItem : ObservableObject
{
    private bool _isSelected;
    private string _outcome = string.Empty;

    public required IReadOnlyList<CleanupPart> Parts { get; init; }
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Place { get; init; }
    public required string Size { get; init; }
    public required string Count { get; init; }
    public required string Largest { get; init; }
    public required RelayCommand OpenCommand { get; init; }
    public required Action Changed { get; init; }

    public long SizeBytes => Parts.Sum(part => part.SizeBytes);

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                Changed();
            }
        }
    }

    /// <summary>Sets the tick without telling the category.</summary>
    internal void Select(bool value) => Set(ref _isSelected, value, nameof(IsSelected));

    /// <summary>What happened to it, once it was cleaned.</summary>
    public string Outcome
    {
        get => _outcome;
        internal set => Set(ref _outcome, value);
    }
}

public sealed class CleanupItem : ObservableObject
{
    private readonly Action<bool?> _changed;
    private bool _isOpen;
    private bool _isWorking;
    private string _outcome = string.Empty;

    public CleanupItem(CleanupCategoryScan scan, int group, IReadOnlyList<CleanupPartItem> parts, Action<bool?> changed)
    {
        Scan = scan;
        Group = group;
        Parts = parts;
        _changed = changed;
        ToggleCommand = new RelayCommand(() => IsOpen = !IsOpen);
    }

    public CleanupCategoryScan Scan { get; }

    public int Group { get; }

    /// <summary>The colour of its blocks in the drawing.</summary>
    public string Color => StageState.ColorOf(Group);

    public IReadOnlyList<CleanupPartItem> Parts { get; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string Size { get; init; }
    public required string Count { get; init; }
    public required string OpenHint { get; init; }

    public RelayCommand ToggleCommand { get; }

    public bool HasFiles => Scan.FileCount > 0;

    public long SelectedBytes => Parts.Where(part => part.IsSelected).Sum(part => part.SizeBytes);

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public bool IsSelected
    {
        get => Parts.Any(part => part.IsSelected);
        set => Mark = value;
    }

    /// <summary>Null while only some of the parts are ticked.</summary>
    public bool? Mark
    {
        get => Parts.Count > 0 && Parts.All(part => part.IsSelected) ? true : IsSelected ? null : false;
        set
        {
            foreach (var part in Parts)
            {
                part.Select(value == true);
            }

            RaiseSelection(value == true);
        }
    }

    /// <summary>Its files are being deleted right now.</summary>
    public bool IsWorking
    {
        get => _isWorking;
        internal set => Set(ref _isWorking, value);
    }

    public string Outcome
    {
        get => _outcome;
        internal set => Set(ref _outcome, value);
    }

    /// <param name="whole">What the user chose for everything in it, or null if only a part changed.</param>
    internal void RaiseSelection(bool? whole = null)
    {
        Raise(nameof(IsSelected));
        Raise(nameof(Mark));
        _changed(whole);
    }
}

public sealed class CleanerViewModel : PageViewModel
{
    /// <summary>More rows than this tell nobody anything; the rest shares one.</summary>
    private const int MostParts = 12;
    private const int MostBlocks = 84;
    private const int KeptLists = 10;
    private const string Rest = "*";
    private const string Whole = "";

    /// <summary>What the user ticked or unticked by hand, by category and part.</summary>
    private readonly Dictionary<(CleanupCategoryKind, string), bool> _choices = [];
    private bool _isScanning;
    private bool _isCleaning;
    private bool _isDone;
    private long _reclaimed;
    private string _working = string.Empty;
    private string _result = string.Empty;
    private string _memoryResult = string.Empty;
    private string? _list;
    private double _percent;

    public CleanerViewModel(Shell shell) : base(shell, "Cleaner", "Broom24")
    {
        ScanCommand = Command(ScanAsync);
        CleanCommand = Command(CleanAsync);
        MainCommand = Command(() => _isDone || !HasFiles ? ScanAsync() : CleanAsync());
        RelieveMemoryCommand = Command(RelieveMemoryAsync);
        OpenListCommand = new RelayCommand(() =>
        {
            if (_list is not null)
            {
                Services.Shell.Open(_list);
            }
        });
    }

    public AsyncCommand ScanCommand { get; }

    public AsyncCommand CleanCommand { get; }

    public override AsyncCommand MainCommand { get; }

    public AsyncCommand RelieveMemoryCommand { get; }

    /// <summary>Every file that was deleted or left alone, in a text file on this computer.</summary>
    public RelayCommand OpenListCommand { get; }

    public ObservableCollection<CleanupItem> Items { get; } = new();

    public override StageScene Scene => StageScene.Cleaner;

    public override string Heading => _isCleaning ? T.Format("Cleaner.Heading.Cleaning", Formatting.Bytes(_reclaimed))
        : _isDone ? T.Format("Cleaner.Heading.Done", Formatting.Bytes(_reclaimed))
        : !HasItems ? T["Cleaner.Heading.Scanning"]
        : HasFiles ? T.Format("Cleaner.Heading.Ready", Formatting.Bytes(SelectedBytes))
        : T["Cleaner.Heading.Clean"];

    public override string Lead => _isCleaning ? _working
        : _isDone ? Result
        : !HasItems ? T["Cleaner.Lead.Scanning"]
        : T[HasFiles ? "Cleaner.Lead.Ready" : "Cleaner.Lead.Clean"];

    public override string MainText => T[_isDone || !HasFiles ? "Cleaner.Scan" : "Cleaner.Clean"];

    public override bool CanRunMain => !IsBusy && (_isDone || !HasFiles || CanClean);

    public bool IsBusy => _isScanning || _isCleaning;

    public bool IsCleaning => _isCleaning;

    public bool CanChoose => !IsBusy && !_isDone;

    public double Percent
    {
        get => _percent;
        private set => Set(ref _percent, value);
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

    public bool HasList => _list is not null && _isDone;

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

    private bool HasFiles => Items.Any(item => item.HasFiles);

    private long SelectedBytes => Items.Sum(item => item.SelectedBytes);

    /// <summary>What a press on the button would free without any further choice.</summary>
    public long ReclaimableBytes => _isDone ? 0 : SelectedBytes;

    public bool CanClean => Items.Any(item => item.IsSelected) && CanChoose;

    public override Task ActivateAsync() => (Items.Count == 0 || _isDone) && !IsBusy ? ScanAsync() : Task.CompletedTask;

    public override void OnLanguageChanged()
    {
        if (!_isCleaning)
        {
            // What was cleaned has been said already; the rows are written anew.
            _isDone = false;
            Result = string.Empty;
            Show(Items.Select(item => item.Scan).ToArray());
        }

        MemoryResult = string.Empty;
        base.OnLanguageChanged();
    }

    private async Task ScanAsync()
    {
        if (IsBusy)
        {
            return;
        }

        _isScanning = true;
        RaiseState();
        try
        {
            var scans = await Services.Cleanup.ScanAsync();
            _isDone = false;
            Result = string.Empty;
            // The one tick that destroys something the user may want back is never set for them.
            Forget(CleanupCategoryKind.RecycleBin);
            Show(scans);
        }
        finally
        {
            _isScanning = false;
            RaiseState();
        }
    }

    private void Show(IReadOnlyList<CleanupCategoryScan> scans)
    {
        var open = Items.Where(item => item.IsOpen).Select(item => item.Scan.Kind).ToHashSet();
        // Empty ones at the end; they are only there to say that they were looked at.
        Replace(Items, scans.OrderBy(scan => scan.FileCount == 0).Select((scan, index) => Create(scan, index, open.Contains(scan.Kind))).ToArray());
        ShowBlocks();
    }

    private CleanupItem Create(CleanupCategoryScan scan, int group, bool open)
    {
        CleanupItem? item = null;
        var shown = scan.Parts.Count <= MostParts + 1 ? scan.Parts : scan.Parts.Take(MostParts);
        var rest = scan.Parts.Skip(shown.Count()).ToArray();
        var parts = shown.Select(part => CreatePart(scan, [part], part.Id)).ToList();
        if (rest.Length > 0)
        {
            parts.Add(CreatePart(scan, rest, Rest));
        }

        item = new CleanupItem(scan, group, parts, whole =>
        {
            if (whole is { } choice)
            {
                // Also counts for whatever a later scan finds there.
                Forget(scan.Kind);
                _choices[(scan.Kind, Whole)] = choice;
            }

            OnSelectionChanged();
        })
        {
            Title = T[$"Cleaner.{scan.Kind}.Title"],
            Description = T[$"Cleaner.{scan.Kind}.Body"],
            Size = scan.FileCount == 0 ? T["Cleaner.Empty"] : Formatting.Bytes(scan.SizeBytes),
            Count = scan.FileCount == 0 ? string.Empty : T.Format("Cleaner.Files", scan.FileCount),
            OpenHint = T.Format("Cleaner.ShowFiles", T[$"Cleaner.{scan.Kind}.Title"]),
            IsOpen = open && scan.FileCount > 0
        };
        return item;

        CleanupPartItem CreatePart(CleanupCategoryScan of, IReadOnlyList<CleanupPart> sources, string id)
        {
            var source = sources[0];
            var isRest = sources.Count > 1;
            var largest = isRest ? null : source.Files.MaxBy(file => file.SizeBytes);
            CleanupPartItem? row = null;
            row = new CleanupPartItem
            {
                Id = id,
                Parts = sources,
                Name = isRest ? T.Format("Cleaner.Part.Rest", sources.Count) : source.Name ?? T[source.LabelKey!],
                Place = isRest ? string.Join(", ", sources.Take(3).Select(part => part.Name ?? T[part.LabelKey!])) + "…"
                    : source.Folder == CleanupService.RecycleBinAddress ? T["Cleaner.Part.Bin.Place"] : source.Folder,
                Size = Formatting.Bytes(sources.Sum(part => part.SizeBytes)),
                Count = T.Format("Cleaner.Files", sources.Sum(part => part.FileCount)),
                Largest = largest is null ? string.Empty
                    : T.Format(source.Files.Count > 1 ? "Cleaner.Largest" : "Cleaner.Only", Path.GetFileName(largest.Path), Formatting.Bytes(largest.SizeBytes)),
                OpenCommand = new RelayCommand(() => OpenFolder(isRest ? Path.GetDirectoryName(source.Folder) ?? source.Folder : source.Folder)),
                Changed = () =>
                {
                    _choices[(of.Kind, id)] = row!.IsSelected;
                    item?.RaiseSelection();
                }
            };
            row.Select(_choices.TryGetValue((of.Kind, id), out var choice) || _choices.TryGetValue((of.Kind, Whole), out choice)
                ? choice
                : of.Kind != CleanupCategoryKind.RecycleBin);
            return row;
        }
    }

    private void OpenFolder(string folder)
    {
        if (folder == CleanupService.RecycleBinAddress || Directory.Exists(folder))
        {
            Services.Shell.Open(folder);
        }
        else
        {
            Shell.Toasts.Info(T["Cleaner.FolderGone"]);
        }
    }

    private void Forget(CleanupCategoryKind kind)
    {
        foreach (var key in _choices.Keys.Where(key => key.Item1 == kind).ToArray())
        {
            _choices.Remove(key);
        }
    }

    private void OnSelectionChanged()
    {
        ShowBlocks();
        RaiseState();
    }

    /// <summary>Piles up the blocks on the drive: one for every few megabytes, and at least one for each kind.</summary>
    private void ShowBlocks()
    {
        var total = Items.Sum(item => item.Scan.SizeBytes);
        var most = Math.Clamp(total / (10d * 1024 * 1024), 8, MostBlocks);
        var blocks = new List<StageBlock>();
        foreach (var item in Items.Where(item => item.Scan.SizeBytes > 0))
        {
            var count = Math.Max(1, (int)Math.Round(most * item.Scan.SizeBytes / total));
            var selected = item.SelectedBytes == 0 ? 0 : Math.Clamp((int)Math.Round((double)count * item.SelectedBytes / item.Scan.SizeBytes), 1, count);
            blocks.AddRange(Enumerable.Range(0, count).Select(i => new StageBlock(item.Group, i < selected)));
        }

        Shell.Stage.Blocks = blocks;
    }

    private void RaiseState()
    {
        Raise(nameof(IsBusy));
        Raise(nameof(IsCleaning));
        Raise(nameof(CanChoose));
        Raise(nameof(CanClean));
        Raise(nameof(HasItems));
        Raise(nameof(HasList));
        RaiseHeader();
    }

    private async Task CleanAsync()
    {
        var chosen = Items.Where(item => item.IsSelected).ToArray();
        if (!CanChoose || chosen.Length == 0 ||
            !await Shell.Dialog.ConfirmAsync(T["Cleaner.ConfirmTitle"],
                T.Format("Cleaner.ConfirmMessage", Formatting.Bytes(SelectedBytes)) +
                    "\n\n" + string.Join("\n", chosen.Select(item => $"• {item.Title}, {Formatting.Bytes(item.SelectedBytes)}")),
                T["Cleaner.Clean"], isDanger: true))
        {
            return;
        }

        var selected = chosen.Select(item => item.Scan with
        {
            Parts = item.Parts.Where(part => part.IsSelected).SelectMany(part => part.Parts).ToArray()
        }).ToArray();
        var total = Math.Max(1, selected.Sum(scan => scan.SizeBytes));
        var blocks = Shell.Stage.Blocks.Count(block => block.IsSelected);
        (_isCleaning, _reclaimed, _working, Percent) = (true, 0, string.Empty, 0);
        RaiseState();
        try
        {
            // The drawing follows the files: a block goes when that much has really been dealt with.
            var progress = new Progress<CleanupProgress>(step =>
            {
                if (!_isCleaning)
                {
                    return;
                }

                _reclaimed = step.ReclaimedBytes;
                Percent = 100d * step.DoneBytes / total;
                Shell.Stage.Cleared = (int)(blocks * step.DoneBytes / total);
                foreach (var item in Items)
                {
                    item.IsWorking = item.Scan.Kind == step.Kind;
                    if (item.IsWorking)
                    {
                        _working = $"{item.Title}: {item.Parts.FirstOrDefault(part => part.Parts.Any(source => source.Id == step.PartId))?.Name}";
                    }
                }

                RaiseHeader();
            });
            var result = await Services.Cleanup.CleanAsync(selected, progress);
            _reclaimed = result.ReclaimedBytes;
            Percent = 100;
            Shell.Stage.Cleared = blocks;
            Tell(result);
            _list = await WriteListAsync(result);
            _isDone = true;
            Shell.Toasts.Success(T.Format("Cleaner.Heading.Done", Formatting.Bytes(result.ReclaimedBytes)));
        }
        finally
        {
            _isCleaning = false;
            foreach (var item in Items)
            {
                item.IsWorking = false;
            }

            RaiseState();
        }
    }

    private void Tell(CleanupResult result)
    {
        Result = result.SkippedFiles == 0 ? T.Format("Cleaner.ResultAll", result.DeletedFiles)
            : T.Format("Cleaner.Result", result.DeletedFiles, result.SkippedFiles);
        foreach (var item in Items)
        {
            var mine = result.Parts.Where(part => part.Kind == item.Scan.Kind).ToDictionary(part => part.PartId, StringComparer.OrdinalIgnoreCase);
            foreach (var row in item.Parts)
            {
                row.Outcome = Words(row.Parts.Select(part => mine.GetValueOrDefault(part.Id)).OfType<CleanupPartResult>().ToArray());
            }

            item.Outcome = Words(mine.Values.ToArray());
        }
    }

    private string Words(IReadOnlyCollection<CleanupPartResult> results)
    {
        if (results.Count == 0)
        {
            return T["Cleaner.Outcome.Left"];
        }

        var text = T.Format("Cleaner.Outcome.Deleted", Formatting.Bytes(results.Sum(result => result.ReclaimedBytes)));
        var skipped = results.SelectMany(result => result.Skipped).GroupBy(file => file.Reason).OrderByDescending(group => group.Count());
        return string.Join(". ", skipped.Select(group => T.Format("Cleaner.Outcome." + group.Key, group.Count())).Prepend(text));
    }

    /// <returns>The path of the list, or null when it could not be written.</returns>
    private async Task<string?> WriteListAsync(CleanupResult result)
    {
        var text = new StringBuilder().AppendLine(T.Format("Cleaner.List.Title", DateTime.Now.ToString("d MMMM yyyy HH:mm", Culture), Formatting.Bytes(result.ReclaimedBytes)));
        foreach (var part in result.Parts.Where(part => part.DeletedFiles > 0))
        {
            text.AppendLine().AppendLine($"{T[$"Cleaner.{part.Kind}.Title"]} ({T.Format("Cleaner.Files", part.DeletedFiles)}, {Formatting.Bytes(part.ReclaimedBytes)})");
            foreach (var path in part.Deleted)
            {
                text.Append("  ").AppendLine(path);
            }
        }

        if (result.SkippedFiles > 0)
        {
            text.AppendLine().AppendLine(T["Cleaner.List.Skipped"]);
            foreach (var (path, reason) in result.Parts.SelectMany(part => part.Skipped))
            {
                text.Append("  ").Append(path).Append("  ").AppendLine(T["Cleaner.Reason." + reason]);
            }
        }

        try
        {
            var folder = Path.Combine(Services.DataDirectory, "cleaned");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
            await File.WriteAllTextAsync(file, text.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            foreach (var old in Directory.GetFiles(folder, "*.txt").OrderDescending(StringComparer.Ordinal).Skip(KeptLists))
            {
                File.Delete(old);
            }

            return file;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The files are gone either way, and the page says how many.
            return null;
        }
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

using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed class ProgramItem(OpenProgram program, string memory, string note, Action changed) : ObservableObject
{
    private bool _isSelected;

    public OpenProgram Program { get; } = program;
    public string Title => Program.Title;
    public string Memory { get; } = memory;

    /// <summary>Says when a program can only be ended by force.</summary>
    public string Note { get; } = note;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                changed();
            }
        }
    }
}

/// <summary>Closes the programs the user picks before a game, and opens them again afterwards. Nothing is picked beforehand.</summary>
public sealed class PrepareViewModel : GameSection
{
    /// <summary>Smaller ones are not worth a line.</summary>
    private const long WorthListing = 40L << 20;
    private readonly List<OpenProgram> _closed = new();
    private bool _isLoaded;

    public PrepareViewModel(Shell shell) : base(shell, "Prepare", "AppsList24")
    {
        RefreshCommand = Command(ListAsync);
        CloseCommand = Command(CloseAsync);
        ReopenCommand = Command(ReopenAsync);
    }

    public AsyncCommand RefreshCommand { get; }

    public AsyncCommand CloseCommand { get; }

    public AsyncCommand ReopenCommand { get; }

    public ObservableCollection<ProgramItem> Items { get; } = new();

    public bool IsLoading => !_isLoaded;

    public bool IsEmpty => _isLoaded && Items.Count == 0;

    public bool CanClose => Items.Any(item => item.IsSelected);

    public string CloseText => T.Format("Game.Prepare.Close", Items.Count(item => item.IsSelected),
        Formatting.Bytes(Items.Where(item => item.IsSelected).Sum(item => item.Program.MemoryBytes)));

    public bool CanReopen => _closed.Count > 0;

    public string ReopenText => T.Format("Game.Prepare.Reopen", _closed.Count);

    public override Task ActivateAsync() => ListAsync();

    public override void OnLanguageChanged()
    {
        Show(Items.Select(item => item.Program).ToArray());
        base.OnLanguageChanged();
    }

    private async Task ListAsync()
    {
        var programs = (await Services.Programs.ListAsync()).Where(program => program.HasWindow || program.MemoryBytes >= WorthListing)
            // What can be closed politely comes first; the service already sorted by memory.
            .OrderByDescending(program => program.HasWindow).ToArray();
        _isLoaded = true;
        Show(programs);
    }

    private void Show(IReadOnlyList<OpenProgram> programs)
    {
        var selected = Items.Where(item => item.IsSelected).Select(item => item.Program.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Replace(Items, programs.Select(program => new ProgramItem(
            program,
            Formatting.Bytes(program.MemoryBytes),
            program.HasWindow ? string.Empty : T["Game.Prepare.NoWindow"],
            OnSelectionChanged) { IsSelected = selected.Contains(program.Path) }));
        OnSelectionChanged();
        Raise(nameof(IsLoading));
        Raise(nameof(IsEmpty));
    }

    private void OnSelectionChanged()
    {
        Raise(nameof(CanClose));
        Raise(nameof(CloseText));
    }

    private async Task CloseAsync()
    {
        var chosen = Items.Where(item => item.IsSelected).Select(item => item.Program).ToArray();
        if (chosen.Length == 0)
        {
            return;
        }

        static string Names(IEnumerable<OpenProgram> programs) => string.Join('\n', programs.Select(program => "• " + program.Title));
        var parts = new List<string>();
        if (chosen.Any(program => program.HasWindow))
        {
            parts.Add(T.Format("Game.Prepare.ConfirmAsk", Names(chosen.Where(program => program.HasWindow))));
        }

        if (chosen.Any(program => !program.HasWindow))
        {
            parts.Add(T.Format("Game.Prepare.ConfirmEnd", Names(chosen.Where(program => !program.HasWindow))));
        }

        if (!await Shell.Dialog.ConfirmAsync(T["Game.Prepare.ConfirmTitle"], string.Join("\n\n", parts), T["Game.Prepare.ConfirmAccept"],
                isDanger: chosen.Any(program => !program.HasWindow)))
        {
            return;
        }

        var outcomes = await Services.Programs.CloseAsync(chosen);
        string[] With(CloseOutcome outcome) => outcomes.Where(pair => pair.Value == outcome).Select(pair => pair.Key.Title).ToArray();
        _closed.AddRange(outcomes.Where(pair => pair.Value == CloseOutcome.Closed).Select(pair => pair.Key));

        if (With(CloseOutcome.Closed) is { Length: > 0 } closed)
        {
            Shell.Toasts.Success(T.Format("Game.Prepare.Closed", string.Join(", ", closed)));
        }

        if (With(CloseOutcome.InBackground) is { Length: > 0 } background)
        {
            Shell.Toasts.Info(T.Format("Game.Prepare.InBackground", string.Join(", ", background)));
        }

        if (With(CloseOutcome.StillOpen) is { Length: > 0 } open)
        {
            Shell.Toasts.Info(T.Format("Game.Prepare.StillOpen", string.Join(", ", open)));
        }

        if (With(CloseOutcome.Refused) is { Length: > 0 } refused)
        {
            Shell.Toasts.Error(T.Format("Game.Prepare.Refused", string.Join(", ", refused)));
        }

        foreach (var item in Items)
        {
            item.IsSelected = false;
        }

        RaiseReopen();
        await ListAsync();
    }

    private async Task ReopenAsync()
    {
        foreach (var program in _closed.DistinctBy(program => program.Path, StringComparer.OrdinalIgnoreCase).ToArray())
        {
            try
            {
                Services.Shell.Open(program.Path);
            }
            catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                Shell.Toasts.Error($"{program.Title}: {exception.Message}");
            }
        }

        _closed.Clear();
        RaiseReopen();
        await ListAsync();
    }

    private void RaiseReopen()
    {
        Raise(nameof(CanReopen));
        Raise(nameof(ReopenText));
    }
}

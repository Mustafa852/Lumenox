using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>One line of a package: what would change, before anything does.</summary>
public sealed class PackageLine : ObservableObject
{
    private readonly Action _changed;
    private bool _isSelected;

    public PackageLine(TweakDefinition definition, bool isActive, bool isSelected, Action changed)
    {
        Definition = definition;
        IsActive = isActive;
        _isSelected = isSelected && !isActive;
        _changed = changed;
    }

    public TweakDefinition Definition { get; }
    public string Icon => Definition.Icon;
    public required string Title { get; init; }
    public required string Description { get; init; }

    /// <summary>The exact values, as the history shows them afterwards. Empty when nothing would be written.</summary>
    public required IReadOnlyList<ChangeDetail> Details { get; init; }

    public bool IsActive { get; }
    public bool CanSelect => !IsActive;
    public bool NeedsAdministrator => Definition.RequiresAdministrator;
    public bool NeedsRestart => Definition.NeedsRestart;
    public bool NeedsSignOut => Definition.NeedsSignOut;
    public required TweakNotes Notes { get; init; }
    public bool DeletesData => Definition.DeletesData;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (CanSelect && Set(ref _isSelected, value))
            {
                _changed();
            }
        }
    }
}

public sealed class PackageCard(PackageKind kind, string icon, string title, string body, AsyncCommand undo) : ObservableObject
{
    private bool _isSelected;
    private string _applied = string.Empty;

    public PackageKind Kind { get; } = kind;
    public string Icon { get; } = icon;
    public string Title { get; } = title;
    public string Body { get; } = body;
    public AsyncCommand UndoCommand { get; } = undo;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>When it was applied. Empty when nothing of it is in place.</summary>
    public string Applied
    {
        get => _applied;
        set => Set(ref _applied, value);
    }
}

/// <summary>Three ready-made selections. Everything is listed first and can be left out line by line.</summary>
public sealed class PackagesViewModel : GameSection
{
    private PackageKind _selected = PackageKind.Game;
    private bool _userChose;

    public PackagesViewModel(Shell shell) : base(shell, "Packages", "Box24")
    {
        SelectCommand = new RelayCommand(parameter =>
        {
            if (parameter is PackageCard card)
            {
                Select(card.Kind);
            }
        });
        ApplyCommand = Command(ApplyAsync);
        OpenAppsCommand = new RelayCommand(() => Services.Shell.Open("ms-settings:appsfeatures"));
    }

    public RelayCommand SelectCommand { get; }

    public AsyncCommand ApplyCommand { get; }

    public RelayCommand OpenAppsCommand { get; }

    public ObservableCollection<PackageCard> Cards { get; } = new();

    public ObservableCollection<PackageLine> Lines { get; } = new();

    public bool CanApply => Lines.Any(line => line.IsSelected);

    public string ApplyText => T.Format("Game.Packages.Apply", Lines.Count(line => line.IsSelected));

    /// <summary>Where Windows has no Copilot switch, Copilot is an app that is removed like any other.</summary>
    public bool ShowsCopilotNote => _selected == PackageKind.Privacy && Services.Tweaks.Available.All(tweak => tweak.Id != "copilot-button-off");

    /// <summary>The parts the advice and the ticks are based on.</summary>
    public string Basis => Shell.Computer.KnownFacts is { } facts ? TweakNotes.Basis(facts, T) : T["Advice.Reading"];

    public override async Task ActivateAsync()
    {
        Services.Tweaks.Refresh();
        BuildCards();
        Select(_selected);
        if (Shell.Computer.KnownFacts is null)
        {
            await Shell.Computer.GetFactsAsync(false);
            Select(_selected);
        }
    }

    public override void OnLanguageChanged()
    {
        BuildCards();
        Select(_selected);
        base.OnLanguageChanged();
    }

    public void Select(PackageKind kind)
    {
        // Coming back to the page must not undo what the user ticked.
        _userChose &= kind == _selected;
        var chosen = _userChose ? Lines.Where(line => line.CanSelect).ToDictionary(line => line.Definition.Id, line => line.IsSelected) : new();
        _selected = kind;
        foreach (var card in Cards)
        {
            card.IsSelected = card.Kind == kind;
        }

        Replace(Lines, TweakPackages.Items(kind)
            .Select(item => (Item: item, Tweak: Services.Tweaks.Available.FirstOrDefault(tweak => tweak.Id == item.TweakId)))
            .Where(pair => pair.Tweak is not null)
            .Select(pair => new PackageLine(pair.Tweak!, Services.Tweaks.IsActive(pair.Tweak!),
                chosen.TryGetValue(pair.Item.TweakId, out var selected) ? selected : Suggests(pair.Item), () =>
                {
                    _userChose = true;
                    OnSelectionChanged();
                })
            {
                Notes = TweakNotes.For(pair.Tweak!, T, Shell.Computer.KnownFacts, Write),
                Title = T[$"Tweak.{pair.Tweak!.Id}.Title"],
                Description = T[$"Tweak.{pair.Tweak.Id}.Body"],
                Details = Services.Tweaks.IsActive(pair.Tweak) ? []
                    : Services.Tweaks.Preview(pair.Tweak).Select(Shell.History.Detail).ToArray()
            }));
        OnSelectionChanged();
        Raise(nameof(ShowsCopilotNote));
        Raise(nameof(Basis));
    }

    /// <summary>This computer decides; without an opinion the package does. What deletes data is never ticked for the user.</summary>
    private bool Suggests(PackageItem item) =>
        TweakCatalog.Find(item.TweakId) is not { DeletesData: true }
        && (Shell.Computer.KnownFacts is { } facts ? TweakAdvice.For(item.TweakId, facts)?.Fit : null) switch
        {
            TweakFit.Recommended => true,
            TweakFit.NotRecommended => false,
            _ => item.Preselected
        };

    private void OnSelectionChanged()
    {
        Raise(nameof(CanApply));
        Raise(nameof(ApplyText));
    }

    private void BuildCards()
    {
        Replace(Cards, Enum.GetValues<PackageKind>().Select(kind => new PackageCard(
            kind,
            kind switch { PackageKind.Balanced => "Options24", PackageKind.Game => "Games24", _ => "ShieldCheckmark24" },
            T[$"Game.Package.{kind}.Title"],
            T[$"Game.Package.{kind}.Body"],
            Command(() => UndoAsync(kind)))
        {
            Applied = Services.Tweaks.FindApplied(kind.ToString()) is { } applied
                ? T.Format("Game.Packages.Applied", Shell.History.Moment(applied.Time)) : string.Empty
        }));
    }

    private async Task ApplyAsync()
    {
        var chosen = Lines.Where(line => line.IsSelected).ToList();
        if (chosen.Count == 0)
        {
            return;
        }

        var name = T[$"Game.Package.{_selected}.Title"];
        var package = _selected.ToString();
        var administrator = chosen.Any(line => line.NeedsAdministrator);
        var message = T.Format("Game.Packages.Confirm", name, string.Join('\n', chosen.Select(line => "• " + line.Title
            + (line.Notes.SideEffect.Length > 0 ? $"\n   {line.Notes.SideEffect}" : string.Empty))));
        if (administrator)
        {
            message += "\n\n" + T["Game.Packages.ConfirmAdministrator"];
        }

        if (chosen.Any(line => line.DeletesData))
        {
            message += "\n\n" + T["Game.Packages.ConfirmDeletes"];
        }

        // Losing data is always asked about, even by users who switched the other questions off.
        if (!(chosen.Any(line => line.DeletesData)
                ? await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], message, isDanger: true)
                : await ConfirmChangeAsync(message)))
        {
            return;
        }

        var foreign = (await Services.Tweaks.FindForeignChangesAsync()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var line in chosen.Where(line => foreign.Contains(line.Definition.Id)).ToArray())
        {
            if (!await Shell.History.ConfirmForeignAsync(line.Definition.Id))
            {
                chosen.Remove(line);
            }
        }

        if (chosen.Count == 0)
        {
            return;
        }

        var restorePoint = chosen.Any(line => line.NeedsAdministrator) && Services.Settings.Current.CreateRestorePoint;
        if (restorePoint)
        {
            Shell.Toasts.Info(T["Tweaks.RestorePointWait"]);
        }

        try
        {
            var outcome = await Services.Tweaks.ApplyAsync(package, chosen.Select(line => line.Definition.Id).ToArray(), restorePoint);
            if (outcome.Failures.Count > 0)
            {
                Shell.Toasts.Error(string.Join('\n',
                    outcome.Failures.Select(failure => $"{Shell.History.TitleOf(failure.TweakId)}: {failure.Message}")));
            }

            if (outcome.Applied is { } applied)
            {
                var done = T.Format("Game.Packages.Done", name, applied.EntryIds.Count);
                if (chosen.Any(line => line.NeedsRestart))
                {
                    done += " " + T["Tweaks.RestartNeeded"];
                }
                else if (chosen.Any(line => line.NeedsSignOut))
                {
                    done += " " + T["Tweaks.SignOutNeeded"];
                }

                Shell.Toasts.Success(done, T["Common.Undo"], Command(() => UndoAsync(applied)));
            }
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }

        await ActivateAsync();
    }

    private Task UndoAsync(PackageKind kind) =>
        Services.Tweaks.FindApplied(kind.ToString()) is { } applied ? UndoAsync(applied) : Task.CompletedTask;

    private async Task UndoAsync(AppliedPackage applied)
    {
        // The message that offers this may outlive the package.
        var left = Services.Tweaks.History.Where(record => record.Entry.IsLive && applied.EntryIds.Contains(record.Entry.Id))
            .Select(record => record.Entry.TweakId).ToArray();
        if (left.Length == 0)
        {
            Shell.Toasts.Info(T["History.AlreadyUndone"]);
            return;
        }

        var foreign = (await Services.Tweaks.FindForeignChangesAsync()).Intersect(left, StringComparer.OrdinalIgnoreCase).ToArray();
        if (foreign.Length > 0 && !await Shell.Dialog.ConfirmAsync(T["History.ForeignTitle"],
                T.Format("History.ForeignMany", string.Join('\n', foreign.Select(id => "• " + Shell.History.TitleOf(id)))), T["History.Overwrite"]))
        {
            return;
        }

        try
        {
            await Services.Tweaks.UndoAsync(applied);
            Shell.Toasts.Success(T.Format("Game.Packages.Undone", T[$"Game.Package.{applied.Package}.Title"]));
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }

        await Shell.ActivateCurrentAsync();
    }
}

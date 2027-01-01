using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

public sealed class TweakItem : ObservableObject
{
    private readonly Func<TweakItem, bool, Task> _change;
    private bool _isOn;
    private bool _hasBackup;
    private TweakNotes? _notes;

    public TweakItem(TweakDefinition definition, Func<TweakItem, bool, Task> change)
    {
        Definition = definition;
        _change = change;
    }

    public TweakDefinition Definition { get; }
    public string Icon => Definition.Icon;
    public required string Title { get; init; }
    public required string Description { get; init; }
    public bool NeedsSignOut => Definition.NeedsSignOut;
    public bool NeedsRestart => Definition.NeedsRestart;
    public bool NeedsAdministrator => Definition.RequiresAdministrator;

    /// <summary>Side effect and advice; the advice follows once the hardware has been read.</summary>
    public TweakNotes? Notes
    {
        get => _notes;
        set => Set(ref _notes, value);
    }

    public bool HasBackup
    {
        get => _hasBackup;
        private set => Set(ref _hasBackup, value);
    }

    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (Set(ref _isOn, value))
            {
                _ = _change(this, value);
            }
        }
    }

    /// <summary>Shows the real state of the system, without applying anything.</summary>
    public void Reflect(bool isOn, bool hasBackup)
    {
        _isOn = isOn;
        HasBackup = hasBackup;
        Raise(nameof(IsOn));
    }
}

public sealed record TweakSection(string Title, IReadOnlyList<TweakItem> Items);

public sealed record PowerPlanItem(string Id, string Name, bool IsActive, AsyncCommand ActivateCommand)
{
    public bool CanActivate => !IsActive;
}

public sealed class TweaksViewModel : PageViewModel
{
    private readonly List<TweakItem> _all = new();
    private string _search = string.Empty;

    public TweaksViewModel(Shell shell) : base(shell, "Tweaks", "Options24")
    {
        RestoreAllCommand = Command(Shell.History.RestoreAllAsync);
        HighPerformanceCommand = Command(() => ActivateWellKnownAsync(WellKnownPowerPlan.HighPerformance, "Power.ConfirmHigh"));
        UltimateCommand = Command(() => ActivateWellKnownAsync(WellKnownPowerPlan.UltimatePerformance, "Power.ConfirmUltimate"));
    }

    public AsyncCommand RestoreAllCommand { get; }

    public AsyncCommand HighPerformanceCommand { get; }

    public AsyncCommand UltimateCommand { get; }

    public ObservableCollection<TweakSection> Sections { get; } = new();

    public ObservableCollection<PowerPlanItem> PowerPlans { get; } = new();

    public bool HasAnyBackup => Services.Tweaks.HasAnyBackup;

    public string Search
    {
        get => _search;
        set
        {
            if (Set(ref _search, value ?? string.Empty))
            {
                BuildSections();
            }
        }
    }

    public override async Task ActivateAsync()
    {
        if (_all.Count == 0)
        {
            Build();
        }

        Services.Tweaks.Refresh();
        ReflectState();
        BuildSections();
        await LoadPowerPlansAsync();
        if (Shell.Computer.KnownFacts is null)
        {
            // Takes a few seconds, and the page is usable without it.
            await Shell.Computer.GetFactsAsync(false);
        }

        WriteNotes();
    }

    private void WriteNotes()
    {
        foreach (var item in _all)
        {
            item.Notes = TweakNotes.For(item.Definition, T, Shell.Computer.KnownFacts, Write);
        }
    }

    public override void OnLanguageChanged()
    {
        _all.Clear();
        Build();
        ReflectState();
        BuildSections();
        base.OnLanguageChanged();
    }

    private void Build()
    {
        _all.Clear();
        _all.AddRange(Services.Tweaks.Available.Select(definition => new TweakItem(definition, ChangeAsync)
        {
            Title = T[$"Tweak.{definition.Id}.Title"],
            Description = T[$"Tweak.{definition.Id}.Body"]
        }));
        WriteNotes();
        BuildSections();
    }

    private void BuildSections()
    {
        // A search looks through everything, and what was changed can always be changed back.
        var matching = Search.Trim().Length > 0
            ? _all.Where(item => SearchText.Score(Search, item.Title, item.Description) > 0)
            : _all.Where(item => ShowsAll || !item.Definition.IsExpert || item.IsOn || item.HasBackup);
        Replace(Sections, matching
            .GroupBy(item => item.Definition.Category)
            .OrderBy(group => group.Key)
            .Select(group => new TweakSection(T["Category." + group.Key], group.ToArray())));
        Raise(nameof(HiddenText));
    }

    protected override int HiddenCount => Search.Trim().Length > 0 ? 0 : _all.Count - Sections.Sum(section => section.Items.Count);

    public override void OnViewChanged()
    {
        BuildSections();
        base.OnViewChanged();
    }

    private void ReflectState()
    {
        foreach (var item in _all)
        {
            item.Reflect(Services.Tweaks.IsActive(item.Definition), Services.Tweaks.HasBackup(item.Definition.Id));
        }

        Raise(nameof(HasAnyBackup));
    }

    private async Task ChangeAsync(TweakItem item, bool enabled)
    {
        try
        {
            var id = item.Definition.Id;
            var confirmed = await Shell.History.IsForeignAsync(id)
                ? await Shell.History.ConfirmForeignAsync(id)
                : await ConfirmChangeAsync(T.Format(enabled ? "Tweaks.ConfirmOn" : "Tweaks.ConfirmOff", item.Title,
                    enabled && item.Notes is { SideEffect.Length: > 0 } notes ? $"{item.Description}\n\n{notes.SideEffect}" : item.Description));
            if (confirmed)
            {
                var restorePoint = item.NeedsAdministrator && Services.Settings.Current.CreateRestorePoint;
                if (restorePoint)
                {
                    Shell.Toasts.Info(T["Tweaks.RestorePointWait"]);
                }

                var change = await Services.Tweaks.SetAsync(id, enabled, restorePoint);
                var message = T.Format(enabled ? "Tweaks.Applied" : "Tweaks.Removed", item.Title);
                Shell.History.Announce(Shell.History.WithFollowUp(message, item.Definition), change);
            }
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }
        catch (Exception exception)
        {
            Shell.Toasts.Error(exception);
        }

        ReflectState();
    }

    private async Task LoadPowerPlansAsync()
    {
        var plans = await Services.Power.ListAsync();
        Replace(PowerPlans, plans.Select(plan => new PowerPlanItem(
            plan.Id, plan.Name, plan.IsActive, Command(() => ActivateAsync(plan)))));
    }

    private async Task ActivateAsync(PowerPlan plan)
    {
        if (!await ConfirmChangeAsync(T.Format("Power.Confirm", plan.Name)))
        {
            return;
        }

        Shell.History.Announce(T["Power.Activated"], await Services.Tweaks.ActivatePowerPlanAsync(plan.Id));
        await LoadPowerPlansAsync();
        Raise(nameof(HasAnyBackup));
    }

    private async Task ActivateWellKnownAsync(WellKnownPowerPlan plan, string confirmKey)
    {
        if (!await ConfirmChangeAsync(T[confirmKey]))
        {
            return;
        }

        Shell.History.Announce(T["Power.Activated"], await Services.Tweaks.ActivatePowerPlanAsync(plan));
        await LoadPowerPlansAsync();
        Raise(nameof(HasAnyBackup));
    }
}

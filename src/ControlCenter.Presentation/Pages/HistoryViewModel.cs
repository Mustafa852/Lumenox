using System.Collections.ObjectModel;
using System.Globalization;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>One registry value, shown exactly as it was written.</summary>
public sealed record ChangeDetail(string Text, string Path);

public sealed record HistoryItem(
    string TweakId,
    string Icon,
    string Title,
    string Change,
    string Time,
    string Note,
    bool IsMachineWide,
    bool IsUndone,
    bool CanUndo,
    IReadOnlyList<ChangeDetail> Details,
    AsyncCommand UndoCommand)
{
    public bool HasDetails => Details.Count > 0;
}

/// <summary>Everything Lumenox changed, newest first, with a way back for each line.</summary>
public sealed class HistoryViewModel : PageViewModel
{
    public HistoryViewModel(Shell shell) : base(shell, "History", "History24")
    {
        RestoreAllCommand = Command(RestoreAllAsync);
    }

    public AsyncCommand RestoreAllCommand { get; }

    public ObservableCollection<HistoryItem> Items { get; } = new();

    public bool HasAnyBackup => Services.Tweaks.HasAnyBackup;

    public bool IsEmpty => Items.Count == 0;

    protected override int HiddenCount => Items.Count(item => item.HasDetails);

    public override Task ActivateAsync()
    {
        Services.Tweaks.Refresh();
        Build();
        return Task.CompletedTask;
    }

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    public string TitleOf(string tweakId) =>
        tweakId == TweakCatalog.PowerPlanId ? T["Power.Title"]
        : tweakId == DnsServers.ChangeId ? T["Network.Dns.Title"]
        : TweakCatalog.Find(tweakId) is { } tweak ? T[$"Tweak.{tweak.Id}.Title"]
        : tweakId;

    /// <summary>A success message that can be taken back on the spot.</summary>
    public void Announce(string message, ChangeEntry? change)
    {
        if (change is null)
        {
            Shell.Toasts.Success(message);
        }
        else
        {
            Shell.Toasts.Success(message, T["Common.Undo"], Command(() => UndoAsync(change)));
        }
    }

    /// <summary>Asks before replacing a value that something other than Lumenox has written since.</summary>
    public async Task<bool> MayOverwriteAsync(string tweakId) =>
        !await IsForeignAsync(tweakId) || await ConfirmForeignAsync(tweakId);

    public Task<bool> ConfirmForeignAsync(string tweakId) =>
        Shell.Dialog.ConfirmAsync(T["History.ForeignTitle"], T.Format("History.ForeignOne", TitleOf(tweakId)), T["History.Overwrite"]);

    public async Task<bool> IsForeignAsync(string tweakId) =>
        (await Services.Tweaks.FindForeignChangesAsync()).Contains(tweakId, StringComparer.OrdinalIgnoreCase);

    public async Task UndoAsync(ChangeEntry change)
    {
        // The message may outlive the change, for example when the switch was used meanwhile.
        if (!Services.Tweaks.History.Any(record => record.Entry.Id == change.Id && record.CanUndo))
        {
            Shell.Toasts.Info(T["History.AlreadyUndone"]);
            return;
        }

        if (!await MayOverwriteAsync(change.TweakId))
        {
            return;
        }

        try
        {
            await Services.Tweaks.UndoAsync(change.Id);
            var message = T.Format("History.Undone", TitleOf(change.TweakId));
            Shell.Toasts.Success(WithFollowUp(message, TweakCatalog.Find(change.TweakId)));
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }

        await Shell.ActivateCurrentAsync();
    }

    /// <summary>Adds what the user still has to do for the change to take full effect.</summary>
    public string WithFollowUp(string message, TweakDefinition? tweak) => tweak switch
    {
        { NeedsRestart: true } => message + " " + T["Tweaks.RestartNeeded"],
        { NeedsSignOut: true } => message + " " + T["Tweaks.SignOutNeeded"],
        _ => message
    };

    public ChangeDetail Detail(ValuePreview value) => new(
        $"{Name(value.Name)}: {value.Now ?? T["History.Missing"]} → {value.Next ?? T["History.Missing"]}", value.Path);

    private string Name(string valueName) => valueName.Length == 0 ? T["History.DefaultValue"] : valueName;

    public async Task RestoreAllAsync()
    {
        if (!await Shell.Dialog.ConfirmAsync(T["Tweaks.RestoreAll"], T["Tweaks.RestoreAllMessage"]))
        {
            return;
        }

        var foreign = await Services.Tweaks.FindForeignChangesAsync();
        if (foreign.Count > 0 && await Shell.Dialog.ConfirmAsync(
                T["History.ForeignTitle"],
                T.Format("History.ForeignMany", string.Join('\n', foreign.Select(id => "• " + TitleOf(id)))),
                T["History.Overwrite"],
                cancelText: T["History.LeaveThem"]))
        {
            foreign = [];
        }

        var failures = await Services.Tweaks.RestoreAllAsync(foreign);
        if (failures.Count > 0)
        {
            Shell.Toasts.Error(string.Join('\n', failures.Select(failure => $"{TitleOf(failure.TweakId)}: {failure.Message}")));
        }
        else
        {
            Shell.Toasts.Success(T[foreign.Count == 0 ? "Tweaks.Restored" : "History.RestoredExcept"]);
        }

        await Shell.ActivateCurrentAsync();
    }

    private void Build()
    {
        Replace(Items, Services.Tweaks.History.Select(Create));
        Raise(nameof(IsEmpty));
        Raise(nameof(HasAnyBackup));
    }

    private HistoryItem Create(ChangeRecord record)
    {
        var entry = record.Entry;
        var root = record.IsMachineWide ? "HKLM" : "HKCU";
        return new HistoryItem(
            entry.TweakId,
            entry.TweakId == DnsServers.ChangeId ? "Globe24" : entry.Power is null ? TweakCatalog.Find(entry.TweakId)?.Icon ?? "Options24" : "Flash24",
            TitleOf(entry.TweakId),
            entry.Power is { } power
                ? $"{power.BeforeName ?? T["History.Unknown"]} → {power.AfterName ?? T["History.Unknown"]}"
                : entry.TweakId == DnsServers.ChangeId ? $"{Server(entry.Before)} → {Server(entry.After)}"
                : T[entry.Enabled ? "History.SwitchedOn" : "History.SwitchedOff"],
            entry.Time is { } time ? Moment(time) : T["History.OlderVersion"],
            entry.UndoneAt is { } undone ? T.Format("History.UndoneAt", Moment(undone))
                : !record.CanUndo ? T["History.NewerFirst"]
                : !entry.IsComplete ? T["History.Interrupted"]
                : string.Empty,
            record.IsMachineWide,
            !entry.IsLive,
            record.CanUndo,
            entry.Before.Select(before => Detail(before, entry, root)).ToArray(),
            Command(() => UndoAsync(entry)));
    }

    private string Server(IReadOnlyList<RegistryValueBackup> values) =>
        DnsServers.NameOf(values[0].ToData()?.Data as string) ?? T["Network.Dns.Automatic"];

    private ChangeDetail Detail(RegistryValueBackup before, ChangeEntry entry, string root)
    {
        var after = entry.After.FirstOrDefault(value => value.IsSameValue(before.KeyPath, before.ValueName));
        return new ChangeDetail(
            $"{Name(before.ValueName)}: {before.Display() ?? T["History.Missing"]} → {after?.Display() ?? T["History.Missing"]}",
            $@"{root}\{before.KeyPath}");
    }

    public string Moment(DateTimeOffset time)
    {
        var culture = Culture;
        var local = time.ToLocalTime();
        var clock = local.ToString("HH:mm", culture);
        return local.Date == DateTime.Today
            ? T.Format("History.Today", clock)
            : $"{local.ToString(local.Year == DateTime.Today.Year ? "d MMMM" : "d MMMM yyyy", culture)} {clock}";
    }
}

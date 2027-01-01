using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Localization;

namespace ControlCenter.Core.Tweaks;

/// <param name="CanUndo">Only the newest change of a setting can be undone; older ones follow in turn.</param>
public sealed record ChangeRecord(ChangeEntry Entry, bool IsMachineWide, bool CanUndo);

public sealed record RestoreFailure(string TweakId, string Message);

/// <summary>The user answered no to the Windows permission prompt. Nothing was changed.</summary>
public sealed class ElevationDeclinedException(string message) : OperationCanceledException(message);

/// <summary>Applies reversible settings. The original state is persisted before anything is written.</summary>
public sealed class TweakEngine
{
    private readonly IRegistryStore _registry;
    private readonly ITaskbarEffectService _taskbar;
    private readonly IPowerPlanService _power;
    private readonly IShellNotifier _notifier;
    private readonly IMachineTweaks _machine;
    private readonly int _windowsBuild;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ChangeJournal _user;
    private ChangeJournal _machineWide;

    public TweakEngine(
        IRegistryStore registry,
        ITaskbarEffectService taskbar,
        IPowerPlanService power,
        IShellNotifier notifier,
        IMachineTweaks machine,
        string dataDirectory,
        int windowsBuild)
    {
        _registry = registry;
        _taskbar = taskbar;
        _power = power;
        _notifier = notifier;
        _machine = machine;
        _windowsBuild = windowsBuild;
        _user = ChangeJournal.Open(registry, RegistryRoot.CurrentUser, Path.Combine(dataDirectory, "windows-tweak-backup.json"));
        _machineWide = ReadMachine();
    }

    public IReadOnlyList<TweakDefinition> Available =>
        TweakCatalog.All.Where(tweak => _windowsBuild >= tweak.MinimumBuild).ToArray();

    public bool HasAnyBackup => _user.Live().Count > 0 || _machineWide.Live().Count > 0;

    public bool HasBackup(string id) => JournalFor(id).Live(id).Count > 0;

    /// <summary>Every change, newest first. Undone ones stay in the list.</summary>
    public IReadOnlyList<ChangeRecord> History => Records(_user, false)
        .Concat(Records(_machineWide, true))
        // Stable: entries without a time come from an older version, so they end up last.
        .OrderByDescending(record => record.Entry.Time ?? DateTimeOffset.MinValue)
        .ToArray();

    /// <summary>Picks up changes another user of this computer made.</summary>
    public void Refresh() => _machineWide = ReadMachine();

    public bool IsActive(TweakDefinition tweak)
    {
        if (tweak.Kind == TweakKind.TaskbarEffect)
        {
            return _taskbar.IsActive;
        }

        try
        {
            return JournalFor(tweak.Id).IsActive(tweak);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>Re-applies effects that do not survive a restart of Lumenox.</summary>
    public void Resume()
    {
        if (HasBackup(TweakCatalog.AcrylicId) && _taskbar.IsSupported)
        {
            _taskbar.Resume();
        }
    }

    /// <summary>Returns the new history entry, or null when the switch only took an earlier change back.</summary>
    public async Task<ChangeEntry?> SetAsync(
        string id, bool enabled, bool createRestorePoint = false, CancellationToken cancellationToken = default)
    {
        var tweak = TweakCatalog.Find(id) ?? throw new ArgumentException($"Unknown tweak: {id}", nameof(id));
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (tweak.RequiresAdministrator)
            {
                var known = _machineWide.Live(id).LastOrDefault()?.Id;
                await RunMachineAsync(MachineRequest.Set(id, enabled, createRestorePoint), cancellationToken);
                return _machineWide.Live(id).LastOrDefault() is { } entry && entry.Id != known && entry.Enabled == enabled ? entry : null;
            }

            try
            {
                return tweak.Kind == TweakKind.TaskbarEffect ? await SetTaskbarAsync(tweak, enabled, cancellationToken) : _user.Set(tweak, enabled);
            }
            finally
            {
                Notify(tweak);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ChangeEntry?> ActivatePowerPlanAsync(string planId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ChangePowerAsync(async () =>
            {
                await _power.ActivateAsync(planId, cancellationToken);
                return (planId, null);
            }, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<ChangeEntry?> ActivatePowerPlanAsync(WellKnownPowerPlan plan, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            return await ChangePowerAsync(async () =>
            {
                var activation = await _power.ActivateWellKnownAsync(plan, cancellationToken);
                return (activation.ActivePlanId, activation.CreatedPlanId);
            }, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Undoes one line of the history.</summary>
    public async Task UndoAsync(string entryId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_machineWide.Live().Any(entry => entry.Id == entryId))
            {
                await RunMachineAsync(MachineRequest.Undo(entryId), cancellationToken);
            }
            else if (_user.Live().FirstOrDefault(entry => entry.Id == entryId) is { } change)
            {
                await UndoCoreAsync(change, cancellationToken);
                if (TweakCatalog.Find(change.TweakId) is { } tweak)
                {
                    Notify(tweak);
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Restores everything except <paramref name="skip"/>. One failing item does not stop the others.
    /// Older entries come first: they hand their originals to the newer ones, so Windows is written once.
    /// </summary>
    public async Task<IReadOnlyList<RestoreFailure>> RestoreAllAsync(
        IReadOnlyCollection<string>? skip = null, CancellationToken cancellationToken = default)
    {
        bool Included(ChangeEntry entry) => skip is null || !skip.Contains(entry.TweakId, StringComparer.OrdinalIgnoreCase);

        var failures = new List<RestoreFailure>();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var touched = new HashSet<TweakDefinition>();
            foreach (var entry in _user.Live().Where(Included))
            {
                try
                {
                    await UndoCoreAsync(entry, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add(new RestoreFailure(entry.TweakId, exception.Message));
                }

                if (TweakCatalog.Find(entry.TweakId) is { } tweak)
                {
                    touched.Add(tweak);
                }
            }

            foreach (var tweak in touched)
            {
                Notify(tweak);
            }

            var machineWide = _machineWide.Live().Where(Included).Select(entry => entry.TweakId)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (machineWide.Length > 0)
            {
                try
                {
                    await RunMachineAsync(MachineRequest.Restore(machineWide), cancellationToken);
                }
                catch (Exception exception) when (exception is ElevationDeclinedException or not OperationCanceledException)
                {
                    failures.AddRange(machineWide.Select(id => new RestoreFailure(id, exception.Message)));
                }
            }
        }
        finally
        {
            _gate.Release();
        }

        return failures;
    }

    /// <summary>
    /// The settings Lumenox changed that something else has changed again since. Undoing them would
    /// overwrite that newer value, so the user is asked first.
    /// </summary>
    public async Task<IReadOnlyList<string>> FindForeignChangesAsync(CancellationToken cancellationToken = default)
    {
        var found = new List<string>();
        foreach (var journal in new[] { _user, _machineWide })
        {
            foreach (var id in journal.Live().Select(entry => entry.TweakId).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (journal.HasForeignChange(id))
                {
                    found.Add(id);
                }
            }
        }

        if (_user.Live(TweakCatalog.PowerPlanId).LastOrDefault() is { IsImported: false, Power: { AfterId: { } after } power })
        {
            var active = (await _power.ListAsync(cancellationToken)).FirstOrDefault(plan => plan.IsActive)?.Id;
            if (active is not null && !SameId(active, after) && !SameId(active, power.BeforeId))
            {
                found.Add(TweakCatalog.PowerPlanId);
            }
        }

        return found;
    }

    private static bool SameId(string left, string right) => left.Equals(right, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<ChangeRecord> Records(ChangeJournal journal, bool machineWide)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return journal.Entries.Reverse()
            .Select(entry => new ChangeRecord(entry, machineWide, entry.IsLive && seen.Add(entry.TweakId)))
            .ToArray();
    }

    private ChangeJournal JournalFor(string id) =>
        TweakCatalog.Find(id) is { RequiresAdministrator: true } ? _machineWide : _user;

    private ChangeJournal ReadMachine() => new(_registry, RegistryRoot.LocalMachine, _machine.Read(),
        _ => throw new InvalidOperationException("Only the elevated helper changes settings of the whole computer."));

    private async Task RunMachineAsync(MachineRequest request, CancellationToken cancellationToken)
    {
        var result = await _machine.RunAsync(request, cancellationToken);
        Refresh();
        switch (result)
        {
            case MachineResult.Done:
                return;
            case MachineResult.Declined:
                throw new ElevationDeclinedException(Localizer.Instance["Error.MachineDeclined"]);
            default:
                throw new InvalidOperationException(Localizer.Instance[result switch
                {
                    MachineResult.RestorePointFailed => "Error.RestorePoint",
                    MachineResult.StorageNotTrusted => "Error.MachineStorage",
                    _ => "Error.MachineFailed"
                }]);
        }
    }

    private async Task UndoCoreAsync(ChangeEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Power is not null)
        {
            await UndoPowerAsync(entry, entry.Power, cancellationToken);
            return;
        }

        if (entry.Taskbar is not null)
        {
            _taskbar.Restore(entry.Taskbar);
        }

        _user.Undo(entry);
    }

    private async Task<ChangeEntry?> SetTaskbarAsync(TweakDefinition tweak, bool enabled, CancellationToken cancellationToken)
    {
        if (!enabled)
        {
            foreach (var entry in _user.Live(tweak.Id))
            {
                await UndoCoreAsync(entry, cancellationToken);
            }

            return null;
        }

        if (!_taskbar.IsSupported)
        {
            throw new NotSupportedException(Localizer.Instance["Error.TaskbarUnsupported"]);
        }

        if (_user.Live(tweak.Id).Count > 0)
        {
            _taskbar.Apply();
            return null;
        }

        var snapshot = _taskbar.Capture();
        var change = _user.Begin(tweak, enabled);
        change.Taskbar = snapshot;
        try
        {
            // The snapshot has to be on disk before the taskbar changes.
            _user.Save();
            _user.Write(change);
            _taskbar.Apply();
        }
        catch
        {
            _taskbar.Restore(snapshot);
            _user.Abandon(change);
            throw;
        }

        _user.Complete(change);
        return change;
    }

    private async Task<ChangeEntry?> ChangePowerAsync(
        Func<Task<(string ActiveId, string? CreatedId)>> activate, CancellationToken cancellationToken)
    {
        var active = (await _power.ListAsync(cancellationToken)).FirstOrDefault(plan => plan.IsActive);
        var previous = _user.Live(TweakCatalog.PowerPlanId).LastOrDefault()?.Power;
        var change = new ChangeEntry
        {
            TweakId = TweakCatalog.PowerPlanId,
            Enabled = true,
            Power = new PowerChange
            {
                // A hidden plan is not listed; then the last one Lumenox chose is the best answer.
                BeforeId = active?.Id ?? previous?.AfterId
                    ?? throw new InvalidOperationException(Localizer.Instance["Error.PowerPlanRead"]),
                BeforeName = active?.Name ?? previous?.AfterName
            }
        };
        _user.Add(change);
        try
        {
            var (activeId, createdId) = await activate();
            change.Power.AfterId = activeId;
            if (createdId is not null)
            {
                change.Power.CreatedIds.Add(createdId);
            }
        }
        catch
        {
            _user.Abandon(change);
            throw;
        }

        if (SameId(change.Power.AfterId, change.Power.BeforeId))
        {
            _user.Abandon(change);
            return null;
        }

        _user.Complete(change);
        var plans = await _power.ListAsync(cancellationToken);
        change.Power.AfterName = plans.FirstOrDefault(plan => SameId(plan.Id, change.Power.AfterId))?.Name;
        _user.Save();
        return change;
    }

    private async Task UndoPowerAsync(ChangeEntry entry, PowerChange power, CancellationToken cancellationToken)
    {
        var newer = _user.Live(TweakCatalog.PowerPlanId).SkipWhile(item => item != entry).Skip(1).FirstOrDefault()?.Power;
        if (newer is not null)
        {
            newer.BeforeId = power.BeforeId;
            newer.BeforeName = power.BeforeName;
            newer.CreatedIds.InsertRange(0, power.CreatedIds);
        }
        else
        {
            await _power.ActivateAsync(power.BeforeId, cancellationToken);
            foreach (var created in power.CreatedIds)
            {
                try
                {
                    await _power.DeleteAsync(created, cancellationToken);
                }
                catch (InvalidOperationException)
                {
                    // The user may already have removed the plan.
                }
            }
        }

        _user.MarkUndone(entry);
    }

    private void Notify(TweakDefinition tweak)
    {
        if (tweak.UpdatesMouse)
        {
            _notifier.ApplyMouseSettings(Mouse("MouseSpeed", 1), Mouse("MouseThreshold1", 6), Mouse("MouseThreshold2", 10));
        }

        if (tweak.NotifiesShell)
        {
            _notifier.SettingsChanged();
        }
    }

    private int Mouse(string name, int fallback) =>
        _registry.Read(RegistryRoot.CurrentUser, @"Control Panel\Mouse", name)?.Data is string text && int.TryParse(text, out var value)
            ? value
            : fallback;
}

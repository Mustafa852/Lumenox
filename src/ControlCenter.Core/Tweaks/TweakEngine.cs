using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Localization;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Core.Tweaks;

/// <param name="CanUndo">Only the newest change of a setting can be undone; older ones follow in turn.</param>
public sealed record ChangeRecord(ChangeEntry Entry, bool IsMachineWide, bool CanUndo);

public sealed record RestoreFailure(string TweakId, string Message);

/// <param name="Applied">Null when everything was already as the package wants it.</param>
public sealed record PackageOutcome(AppliedPackage? Applied, IReadOnlyList<RestoreFailure> Failures);

/// <summary>One value a setting would write. Null means the value is missing or will be removed.</summary>
public sealed record ValuePreview(string Path, string Name, string? Now, string? Next);

/// <summary>What the graphics driver says about scheduling its own work.</summary>
public sealed record GpuScheduling(bool IsSupported, bool IsEnabled);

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
    private readonly GpuScheduling? _scheduling;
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
        int windowsBuild,
        GpuScheduling? scheduling = null)
    {
        _registry = registry;
        _taskbar = taskbar;
        _power = power;
        _notifier = notifier;
        _machine = machine;
        _windowsBuild = windowsBuild;
        _scheduling = scheduling;
        _user = ChangeJournal.Open(registry, RegistryRoot.CurrentUser, Path.Combine(dataDirectory, "windows-tweak-backup.json"));
        _machineWide = ReadMachine();
    }

    public IReadOnlyList<TweakDefinition> Available =>
        TweakCatalog.All.Where(tweak => _windowsBuild >= tweak.MinimumBuild && _windowsBuild <= tweak.MaximumBuild && IsOffered(tweak)).ToArray();

    /// <summary>
    /// GPU scheduling needs a card that supports it. Where the driver switched it on by itself the registry
    /// value is missing, and a switch would wrongly show it as off.
    /// </summary>
    private bool IsOffered(TweakDefinition tweak) => tweak.Id == TweakCatalog.CrashRecordsId
        // As Windows comes, this is on; it is only worth a line where somebody switched it off.
        ? HasBackup(tweak.Id) || _registry.Read(tweak.Root, tweak.Changes[0].KeyPath, tweak.Changes[0].ValueName)?.Data is 4
        : tweak.Id != TweakCatalog.GpuSchedulingId
        || HasBackup(tweak.Id)
        || _scheduling is { IsSupported: true }
            && (!_scheduling.IsEnabled || _registry.Read(tweak.Root, tweak.Changes[0].KeyPath, tweak.Changes[0].ValueName) is not null);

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

    /// <summary>What switching this on would write, without writing it.</summary>
    public IReadOnlyList<ValuePreview> Preview(TweakDefinition tweak) => tweak.Changes.Select(change => new ValuePreview(
        $@"{(tweak.RequiresAdministrator ? "HKLM" : "HKCU")}\{change.KeyPath}",
        change.ValueName,
        RegistryValueBackup.From(change.KeyPath, change.ValueName, _registry.Read(tweak.Root, change.KeyPath, change.ValueName)).Display(),
        RegistryValueBackup.From(change.KeyPath, change.ValueName, change.Value).Display())).ToArray();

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
                await RunMachineAsync(MachineRequest.Set([id], enabled, createRestorePoint), cancellationToken);
                return _machineWide.Live(id).LastOrDefault() is { } entry && entry.Id != known && entry.Enabled == enabled ? entry : null;
            }

            return await SetUserAsync(tweak, enabled, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Chooses who turns names into addresses. Returns the new history entry, or null when nothing had to change.</summary>
    public async Task<ChangeEntry?> SetDnsAsync(Guid adapter, string provider, bool withIPv6, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var known = _machineWide.Live(DnsServers.ChangeId).LastOrDefault()?.Id;
            await RunMachineAsync(MachineRequest.Dns(adapter, provider, withIPv6), cancellationToken);
            return _machineWide.Live(DnsServers.ChangeId).LastOrDefault() is { } entry && entry.Id != known ? entry : null;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The last time this package was applied, as long as any of its changes is still in place.</summary>
    public AppliedPackage? FindApplied(string package)
    {
        var live = LiveIds();
        return _user.Packages.LastOrDefault(item => item.Package == package && item.EntryIds.Any(live.Contains));
    }

    /// <summary>
    /// Switches several settings on. Those of the whole computer come first and in one request: if the user
    /// says no to Windows, or the restore point fails, nothing at all has been changed.
    /// </summary>
    public async Task<PackageOutcome> ApplyAsync(
        string package, IReadOnlyList<string> ids, bool createRestorePoint = false, CancellationToken cancellationToken = default)
    {
        var tweaks = ids.Select(id => TweakCatalog.Find(id) ?? throw new ArgumentException($"Unknown tweak: {id}", nameof(ids)))
            .Where(tweak => !IsActive(tweak)).ToArray();
        var failures = new List<RestoreFailure>();
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var known = LiveIds();
            var machineWide = tweaks.Where(tweak => tweak.RequiresAdministrator).ToArray();
            if (machineWide.Length > 0)
            {
                var result = await _machine.RunAsync(
                    MachineRequest.Set(machineWide.Select(tweak => tweak.Id).ToArray(), true, createRestorePoint), cancellationToken);
                Refresh();
                if (result is MachineResult.Failed or MachineResult.Blocked)
                {
                    failures.AddRange(machineWide.Where(tweak => !IsActive(tweak))
                        .Select(tweak => new RestoreFailure(tweak.Id, Localizer.Instance[result == MachineResult.Blocked ? "Error.MachineBlocked" : "Error.MachineFailed"])));
                }
                else
                {
                    ThrowUnlessDone(result);
                }
            }

            foreach (var tweak in tweaks.Where(tweak => !tweak.RequiresAdministrator))
            {
                try
                {
                    await SetUserAsync(tweak, true, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    failures.Add(new RestoreFailure(tweak.Id, exception.Message));
                }
            }

            var made = LiveIds().Except(known).ToList();
            if (made.Count == 0)
            {
                return new PackageOutcome(null, failures);
            }

            var applied = new AppliedPackage { Package = package, Time = DateTimeOffset.Now, EntryIds = made };
            _user.Packages.Add(applied);
            _user.Save();
            return new PackageOutcome(applied, failures);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Takes back what is left of a package: single lines may already have been undone.</summary>
    public async Task UndoAsync(AppliedPackage package, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var machineWide = _machineWide.Live().Where(entry => package.EntryIds.Contains(entry.Id)).Select(entry => entry.Id).ToArray();
            if (machineWide.Length > 0)
            {
                await RunMachineAsync(MachineRequest.Undo(machineWide), cancellationToken);
            }

            foreach (var entry in _user.Live().Where(entry => package.EntryIds.Contains(entry.Id)))
            {
                await UndoCoreAsync(entry, cancellationToken);
                if (TweakCatalog.Find(entry.TweakId) is { } tweak)
                {
                    Notify(tweak);
                }
            }

            _user.Packages.RemoveAll(item => item.EntryIds.SequenceEqual(package.EntryIds));
            _user.Save();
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
                await RunMachineAsync(MachineRequest.Undo([entryId]), cancellationToken);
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

    private HashSet<string> LiveIds() => _user.Live().Concat(_machineWide.Live()).Select(entry => entry.Id).ToHashSet();

    private async Task<ChangeEntry?> SetUserAsync(TweakDefinition tweak, bool enabled, CancellationToken cancellationToken)
    {
        try
        {
            return tweak.Kind == TweakKind.TaskbarEffect ? await SetTaskbarAsync(tweak, enabled, cancellationToken) : _user.Set(tweak, enabled);
        }
        finally
        {
            Notify(tweak);
        }
    }

    private ChangeJournal JournalFor(string id) =>
        TweakCatalog.Find(id) is { RequiresAdministrator: true } ? _machineWide : _user;

    private ChangeJournal ReadMachine() => new(_registry, RegistryRoot.LocalMachine, _machine.Read(),
        _ => throw new InvalidOperationException("Only the elevated helper changes settings of the whole computer."));

    private async Task RunMachineAsync(MachineRequest request, CancellationToken cancellationToken)
    {
        var result = await _machine.RunAsync(request, cancellationToken);
        Refresh();
        ThrowUnlessDone(result);
    }

    private static void ThrowUnlessDone(MachineResult result)
    {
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
                    MachineResult.Blocked => "Error.MachineBlocked",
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

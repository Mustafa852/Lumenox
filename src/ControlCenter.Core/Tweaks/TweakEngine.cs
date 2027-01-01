using System.Text.Json;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

/// <summary>Applies reversible settings. The original state is persisted before anything is written.</summary>
public sealed class TweakEngine
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly IRegistryStore _registry;
    private readonly ITaskbarEffectService _taskbar;
    private readonly IPowerPlanService _power;
    private readonly IShellNotifier _notifier;
    private readonly string _backupPath;
    private readonly int _windowsBuild;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private BackupDocument _backup;

    public TweakEngine(
        IRegistryStore registry,
        ITaskbarEffectService taskbar,
        IPowerPlanService power,
        IShellNotifier notifier,
        string dataDirectory,
        int windowsBuild)
    {
        _registry = registry;
        _taskbar = taskbar;
        _power = power;
        _notifier = notifier;
        _windowsBuild = windowsBuild;
        _backupPath = Path.Combine(dataDirectory, "windows-tweak-backup.json");
        _backup = Load(_backupPath);
    }

    public IReadOnlyList<TweakDefinition> Available =>
        TweakCatalog.All.Where(tweak => _windowsBuild >= tweak.MinimumBuild).ToArray();

    public bool HasAnyBackup => _backup.Tweaks.Count > 0;

    public bool HasBackup(string id) => _backup.Tweaks.ContainsKey(id);

    public bool IsActive(TweakDefinition tweak)
    {
        if (tweak.Kind == TweakKind.TaskbarEffect)
        {
            return _taskbar.IsActive;
        }

        try
        {
            return tweak.Changes.All(change =>
            {
                var current = _registry.Read(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName);
                return current is null ? change.AbsentMeansActive : SameValue(current, change.Value);
            });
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

    public async Task SetAsync(string id, bool enabled, CancellationToken cancellationToken = default)
    {
        var tweak = Find(id);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (tweak.Kind == TweakKind.TaskbarEffect)
            {
                if (enabled)
                {
                    await ApplyTaskbarEffectAsync(tweak, cancellationToken);
                }
                else
                {
                    await RestoreCoreAsync(id, cancellationToken);
                }
            }
            else if (enabled)
            {
                Capture(tweak);
                foreach (var change in tweak.Changes)
                {
                    _registry.Write(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName, change.Value);
                }
            }
            else if (_backup.Tweaks.TryGetValue(id, out var backup) && !WasActive(tweak, backup))
            {
                await RestoreCoreAsync(id, cancellationToken);
            }
            else
            {
                // It was already on before Lumenox: keep that in the backup and write Windows defaults.
                Capture(tweak);
                foreach (var change in tweak.Changes)
                {
                    if (change.WindowsDefault is not null)
                    {
                        _registry.Write(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName, change.WindowsDefault);
                    }
                    else if (change.AbsentMeansActive)
                    {
                        _registry.Write(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName, RegistryData.DWord(0));
                    }
                    else
                    {
                        _registry.DeleteValue(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName);
                    }
                }
            }

            Notify(tweak);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ActivatePowerPlanAsync(string planId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var plans = await _power.ListAsync(cancellationToken);
            var backup = PowerBackup(plans.FirstOrDefault(plan => plan.IsActive)?.Id);
            backup.SelectedPowerPlanId = planId;
            Save();
            await _power.ActivateAsync(planId, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task ActivatePowerPlanAsync(WellKnownPowerPlan plan, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var plans = await _power.ListAsync(cancellationToken);
            var backup = PowerBackup(plans.FirstOrDefault(item => item.IsActive)?.Id);
            Save();
            var activation = await _power.ActivateWellKnownAsync(plan, cancellationToken);
            backup.SelectedPowerPlanId = activation.ActivePlanId;
            if (activation.CreatedPlanId is not null)
            {
                backup.CreatedPowerPlanIds ??= new List<string>();
                backup.CreatedPowerPlanIds.Add(activation.CreatedPlanId);
            }

            Save();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task RestoreAsync(string id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await RestoreCoreAsync(id, cancellationToken);
            var tweak = TweakCatalog.All.FirstOrDefault(item => item.Id == id);
            if (tweak is not null)
            {
                Notify(tweak);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Restores everything. One failing item does not stop the others.</summary>
    public async Task<IReadOnlyList<string>> RestoreAllAsync(CancellationToken cancellationToken = default)
    {
        var failures = new List<string>();
        // Newest first: two tweaks can share a value, and only the older backup holds the original.
        // Backups written by 2.0.0 have no order, so they fall back to the order they were added in.
        var ids = _backup.Tweaks.Keys.Reverse().OrderByDescending(key => _backup.Tweaks[key].Order).ToArray();
        foreach (var id in ids)
        {
            try
            {
                await RestoreAsync(id, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                failures.Add($"{id}: {exception.Message}");
            }
        }

        return failures;
    }

    private static TweakDefinition Find(string id) =>
        TweakCatalog.All.FirstOrDefault(tweak => tweak.Id == id)
        ?? throw new ArgumentException($"Unknown tweak: {id}", nameof(id));

    private TweakBackup PowerBackup(string? activePlanId)
    {
        if (!_backup.Tweaks.TryGetValue(TweakCatalog.PowerPlanId, out var backup))
        {
            if (activePlanId is null)
            {
                throw new InvalidOperationException("Windows did not report the active power plan, so nothing was changed.");
            }

            backup = new TweakBackup { PowerPlanId = activePlanId, Order = NextOrder() };
            _backup.Tweaks[TweakCatalog.PowerPlanId] = backup;
        }

        return backup;
    }

    private async Task ApplyTaskbarEffectAsync(TweakDefinition tweak, CancellationToken cancellationToken)
    {
        if (!_taskbar.IsSupported)
        {
            throw new NotSupportedException("This Windows version does not support the taskbar effect.");
        }

        var snapshot = _taskbar.Capture();
        Capture(tweak);
        var backup = _backup.Tweaks[tweak.Id];
        foreach (var (key, policy) in snapshot.AccentPolicies)
        {
            backup.AccentPolicies.TryAdd(key, policy);
        }

        foreach (var (key, policy) in snapshot.DwmBackdropPolicies)
        {
            backup.DwmBackdropPolicies.TryAdd(key, policy);
        }

        Save();
        try
        {
            foreach (var change in tweak.Changes)
            {
                _registry.Write(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName, change.Value);
            }

            _taskbar.Apply();
        }
        catch
        {
            await RestoreCoreAsync(tweak.Id, cancellationToken);
            _notifier.SettingsChanged();
            throw;
        }
    }

    private int NextOrder() => _backup.Tweaks.Values.Select(item => item.Order).DefaultIfEmpty().Max() + 1;

    private void Capture(TweakDefinition tweak)
    {
        if (_backup.Tweaks.ContainsKey(tweak.Id))
        {
            return;
        }

        var backup = new TweakBackup { Order = NextOrder() };
        foreach (var change in tweak.Changes)
        {
            var keyExisted = _registry.KeyExists(RegistryRoot.CurrentUser, change.KeyPath);
            var current = keyExisted ? _registry.Read(RegistryRoot.CurrentUser, change.KeyPath, change.ValueName) : null;
            backup.RegistryValues.Add(new RegistryValueBackup
            {
                KeyPath = change.KeyPath,
                ValueName = change.ValueName,
                KeyExisted = keyExisted,
                ValueExisted = current is not null,
                Kind = (current?.Kind ?? RegistryDataKind.None).ToString(),
                StringValue = current?.Data as string,
                NumberValue = current?.Data switch { int number => number, long number => number, _ => null },
                StringArrayValue = current?.Data as string[],
                BinaryValue = current?.Data as byte[]
            });
        }

        _backup.Tweaks[tweak.Id] = backup;
        Save();
    }

    private static bool WasActive(TweakDefinition tweak, TweakBackup backup) => tweak.Changes.All(change =>
    {
        var saved = backup.RegistryValues.FirstOrDefault(value =>
            value.KeyPath.Equals(change.KeyPath, StringComparison.OrdinalIgnoreCase) &&
            value.ValueName.Equals(change.ValueName, StringComparison.OrdinalIgnoreCase));
        if (saved is null || !saved.ValueExisted)
        {
            return change.AbsentMeansActive;
        }

        var data = ToData(saved);
        return data is not null && SameValue(data, change.Value);
    });

    private async Task RestoreCoreAsync(string id, CancellationToken cancellationToken)
    {
        if (!_backup.Tweaks.TryGetValue(id, out var backup))
        {
            return;
        }

        if (id == TweakCatalog.AcrylicId)
        {
            _taskbar.Restore(new TaskbarSnapshot(backup.AccentPolicies, backup.DwmBackdropPolicies));
        }

        foreach (var value in backup.RegistryValues)
        {
            RestoreValue(value);
        }

        if (id == TweakCatalog.PowerPlanId && !string.IsNullOrWhiteSpace(backup.PowerPlanId))
        {
            await _power.ActivateAsync(backup.PowerPlanId, cancellationToken);
            foreach (var created in backup.CreatedPowerPlanIds ?? new List<string>())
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

        _backup.Tweaks.Remove(id);
        Save();
    }

    private void RestoreValue(RegistryValueBackup value)
    {
        if (value.ValueExisted)
        {
            var data = ToData(value)
                ?? throw new InvalidDataException($"Unknown saved registry value type: {value.Kind}");
            _registry.Write(RegistryRoot.CurrentUser, value.KeyPath, value.ValueName, data);
            return;
        }

        _registry.DeleteValue(RegistryRoot.CurrentUser, value.KeyPath, value.ValueName);
        if (!value.KeyExisted && _registry.KeyExists(RegistryRoot.CurrentUser, value.KeyPath)
            && _registry.ValueNames(RegistryRoot.CurrentUser, value.KeyPath).Count == 0)
        {
            _registry.DeleteKeyTree(RegistryRoot.CurrentUser, value.KeyPath);
        }
    }

    private static RegistryData? ToData(RegistryValueBackup value)
    {
        if (!Enum.TryParse<RegistryDataKind>(value.Kind, out var kind))
        {
            return null;
        }

        object? data = kind switch
        {
            RegistryDataKind.String or RegistryDataKind.ExpandString => value.StringValue ?? string.Empty,
            RegistryDataKind.DWord => unchecked((int)(value.NumberValue ?? 0)),
            RegistryDataKind.QWord => value.NumberValue ?? 0L,
            RegistryDataKind.MultiString => value.StringArrayValue ?? Array.Empty<string>(),
            RegistryDataKind.Binary => value.BinaryValue ?? Array.Empty<byte>(),
            _ => null
        };
        return data is null ? null : new RegistryData(data, kind);
    }

    private static bool SameValue(RegistryData left, RegistryData right) =>
        left.Data is byte[] a && right.Data is byte[] b ? a.SequenceEqual(b) : Equals(left.Data, right.Data);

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

    private void Save() => AtomicFile.WriteAllText(_backupPath, JsonSerializer.Serialize(_backup, JsonOptions));

    private static BackupDocument Load(string path)
    {
        if (!File.Exists(path))
        {
            return new BackupDocument();
        }

        try
        {
            var document = JsonSerializer.Deserialize<BackupDocument>(File.ReadAllText(path)) ?? new BackupDocument();
            // Deserialization builds a case-sensitive dictionary; keep lookups case-insensitive.
            document.Tweaks = new Dictionary<string, TweakBackup>(document.Tweaks, StringComparer.OrdinalIgnoreCase);
            return document;
        }
        catch (JsonException)
        {
            // Never overwrite a damaged backup: set it aside so it can be recovered by hand.
            File.Move(path, path + $".corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}");
            return new BackupDocument();
        }
    }
}

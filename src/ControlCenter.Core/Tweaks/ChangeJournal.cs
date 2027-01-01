using System.Text.Json;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

/// <summary>
/// Writes registry tweaks and remembers each one. Two tweaks may share a value, so undoing an older
/// change hands its original over to the newer one instead of overwriting what is now in use.
/// </summary>
public sealed class ChangeJournal
{
    private const int UndoneEntriesKept = 200;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly IRegistryStore _registry;
    private readonly RegistryRoot _root;
    private readonly BackupDocument _document;
    private readonly Action<BackupDocument> _save;

    public ChangeJournal(IRegistryStore registry, RegistryRoot root, BackupDocument document, Action<BackupDocument> save)
    {
        _registry = registry;
        _root = root;
        _document = document;
        _save = save;
        ImportOldBackups();
        // Windows refused the change or it was cut off before the first value: there is nothing to undo.
        _document.History.RemoveAll(entry => entry is { IsLive: true, IsComplete: false, Power: null, Taskbar: null, Before.Count: > 0 }
            && entry.Before.All(IsAsSaved));
    }

    private bool IsAsSaved(RegistryValueBackup value) => SameData(_registry.Read(_root, value.KeyPath, value.ValueName), value.ToData());

    public static ChangeJournal Open(IRegistryStore registry, RegistryRoot root, string path)
    {
        var document = Load(path);
        var hasOldBackups = document.Tweaks.Count > 0;
        return new ChangeJournal(registry, root, document, changed =>
        {
            if (hasOldBackups)
            {
                // The format changes with this save. Keep the file the old version wrote.
                File.Copy(path, path + ".v2", overwrite: true);
                hasOldBackups = false;
            }

            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(changed, JsonOptions));
        });
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<ChangeEntry> Entries => _document.History;

    public List<AppliedPackage> Packages => _document.Packages;

    public IReadOnlyList<ChangeEntry> Live() => _document.History.Where(entry => entry.IsLive).ToArray();

    public IReadOnlyList<ChangeEntry> Live(string tweakId) =>
        _document.History.Where(entry => entry.IsLive && IsFor(entry, tweakId)).ToArray();

    public static bool IsFor(ChangeEntry entry, string tweakId) =>
        entry.TweakId.Equals(tweakId, StringComparison.OrdinalIgnoreCase);

    public void Save() => _save(_document);

    public bool IsActive(TweakDefinition tweak) => tweak.Changes.All(change =>
    {
        return IsOn(change, _registry.Read(_root, change.KeyPath, change.ValueName));
    });

    /// <summary>Switches a tweak. Returns the new entry, or null when only an earlier change had to be undone.</summary>
    public ChangeEntry? Set(TweakDefinition tweak, bool enabled)
    {
        var live = Live(tweak.Id);
        if (live.Count > 0 && WasActive(tweak, live[0].Before) == enabled)
        {
            // The user is going back to how it was before Lumenox.
            foreach (var entry in live)
            {
                Undo(entry);
            }
        }

        if (IsActive(tweak) == enabled)
        {
            return null;
        }

        var change = Begin(tweak, enabled);
        try
        {
            Write(change);
        }
        catch
        {
            Abandon(change);
            throw;
        }

        Complete(change);
        return change;
    }

    public bool HasKey(string keyPath) => _registry.KeyExists(_root, keyPath);

    public RegistryData? Read(string keyPath, string valueName) => _registry.Read(_root, keyPath, valueName);

    /// <summary>Writes values that are not a switch. Returns null when they are already there.</summary>
    public ChangeEntry? Set(string id, bool enabled, IReadOnlyList<(string KeyPath, string Name, RegistryData Data)> values)
    {
        // No value and an empty one mean the same to Windows here.
        if (values.All(value => SameData(Read(value.KeyPath, value.Name), value.Data)
            || value.Data.Data is "" && Read(value.KeyPath, value.Name) is null))
        {
            return null;
        }

        var change = new ChangeEntry
        {
            TweakId = id,
            Enabled = enabled,
            Before = values.Select(value => Capture(value.KeyPath, value.Name)).ToList(),
            After = values.Select(value => RegistryValueBackup.From(value.KeyPath, value.Name, value.Data)).ToList()
        };
        Add(change);
        try
        {
            Write(change);
        }
        catch
        {
            Abandon(change);
            throw;
        }

        Complete(change);
        return change;
    }

    /// <summary>Saves what is there now. Nothing may be written to Windows before this returns.</summary>
    public ChangeEntry Begin(TweakDefinition tweak, bool enabled)
    {
        var entry = new ChangeEntry
        {
            TweakId = tweak.Id,
            Enabled = enabled,
            Before = tweak.Changes.Select(change => Capture(change.KeyPath, change.ValueName)).ToList(),
            After = Target(tweak, enabled)
        };
        Add(entry);
        return entry;
    }

    public void Add(ChangeEntry entry)
    {
        entry.Time = DateTimeOffset.Now;
        _document.History.Add(entry);
        try
        {
            Save();
        }
        catch
        {
            _document.History.Remove(entry);
            throw;
        }
    }

    public void Write(ChangeEntry entry)
    {
        foreach (var value in entry.After)
        {
            if (value.ToData() is { } data)
            {
                _registry.Write(_root, value.KeyPath, value.ValueName, data);
            }
            else
            {
                _registry.DeleteValue(_root, value.KeyPath, value.ValueName);
            }
        }
    }

    public void Complete(ChangeEntry entry)
    {
        entry.IsComplete = true;
        var surplus = _document.History.Where(item => !item.IsLive).ToArray();
        foreach (var old in surplus.Take(surplus.Length - UndoneEntriesKept))
        {
            _document.History.Remove(old);
        }

        Save();
    }

    /// <summary>Puts a failed change back. If even that fails, the entry stays so it can be undone later.</summary>
    public void Abandon(ChangeEntry entry)
    {
        try
        {
            foreach (var value in entry.Before)
            {
                Restore(value);
            }

            _document.History.Remove(entry);
            Save();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException
            or System.Security.SecurityException or InvalidDataException)
        {
            // The caller reports the original failure.
        }
    }

    /// <summary>Puts back what was there before one change, and keeps the entry as undone.</summary>
    public void Undo(ChangeEntry entry)
    {
        var index = _document.History.IndexOf(entry);
        if (index < 0 || !entry.IsLive)
        {
            return;
        }

        var inherited = new List<(ChangeEntry Owner, RegistryValueBackup Original)>();
        foreach (var value in entry.Before)
        {
            var newer = _document.History.Skip(index + 1).FirstOrDefault(item => item.IsLive
                && item.Before.Any(other => other.IsSameValue(value.KeyPath, value.ValueName)));
            if (newer is null)
            {
                Restore(value);
            }
            else
            {
                inherited.Add((newer, value));
            }
        }

        foreach (var (owner, original) in inherited)
        {
            owner.Before[owner.Before.FindIndex(other => other.IsSameValue(original.KeyPath, original.ValueName))] = original;
        }

        MarkUndone(entry);
    }

    public void MarkUndone(ChangeEntry entry)
    {
        entry.UndoneAt = DateTimeOffset.Now;
        Save();
    }

    /// <summary>
    /// True when a value is neither what Lumenox wrote nor what was there before it: something else has
    /// changed it since, and undoing would overwrite that.
    /// </summary>
    public bool HasForeignChange(string tweakId)
    {
        var entry = Live(tweakId).LastOrDefault();
        return entry is not null && entry.Before.Any(value =>
        {
            var owner = _document.History.Last(item => item.IsLive
                && item.Before.Any(other => other.IsSameValue(value.KeyPath, value.ValueName)));
            var written = owner.After.FirstOrDefault(other => other.IsSameValue(value.KeyPath, value.ValueName));
            if (owner.IsImported || written is null)
            {
                return false;
            }

            var current = _registry.Read(_root, value.KeyPath, value.ValueName);
            var before = owner.Before.First(other => other.IsSameValue(value.KeyPath, value.ValueName));
            return !SameData(current, written.ToData()) && !SameData(current, before.ToData());
        });
    }

    public static bool WasActive(TweakDefinition tweak, IReadOnlyList<RegistryValueBackup> saved) => tweak.Changes.All(change =>
    {
        return IsOn(change, saved.FirstOrDefault(value => value.IsSameValue(change.KeyPath, change.ValueName))?.ToData());
    });

    private static bool IsOn(RegistryChange change, RegistryData? data) =>
        data is null ? change.AbsentMeansActive
            : SameData(data, change.Value) || change.Stricter is not null && SameData(data, change.Stricter);

    private static List<RegistryValueBackup> Target(TweakDefinition tweak, bool enabled) => tweak.Changes
        .Select(change => RegistryValueBackup.From(change.KeyPath, change.ValueName, enabled
            ? change.Value
            : change.WindowsDefault ?? (change.AbsentMeansActive ? RegistryData.DWord(0) : null)))
        .ToList();

    private RegistryValueBackup Capture(string keyPath, string valueName)
    {
        var keyExisted = _registry.KeyExists(_root, keyPath);
        return RegistryValueBackup.From(keyPath, valueName, keyExisted ? _registry.Read(_root, keyPath, valueName) : null, keyExisted);
    }

    private void Restore(RegistryValueBackup value)
    {
        // Some values are protected by Windows, and even writing what is already there fails.
        if (value.KeyExisted && IsAsSaved(value))
        {
            return;
        }

        if (value.ValueExisted)
        {
            var data = value.ToData()
                ?? throw new InvalidDataException($"Unknown saved registry value type: {value.Kind}");
            _registry.Write(_root, value.KeyPath, value.ValueName, data);
            return;
        }

        if (!IsAsSaved(value))
        {
            _registry.DeleteValue(_root, value.KeyPath, value.ValueName);
        }

        if (!value.KeyExisted && _registry.KeyExists(_root, value.KeyPath)
            && _registry.ValueNames(_root, value.KeyPath).Count == 0)
        {
            _registry.DeleteKeyTree(_root, value.KeyPath);
        }
    }

    private static bool SameData(RegistryData? left, RegistryData? right) => (left?.Data, right?.Data) switch
    {
        (null, null) => true,
        (byte[] a, byte[] b) => a.SequenceEqual(b),
        (string[] a, string[] b) => a.SequenceEqual(b),
        var (a, b) => Equals(a, b)
    };

    private void ImportOldBackups()
    {
        // 2.0.0 wrote no order; those keep the order they were added in.
        var imported = _document.Tweaks.OrderBy(pair => pair.Value.Order).Select(pair =>
        {
            var (id, backup) = pair;
            var tweak = TweakCatalog.Find(id);
            var enabled = tweak is null || tweak.Kind == TweakKind.TaskbarEffect || !WasActive(tweak, backup.RegistryValues);
            return new ChangeEntry
            {
                TweakId = id,
                Enabled = enabled,
                IsComplete = true,
                IsImported = true,
                Before = backup.RegistryValues,
                After = tweak is null ? new() : Target(tweak, enabled),
                Taskbar = tweak?.Kind == TweakKind.TaskbarEffect
                    ? new TaskbarSnapshot(backup.AccentPolicies, backup.DwmBackdropPolicies)
                    : null,
                Power = string.IsNullOrWhiteSpace(backup.PowerPlanId) ? null : new PowerChange
                {
                    BeforeId = backup.PowerPlanId,
                    AfterId = backup.SelectedPowerPlanId,
                    CreatedIds = backup.CreatedPowerPlanIds ?? new()
                }
            };
        }).ToArray();
        _document.History.InsertRange(0, imported);
        _document.Tweaks.Clear();
    }

    private static BackupDocument Load(string path)
    {
        if (!File.Exists(path))
        {
            return new BackupDocument();
        }

        try
        {
            return JsonSerializer.Deserialize<BackupDocument>(File.ReadAllText(path)) ?? new BackupDocument();
        }
        catch (JsonException)
        {
            // Never overwrite a damaged backup: set it aside so it can be recovered by hand.
            File.Move(path, path + $".corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}");
            return new BackupDocument();
        }
    }
}

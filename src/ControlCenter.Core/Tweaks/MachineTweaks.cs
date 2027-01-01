using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

/// <summary>Settings of the whole computer, changed by a separate elevated copy of Lumenox that exits right after.</summary>
public interface IMachineTweaks
{
    /// <summary>The changes made so far. Reading needs no permission.</summary>
    BackupDocument Read();

    /// <summary>Asks Windows for permission and waits for the helper to finish.</summary>
    Task<MachineResult> RunAsync(MachineRequest request, CancellationToken cancellationToken = default);
}

/// <summary>The helper's exit code.</summary>
public enum MachineResult
{
    Done = 0,
    Invalid = 20,
    NotElevated = 21,
    StorageNotTrusted = 22,
    RestorePointFailed = 23,
    Failed = 24,

    /// <summary>The user said no to the Windows permission prompt, so the helper never ran.</summary>
    Declined = 25
}

public enum MachineAction
{
    Set,
    Undo,
    Restore
}

/// <summary>
/// Everything the helper can be asked to do. It takes ids from <see cref="TweakCatalog"/> and its own
/// history, never registry paths or values, so a program that starts it cannot make it write anything else.
/// </summary>
public sealed record MachineRequest(MachineAction Action, IReadOnlyList<string> Ids, bool Enabled = false, bool CreateRestorePoint = false)
{
    public const string Switch = "--machine-helper";
    private const string RestorePointSwitch = "--restore-point";

    public static MachineRequest Set(string tweakId, bool enabled, bool createRestorePoint) =>
        new(MachineAction.Set, [tweakId], enabled, createRestorePoint);

    public static MachineRequest Undo(string entryId) => new(MachineAction.Undo, [entryId]);

    public static MachineRequest Restore(IReadOnlyList<string> tweakIds) => new(MachineAction.Restore, tweakIds);

    public IReadOnlyList<string> ToArguments()
    {
        var arguments = new List<string> { Switch };
        arguments.AddRange(Action switch
        {
            MachineAction.Set => ["set", Ids[0], Enabled ? "on" : "off"],
            MachineAction.Undo => ["undo", Ids[0]],
            _ => new[] { "restore", string.Join(',', Ids) }
        });
        if (CreateRestorePoint)
        {
            arguments.Add(RestorePointSwitch);
        }

        return arguments;
    }

    /// <summary>Returns null for anything that is not exactly a known request.</summary>
    public static MachineRequest? Parse(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 || arguments[0] != Switch)
        {
            return null;
        }

        var rest = arguments.Skip(1).ToList();
        var restorePoint = rest.Remove(RestorePointSwitch);
        return rest switch
        {
            ["set", var id, "on" or "off"] when IsMachineTweak(id) => Set(id, rest[2] == "on", restorePoint),
            ["undo", var entry] when !restorePoint && Guid.TryParseExact(entry, "N", out _) => Undo(entry),
            ["restore", var list] when !restorePoint && list.Split(',') is var ids && ids.All(IsMachineTweak) => Restore(ids),
            _ => null
        };
    }

    private static bool IsMachineTweak(string id) => TweakCatalog.Find(id) is { RequiresAdministrator: true };
}

/// <summary>The part of the elevated helper that does not depend on Windows.</summary>
public static class MachineTweakHost
{
    public static MachineResult Run(MachineRequest request, ChangeJournal journal, Func<bool> createRestorePoint)
    {
        // The store is protected, but a value that is not in the catalog is refused all the same.
        if (journal.Live().Any(entry => !IsKnown(entry)))
        {
            return MachineResult.StorageNotTrusted;
        }

        if (request.CreateRestorePoint && !createRestorePoint())
        {
            return MachineResult.RestorePointFailed;
        }

        switch (request.Action)
        {
            case MachineAction.Set:
                journal.Set(TweakCatalog.Find(request.Ids[0])!, request.Enabled);
                return MachineResult.Done;

            case MachineAction.Undo:
                if (journal.Live().FirstOrDefault(entry => entry.Id == request.Ids[0]) is not { } change)
                {
                    return MachineResult.Invalid;
                }

                journal.Undo(change);
                return MachineResult.Done;

            default:
                foreach (var entry in journal.Live().Where(entry => request.Ids.Any(id => ChangeJournal.IsFor(entry, id))))
                {
                    journal.Undo(entry);
                }

                return MachineResult.Done;
        }
    }

    private static bool IsKnown(ChangeEntry entry) =>
        TweakCatalog.Find(entry.TweakId) is { RequiresAdministrator: true } tweak &&
        entry.Before.Concat(entry.After).All(value =>
            tweak.Changes.Any(change => value.IsSameValue(change.KeyPath, change.ValueName)));
}

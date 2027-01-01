using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;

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
    Declined = 25,

    /// <summary>Another repair or update is still going on.</summary>
    Busy = 26,

    /// <summary>The network was reset except for a part Windows kept locked.</summary>
    Partly = 27
}

public enum MachineAction
{
    Set,
    Undo,
    Restore,

    /// <summary>DISM and then SFC, with fixed arguments.</summary>
    Repair,

    /// <summary>Winsock and TCP/IP back to Windows defaults, with fixed arguments.</summary>
    ResetNetwork,

    /// <summary>Newer versions of installed programs and drivers from winget and Windows Update.</summary>
    Update
}

/// <summary>
/// Everything the helper can be asked to do. It takes ids from <see cref="TweakCatalog"/>, its own
/// history and the official update sources, never registry paths, values or commands, so a program that starts it cannot make it do anything else.
/// </summary>
public sealed record MachineRequest(MachineAction Action, IReadOnlyList<string> Ids, bool Enabled = false, bool CreateRestorePoint = false)
{
    public const string Switch = "--machine-helper";
    private const string RestorePointSwitch = "--restore-point";

    /// <summary>Several settings in one request, so Windows asks for permission once.</summary>
    public static MachineRequest Set(IReadOnlyList<string> tweakIds, bool enabled, bool createRestorePoint) =>
        new(MachineAction.Set, tweakIds, enabled, createRestorePoint);

    public static MachineRequest Undo(IReadOnlyList<string> entryIds) => new(MachineAction.Undo, entryIds);

    public static MachineRequest Repair { get; } = new(MachineAction.Repair, []);

    public static MachineRequest ResetNetwork { get; } = new(MachineAction.ResetNetwork, []);

    public static MachineRequest Update(IReadOnlyList<string> ids, bool createRestorePoint) =>
        new(MachineAction.Update, ids, CreateRestorePoint: createRestorePoint);

    public static MachineRequest Restore(IReadOnlyList<string> tweakIds) => new(MachineAction.Restore, tweakIds);

    public IReadOnlyList<string> ToArguments()
    {
        var arguments = new List<string> { Switch };
        arguments.AddRange(Action switch
        {
            MachineAction.Set => ["set", string.Join(',', Ids), Enabled ? "on" : "off"],
            MachineAction.Undo => ["undo", string.Join(',', Ids)],
            MachineAction.Repair => ["repair"],
            MachineAction.ResetNetwork => ["reset-network"],
            MachineAction.Update => ["update", string.Join(',', Ids)],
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
            ["set", var list, "on" or "off"] when list.Split(',') is var ids && ids.All(IsMachineTweak) => Set(ids, rest[2] == "on", restorePoint),
            ["undo", var list] when !restorePoint && list.Split(',') is var ids && ids.All(id => Guid.TryParseExact(id, "N", out _)) => Undo(ids),
            ["repair"] when !restorePoint => Repair,
            ["reset-network"] when !restorePoint => ResetNetwork,
            ["update", var list] when list.Split(',') is { Length: <= UpdatePlan.MostAtOnce } ids
                && ids.All(id => UpdatePlan.IsProgramId(id) || UpdatePlan.IsDriverId(id)) => Update(ids, restorePoint),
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
                Exception? failure = null;
                foreach (var id in request.Ids)
                {
                    try
                    {
                        journal.Set(TweakCatalog.Find(id)!, request.Enabled);
                    }
                    catch (Exception exception)
                    {
                        // One refused value does not hold up the others; the caller sees which ones changed.
                        failure ??= exception;
                    }
                }

                if (failure is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
                }

                return MachineResult.Done;

            case MachineAction.Undo:
                var changes = journal.Live().Where(entry => request.Ids.Contains(entry.Id)).ToArray();
                if (changes.Length == 0)
                {
                    return MachineResult.Invalid;
                }

                foreach (var change in changes)
                {
                    journal.Undo(change);
                }

                return MachineResult.Done;

            case MachineAction.Restore:
                foreach (var entry in journal.Live().Where(entry => request.Ids.Any(id => ChangeJournal.IsFor(entry, id))))
                {
                    journal.Undo(entry);
                }

                return MachineResult.Done;

            default:
                // Repairs and updates run Windows tools and are handled before the history is opened.
                return MachineResult.Invalid;
        }
    }

    private static bool IsKnown(ChangeEntry entry) =>
        TweakCatalog.Find(entry.TweakId) is { RequiresAdministrator: true } tweak &&
        entry.Before.Concat(entry.After).All(value =>
            tweak.Changes.Any(change => value.IsSameValue(change.KeyPath, change.ValueName)));
}

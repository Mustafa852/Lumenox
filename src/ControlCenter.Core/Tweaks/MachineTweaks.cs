using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.SystemTools;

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
    Partly = 27,

    /// <summary>Windows protects the value, also from administrators.</summary>
    Blocked = 28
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

    /// <summary>A single repair from <see cref="SystemTools.RepairTools"/>.</summary>
    Tool,

    /// <summary>One of the servers in <see cref="SystemTools.DnsServers"/> for one network card.</summary>
    Dns,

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

    public static MachineRequest Tool(string id) => new(MachineAction.Tool, [id]);

    /// <summary>The card first, then the server. Cards that also speak IPv6 need both, or Windows keeps asking the old one.</summary>
    public static MachineRequest Dns(Guid adapter, string provider, bool withIPv6) =>
        new(MachineAction.Dns, [adapter.ToString("N"), provider], withIPv6);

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
            MachineAction.Tool => ["tool", Ids[0]],
            MachineAction.Dns => ["dns", Ids[0], Ids[1], Enabled ? "ipv6" : "ipv4"],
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
            ["tool", var tool] when !restorePoint && RepairTools.IsHelperTool(tool) => Tool(tool),
            ["dns", var adapter, var provider, "ipv4" or "ipv6"] when !restorePoint && Guid.TryParseExact(adapter, "N", out var id)
                && DnsServers.IsChoice(provider) => Dns(id, provider, rest[3] == "ipv6"),
            ["update", var list] when list.Split(',') is { Length: <= UpdatePlan.MostAtOnce } ids
                && ids.All(id => UpdatePlan.IsProgramId(id) || UpdatePlan.IsDriverId(id)) => Update(ids, restorePoint),
            ["restore", var list] when !restorePoint && list.Split(',') is var ids && ids.All(IsMachineChange) => Restore(ids),
            _ => null
        };
    }

    /// <summary>A change of the server is in the same history, so it can be restored with everything else.</summary>
    private static bool IsMachineChange(string id) => id == DnsServers.ChangeId || IsMachineTweak(id);

    private static bool IsMachineTweak(string id) => TweakCatalog.Find(id) is { RequiresAdministrator: true };
}

/// <summary>The part of the elevated helper that does not depend on Windows.</summary>
public static class MachineTweakHost
{
    /// <param name="applyDns">Makes Windows use the server list that is in the registry now.</param>
    public static MachineResult Run(MachineRequest request, ChangeJournal journal, Func<bool> createRestorePoint,
        Action<Guid, bool, string>? applyDns = null)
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

        void Undo(ChangeEntry entry)
        {
            journal.Undo(entry);
            ApplyDns(entry);
        }

        void ApplyDns(ChangeEntry entry)
        {
            foreach (var value in entry.TweakId == DnsServers.ChangeId ? entry.Before : [])
            {
                var (adapter, isIPv6) = DnsServers.Owner(value.KeyPath)!.Value;
                applyDns?.Invoke(adapter, isIPv6, journal.Read(value.KeyPath, value.ValueName)?.Data as string ?? string.Empty);
            }
        }

        switch (request.Action)
        {
            case MachineAction.Dns:
                var values = DnsServers.Values(Guid.ParseExact(request.Ids[0], "N"), request.Ids[1], request.Enabled);
                if (!values.All(value => journal.HasKey(value.KeyPath)))
                {
                    return MachineResult.Invalid;
                }

                if (journal.Set(DnsServers.ChangeId, request.Ids[1] != DnsServers.Automatic, values
                        .Select(value => (value.KeyPath, DnsServers.ValueName, RegistryData.Text(value.Servers))).ToArray()) is { } made)
                {
                    try
                    {
                        ApplyDns(made);
                    }
                    catch
                    {
                        Undo(made);
                        throw;
                    }
                }

                return MachineResult.Done;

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
                    Undo(change);
                }

                return MachineResult.Done;

            case MachineAction.Restore:
                foreach (var entry in journal.Live().Where(entry => request.Ids.Any(id => ChangeJournal.IsFor(entry, id))))
                {
                    Undo(entry);
                }

                return MachineResult.Done;

            default:
                // Repairs and updates run Windows tools and are handled before the history is opened.
                return MachineResult.Invalid;
        }
    }

    private static bool IsKnown(ChangeEntry entry) => entry.TweakId == DnsServers.ChangeId
        ? entry.Before.Concat(entry.After).All(value =>
            DnsServers.Owner(value.KeyPath) is not null && value.ValueName == DnsServers.ValueName && DnsServers.IsList(value.ToData()))
        :
        TweakCatalog.Find(entry.TweakId) is { RequiresAdministrator: true } tweak &&
        entry.Before.Concat(entry.After).All(value =>
            tweak.Changes.Any(change => value.IsSameValue(change.KeyPath, change.ValueName)));
}

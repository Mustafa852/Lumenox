using System.Globalization;
using System.Text.RegularExpressions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Core.Computer;

/// <summary>Why an update is not ticked from the start.</summary>
public enum UpdateCaution
{
    None,

    /// <summary>The first number of the version changes, so settings or plug-ins may stop working.</summary>
    MajorVersion,

    /// <summary>winget only guesses which version is installed.</summary>
    VersionUnknown,

    /// <summary>Projects or data belong to exactly the installed version.</summary>
    VersionBound,

    /// <summary>A driver that works needs no update.</summary>
    Driver,

    /// <summary>Lumenox cannot install it at all.</summary>
    NotHere
}

/// <param name="Id">A winget package or the number Windows Update gives a driver.</param>
/// <param name="NeedsAdministrator">Installed for everyone on this computer.</param>
public sealed record UpdateChoice(string Id, string Name, string Installed, string Available, bool NeedsAdministrator, UpdateCaution Caution);

/// <summary>Turns what the sources answered into a list the user can choose from.</summary>
public static partial class UpdatePlan
{
    public const int MostAtOnce = 200;

    /// <summary>winget replaces itself here, which would end the whole run. The Microsoft Store keeps it up to date.</summary>
    private const string Winget = "Microsoft.AppInstaller";

    private static readonly string[] VersionBound =
        ["Unity.Unity.", "MongoDB.Server", "Oracle.MySQL", "MariaDB.Server", "PostgreSQL.PostgreSQL", "Microsoft.SQLServer"];

    /// <summary>What can be ticked without a second thought comes first.</summary>
    /// <param name="cards">So that nobody is offered an older graphics driver than the one in use.</param>
    public static IReadOnlyList<UpdateChoice> Build(OnlineAnswers answers, IReadOnlyList<GraphicsCard>? cards = null)
    {
        var programs = (answers.Programs ?? []).DistinctBy(program => program.Id, StringComparer.OrdinalIgnoreCase)
            .Select(program => new UpdateChoice(program.Id, program.Name, program.Installed, program.Available, program.MachineWide == true, Judge(program)));
        var drivers = (answers.WindowsUpdate ?? []).Where(offer => offer.CanInstall && cards?.Any(offer.IsOlderThan) != true).DistinctBy(offer => offer.Id)
            .Select(offer => new UpdateChoice(offer.Id!, offer.Title, string.Empty, string.Empty, true, UpdateCaution.Driver));
        return programs.Concat(drivers).OrderBy(choice => choice.Caution).ThenBy(choice => choice.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    /// <summary>Strict, because the elevated helper passes it on to winget: it can never look like an option.</summary>
    public static bool IsProgramId(string id) => id.Length <= 128 && ProgramId().IsMatch(id);

    public static bool IsDriverId(string id) => Guid.TryParseExact(id, "D", out _);

    private static UpdateCaution Judge(ProgramUpdate program) =>
        !IsProgramId(program.Id) || program.Id.Equals(Winget, StringComparison.OrdinalIgnoreCase) ? UpdateCaution.NotHere
        : VersionBound.Any(prefix => program.Id.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) ? UpdateCaution.VersionBound
        : program.Installed.StartsWith('<') || program.Installed.StartsWith('>') || !program.Installed.Any(char.IsAsciiDigit) ? UpdateCaution.VersionUnknown
        : Major(program.Installed) != Major(program.Available) ? UpdateCaution.MajorVersion
        : UpdateCaution.None;

    /// <summary>Null for years and build numbers, which say nothing about compatibility.</summary>
    private static int? Major(string version) =>
        int.TryParse(FirstNumber().Match(version).Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number < 1000 ? number : null;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_+-]*(\.[A-Za-z0-9_+-]+)+\z")]
    private static partial Regex ProgramId();

    [GeneratedRegex(@"\d+")]
    private static partial Regex FirstNumber();
}

public enum UpdateOutcome
{
    Waiting,
    Installing,
    Done,
    RestartNeeded,

    /// <summary>The installer reported success, but the old version is still the one Windows lists.</summary>
    Unchanged,
    InUse,
    NoNetwork,
    DiskFull,

    /// <summary>The downloaded file is not the one the maker registered. It was not opened.</summary>
    NotVerified,
    NotApplicable,
    Blocked,

    /// <summary>The installer refuses to run as administrator.</summary>
    NeedsNormalUser,
    RestartFirst,
    Busy,
    Cancelled,
    NoWinget,

    /// <summary>The user said no to the permission prompt.</summary>
    NotAllowed,

    /// <summary>The user stopped the run before its turn.</summary>
    Skipped,
    Failed,

    /// <summary>The file is on its way. Several are fetched at the same time.</summary>
    Downloading
}

/// <param name="Bytes">What has arrived so far, while downloading.</param>
public sealed record UpdateResult(UpdateOutcome Outcome, int Code = 0, long Bytes = 0)
{
    public bool IsFinal => Outcome is not (UpdateOutcome.Waiting or UpdateOutcome.Installing or UpdateOutcome.Downloading);

    public bool IsSuccess => Outcome is UpdateOutcome.Done or UpdateOutcome.RestartNeeded;

    /// <summary>
    /// Something in winget's surroundings was in the way, not the program: another installer, its own database in use
    /// (SQLite's "busy" and "locked") or its "internal error", which comes up when several of it run side by side.
    /// </summary>
    public bool IsWorthAnotherTry => Outcome == UpdateOutcome.Busy || unchecked((uint)Code) is 0x87AF0005 or 0x87AF0006 or 0x8A150001;

    /// <summary>winget's exit codes, from https://github.com/microsoft/winget-cli/blob/master/doc/windows/package-manager/winget/returnCodes.md.</summary>
    public static UpdateResult FromWinget(int code) => new(unchecked((uint)code) switch
    {
        0 => UpdateOutcome.Done,
        0x8A150109 or 0x8A15010B => UpdateOutcome.RestartNeeded,
        0x8A150101 or 0x8A150103 or 0x8A150111 => UpdateOutcome.InUse,
        0x8A150102 => UpdateOutcome.Busy,
        0x8A150105 => UpdateOutcome.DiskFull,
        0x8A150107 => UpdateOutcome.NoNetwork,
        0x8A15010A => UpdateOutcome.RestartFirst,
        0x8A15010C => UpdateOutcome.Cancelled,
        0x8A15010F => UpdateOutcome.Blocked,
        0x8A150011 => UpdateOutcome.NotVerified,
        0x8A150014 or 0x8A15002B or 0x8A150061 or 0x8A150068 => UpdateOutcome.NotApplicable,
        0x8A150056 => UpdateOutcome.NeedsNormalUser,
        _ => UpdateOutcome.Failed
    }, code);
}

/// <summary>Written by the elevated helper while it works, read by the window.</summary>
public sealed record UpdateProgress
{
    public DateTimeOffset StartedAt { get; init; }

    public Dictionary<string, UpdateResult> Results { get; init; } = new();
}

public interface ISoftwareInstaller
{
    /// <summary>Which of these programs are running, by id. One that cannot be located is not reported.</summary>
    Task<IReadOnlySet<string>> FindOpenAsync(IReadOnlyList<UpdateChoice> choices, CancellationToken cancellationToken = default);

    /// <param name="report">Hears when the download ends and the installation begins.</param>
    Task<UpdateResult> InstallAsUserAsync(string id, Action<UpdateResult> report);

    /// <summary>One permission prompt for all of them. Returns when the last one is over.</summary>
    Task<MachineResult> InstallAsAdministratorAsync(IReadOnlyList<string> ids, bool createRestorePoint);

    UpdateProgress? ReadAdministratorProgress();

    /// <summary>Lets the current installer finish and starts no other. Breaking one off could damage the program.</summary>
    void StopAdministrator();
}

/// <summary>
/// Works on a few updates at the same time. They only download side by side: winget itself lets one installer run at a time,
/// across all its processes, so two can never change Windows at once.
/// </summary>
public static class UpdateQueue
{
    public const int Lanes = 4;

    /// <returns>When all are over. The ones that were not begun before the stop are never reported.</returns>
    public static async Task RunAsync(IReadOnlyList<string> ids, int lanes, Func<bool> isStopped,
        Func<string, Action<UpdateResult>, Task<UpdateResult>> install, Action<string, UpdateResult> report)
    {
        var next = -1;
        var blocked = new System.Collections.Concurrent.ConcurrentQueue<(string Id, UpdateResult First)>();
        async Task<UpdateResult> OneAsync(string id)
        {
            report(id, new UpdateResult(UpdateOutcome.Downloading));
            try
            {
                return await install(id, stage => report(id, stage));
            }
            catch (Exception exception)
            {
                // One that cannot be started does not hold up the others.
                return new UpdateResult(UpdateOutcome.Failed, exception.HResult);
            }
        }

        async Task LaneAsync()
        {
            while (!isStopped() && Interlocked.Increment(ref next) is var index && index < ids.Count)
            {
                var result = await OneAsync(ids[index]);
                if (result.IsWorthAnotherTry)
                {
                    // It gets a second chance when everything here is quiet.
                    blocked.Enqueue((ids[index], result));
                    result = new UpdateResult(UpdateOutcome.Waiting);
                }

                report(ids[index], result);
            }
        }

        await Task.WhenAll(Enumerable.Range(0, lanes).Select(_ => LaneAsync()));
        foreach (var (id, first) in blocked)
        {
            report(id, isStopped() ? first : await OneAsync(id));
        }
    }
}

/// <summary>Installs the chosen updates, first those for the whole computer.</summary>
public sealed class UpdateRunner(ISoftwareInstaller installer, TimeSpan? pollEvery = null)
{
    private readonly TimeSpan _pollEvery = pollEvery ?? TimeSpan.FromMilliseconds(700);

    /// <returns>Anything but Done means that nothing was installed.</returns>
    public async Task<MachineResult> RunAsync(IReadOnlyList<UpdateChoice> choices, bool createRestorePoint,
        Action<string, UpdateResult> report, CancellationToken stop)
    {
        var results = new Dictionary<string, UpdateResult>();
        void Report(string id, UpdateResult result)
        {
            if (results.GetValueOrDefault(id) != result)
            {
                results[id] = result;
                report(id, result);
            }
        }

        foreach (var choice in choices)
        {
            Report(choice.Id, new UpdateResult(UpdateOutcome.Waiting));
        }

        var asUser = choices.Where(choice => !choice.NeedsAdministrator).Select(choice => choice.Id).ToList();
        var asAdministrator = choices.Where(choice => choice.NeedsAdministrator).Select(choice => choice.Id).ToArray();
        if (asAdministrator.Length > 0)
        {
            // Files may keep time less exactly than the clock does.
            var started = DateTimeOffset.Now.AddSeconds(-2);
            void Read()
            {
                if (installer.ReadAdministratorProgress() is { } progress && progress.StartedAt >= started)
                {
                    foreach (var id in asAdministrator)
                    {
                        if (progress.Results.TryGetValue(id, out var result))
                        {
                            Report(id, result);
                        }
                    }
                }
            }

            var work = installer.InstallAsAdministratorAsync(asAdministrator, createRestorePoint);
            MachineResult answer;
            using (stop.Register(installer.StopAdministrator))
            {
                while (await Task.WhenAny(work, Task.Delay(_pollEvery)) != work)
                {
                    Read();
                }

                answer = await work;
            }

            if (answer is MachineResult.RestorePointFailed or MachineResult.Busy)
            {
                return answer;
            }

            Read();
            foreach (var id in asAdministrator.Where(id => !results[id].IsFinal))
            {
                Report(id, new UpdateResult(answer == MachineResult.Declined ? UpdateOutcome.NotAllowed
                    : answer == MachineResult.Done && stop.IsCancellationRequested ? UpdateOutcome.Skipped
                    : UpdateOutcome.Failed));
            }

            asUser.AddRange(asAdministrator.Where(id => results[id].Outcome == UpdateOutcome.NeedsNormalUser));
        }

        await UpdateQueue.RunAsync(asUser, UpdateQueue.Lanes, () => stop.IsCancellationRequested, installer.InstallAsUserAsync, Report);
        foreach (var id in asUser.Where(id => !results[id].IsFinal || results[id].Outcome == UpdateOutcome.NeedsNormalUser && stop.IsCancellationRequested))
        {
            Report(id, new UpdateResult(UpdateOutcome.Skipped));
        }

        return MachineResult.Done;
    }
}

/// <summary>Finds the folder a program lives in from what its installer registered.</summary>
public static class InstallFolder
{
    /// <returns>Null when unknown, or when the folder holds more than this one program.</returns>
    public static string? Find(string? location, string? icon)
    {
        if (Usable(location) is { } folder)
        {
            return folder;
        }

        var file = icon?.Split(',')[0].Trim().Trim('"');
        return file is not null && file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && file.LastIndexOf('\\') is > 0 and var end
            ? Usable(file[..end])
            : null;
    }

    private static string? Usable(string? folder)
    {
        folder = folder?.Trim().Trim('"').TrimEnd('\\');
        // "C:\Program Files" alone would make every open program look like this one.
        return folder is { Length: > 3 } && folder[1] == ':' && folder.Split('\\', StringSplitOptions.RemoveEmptyEntries).Length >= 3
            && !folder[2..].StartsWith(@"\Windows\", StringComparison.OrdinalIgnoreCase)
                ? folder + "\\"
                : null;
    }
}

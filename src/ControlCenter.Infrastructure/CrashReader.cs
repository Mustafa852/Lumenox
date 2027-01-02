using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.Json;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Games;
using Microsoft.Win32;

namespace ControlCenter.Infrastructure;

/// <summary>Reads what Windows and the games themselves wrote down about crashes. Needs no administrator and changes nothing.</summary>
public sealed class CrashReader(IRegistryStore registry, string localData) : ICrashReader
{
    private const int MostEvents = 400;

    /// <summary>A driver in trouble writes several lines for one crash.</summary>
    private const int MostSystemEvents = 2000;
    private const int MostReports = 60;
    private const long LargestReport = 8 << 20;

    public Task<CrashRecords> ReadAsync(TimeSpan period, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var seen = SeenByWindows();
        var games = Steam().Concat(Epic()).Select(game => game with { Programs = ProgramsOf(game, seen) }).ToList();
        // What Windows itself took for a game; only used where no shop knows better.
        games.AddRange(seen.Where(game => !games.Any(known => game.Folder.StartsWith(known.Folder, StringComparison.OrdinalIgnoreCase))).ToArray());
        cancellationToken.ThrowIfCancellationRequested();

        var crashes = Crashes(period);
        crashes?.AddRange(UnrealReports(DateTimeOffset.Now - period, games));
        var events = SystemEvents(period);
        return new CrashRecords(crashes, events, games)
        {
            WindowsManagesPageFile = PageFile(), IsRecording = Recording(),
            EventsFrom = events is null ? null : events.Count >= MostSystemEvents ? events[^1].At : LogStart(DateTimeOffset.Now - period)
        };
    }, cancellationToken);

    private static List<CrashRecord>? Crashes(TimeSpan period) => Read("Application",
        $"*[System[(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)]{Within(period)}]",
        (record, at) =>
        {
            string? Text(int index) => index < record.Properties.Count
                && Convert.ToString(record.Properties[index].Value, CultureInfo.InvariantCulture) is { Length: > 0 } value ? value : null;
            if (Text(0) is not { } program)
            {
                return null;
            }

            return record.Id == 1002
                ? new CrashRecord(at, program, Text(5)) { Froze = true, IsGone = IsGone(Text(5)) }
                : new CrashRecord(at, program, Text(10), Text(3), Text(11), ErrorCodes.Parse(Text(6))) { IsGone = IsGone(Text(10)) };
        });

    private static bool IsGone(string? path) => path is not null && !File.Exists(path);

    /// <summary>The errors of the graphics drivers, as a part of a question to the System log.</summary>
    internal const string GraphicsErrors =
        "(Provider[@Name='nvlddmkm' or @Name='amdkmdag' or @Name='amduw23g' or @Name='amdwddmg' or @Name='igfx' or @Name='igfxn' or @Name='igfxCUIServiceN']"
        + " and (Level=1 or Level=2)) or (Provider[@Name='Display'] and EventID=4101)";

    private static List<SystemEvent>? SystemEvents(TimeSpan period)
    {
        var events = SystemLog(period);
        events?.AddRange(GraphicsStalls(period));
        return events;
    }

    /// <summary>Windows also writes down when it had to restart the driver in its own error reports, once per attempt to send them.</summary>
    private static IEnumerable<SystemEvent> GraphicsStalls(TimeSpan period) => (Read("Application",
            $"*[System[Provider[@Name='Windows Error Reporting'] and EventID=1001{Within(period)}] and EventData[Data='LiveKernelEvent']]",
            (record, at) => record.Properties.Count > 19 && ErrorCodes.Parse(Convert.ToString(record.Properties[5].Value, CultureInfo.InvariantCulture)) is 0x117 or 0x141
                ? Tuple.Create(at, Convert.ToString(record.Properties[19].Value, CultureInfo.InvariantCulture)) : null) ?? [])
        .GroupBy(item => item.Item2).Select(group => new SystemEvent(group.Min(item => item.Item1), SystemEventKind.GraphicsReset));

    private static List<SystemEvent>? SystemLog(TimeSpan period) => Read("System",
        "*[System[(" + GraphicsErrors + ")"
        + " or (Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2))"
        + " or (Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004)"
        + " or (Provider[@Name='Microsoft-Windows-Kernel-Power'] and EventID=41)"
        + $" or (Provider[@Name='disk'] and (EventID=7 or EventID=51))]{Within(period)}]",
        (record, at) => new SystemEvent(at, record.ProviderName switch
        {
            "Microsoft-Windows-WHEA-Logger" => SystemEventKind.HardwareError,
            "Microsoft-Windows-Resource-Exhaustion-Detector" => SystemEventKind.MemoryShortage,
            "Microsoft-Windows-Kernel-Power" => SystemEvent.AfterRestart(
                record.Properties.Count > 0 && record.Properties[0].Value is uint code ? code : 0),
            "disk" => SystemEventKind.DiskError,
            _ => SystemEventKind.GraphicsReset
        }), MostSystemEvents);

    /// <summary>The log throws its oldest lines away when it is full, and a new Windows starts with an empty one.</summary>
    private static DateTimeOffset? LogStart(DateTimeOffset asked)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName)) { BatchSize = 1 };
            using var first = reader.ReadEvent();
            return first?.TimeCreated is { } time ? time > asked ? time : asked : null;
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Within(TimeSpan period) =>
        $" and System[TimeCreated[timediff(@SystemTime) <= {((long)period.TotalMilliseconds).ToString(CultureInfo.InvariantCulture)}]]";

    /// <summary>Newest first. Null when Windows does not hand over the log.</summary>
    private static List<T>? Read<T>(string log, string query, Func<EventRecord, DateTimeOffset, T?> convert, int most = MostEvents)
        where T : class
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query) { ReverseDirection = true }) { BatchSize = 32 };
            var found = new List<T>();
            while (found.Count < most && reader.ReadEvent() is { } record)
            {
                using (record)
                {
                    if (record.TimeCreated is { } at && convert(record, at) is { } item)
                    {
                        found.Add(item);
                    }
                }
            }

            return found;
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private IEnumerable<CrashRecord> UnrealReports(DateTimeOffset since, IReadOnlyList<InstalledGame> games)
    {
        foreach (var (folder, project) in UnrealCrashFolders(localData, games)
            .SelectMany(item => Folders(item.Folder).Select(folder => (Folder: folder, item.Project)))
            .Where(item => item.Folder.LastWriteTimeUtc >= since.UtcDateTime)
            .OrderByDescending(item => item.Folder.LastWriteTimeUtc).Take(MostReports))
        {
            CrashRecord? crash = null;
            try
            {
                var file = new FileInfo(Path.Combine(folder.FullName, "CrashContext.runtime-xml"));
                if (file.Exists && file.Length <= LargestReport)
                {
                    crash = UnrealReport.Parse(File.ReadAllText(file.FullName), file.LastWriteTime, project);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }

            if (crash is not null)
            {
                yield return crash;
            }
        }
    }

    /// <summary>Most games write below the user's folder, some below their own.</summary>
    internal static IEnumerable<(string Folder, string Project)> UnrealCrashFolders(string localData, IEnumerable<InstalledGame> games) =>
        games.Where(game => game.SteamId is not null).Select(game => game.Folder).Prepend(localData)
            .SelectMany(Folders)
            .Select(folder => (Folder: Path.Combine(folder.FullName, "Saved", "Crashes"), Project: folder.Name))
            .Where(item => Directory.Exists(item.Folder));

    internal static IReadOnlyList<DirectoryInfo> Folders(string path)
    {
        try
        {
            return new DirectoryInfo(path).GetDirectories("*", new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private List<InstalledGame> Steam()
    {
        var games = new List<InstalledGame>();
        if (registry.Read(RegistryRoot.CurrentUser, @"Software\Valve\Steam", "SteamPath")?.Data is not string { Length: > 0 } steam)
        {
            return games;
        }

        steam = Path.GetFullPath(steam);
        var libraries = ReadText(Path.Combine(steam, "steamapps", "libraryfolders.vdf")) is { } list ? SteamFiles.Libraries(list) : [];
        foreach (var library in libraries.Append(steam).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var manifest in Files(Path.Combine(library, "steamapps"), "appmanifest_*.acf"))
            {
                if (ReadText(manifest) is { } text && SteamFiles.Game(text, library) is { } game)
                {
                    games.Add(game);
                }
            }
        }

        return games;
    }

    private static IEnumerable<InstalledGame> Epic()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        foreach (var file in Files(folder, "*.item"))
        {
            InstalledGame? game = null;
            try
            {
                if (ReadText(file) is { } text)
                {
                    using var json = JsonDocument.Parse(text);
                    if (json.RootElement.TryGetProperty("DisplayName", out var name) && name.GetString() is { Length: > 0 } title
                        && json.RootElement.TryGetProperty("InstallLocation", out var location) && location.GetString() is { Length: > 3 } path)
                    {
                        game = new InstalledGame(title, Path.GetFullPath(path));
                    }
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException or NotSupportedException)
            {
            }

            if (game is not null)
            {
                yield return game;
            }
        }
    }

    private static List<InstalledGame> SeenByWindows()
    {
        var games = new List<InstalledGame>();
        try
        {
            using var children = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (var child in children?.GetSubKeyNames() ?? [])
            {
                using var key = children!.OpenSubKey(child);
                // Windows also takes programs made with Java for games.
                if (key?.GetValue("MatchedExeFullPath") is string path && Path.GetDirectoryName(path) is { Length: > 3 } folder
                    && !Path.GetFileName(path).StartsWith("java", StringComparison.OrdinalIgnoreCase))
                {
                    games.Add(new InstalledGame(Path.GetFileNameWithoutExtension(path), folder) { IsGuess = true, Programs = [path] });
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
        }

        return games;
    }

    /// <summary>What Windows saw of a game, or the program of an Unreal game at its usual place.</summary>
    private static IReadOnlyList<string> ProgramsOf(InstalledGame game, IEnumerable<InstalledGame> seen)
    {
        var folder = game.Folder.TrimEnd('\\') + "\\";
        var unreal = Folders(game.Folder).Where(item => !item.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase))
            .SelectMany(item => new[] { "Win64", "WinGDK" }.SelectMany(platform => Files(Path.Combine(item.FullName, "Binaries", platform), "*-Shipping.exe")));
        return seen.SelectMany(item => item.Programs).Where(path => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase))
            .Concat(unreal).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private bool? Recording()
    {
        try
        {
            return registry.Read(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Services\WerSvc", "Start")?.Data is int start ? start != 4 : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private bool? PageFile()
    {
        try
        {
            return registry.Read(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles")?.Data
                is string[] files
                // "?:" lets Windows pick the disk, and sizes of 0 let it pick the size.
                ? files.Any(file => file.StartsWith("?:", StringComparison.Ordinal) || file.EndsWith(" 0 0", StringComparison.Ordinal))
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length <= LargestReport ? File.ReadAllText(path) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string[] Files(string folder, string pattern)
    {
        try
        {
            return Directory.Exists(folder) ? Directory.GetFiles(folder, pattern) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

/// <summary>
/// Reports that a crash was written down. Windows calls for its own log; the folders of Unreal games are
/// looked at once a minute, because such a game can close without Windows noticing.
/// </summary>
public sealed class CrashWatcher : IDisposable
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromMinutes(1);

    /// <summary>The report of the game is often finished a few seconds after the crash.</summary>
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(6);
    private readonly string _localData;
    private readonly Action _written;
    private readonly EventLogWatcher?[] _logs;
    private readonly Timer _look;
    private readonly Timer _settle;
    private DateTime _lastReport;

    /// <param name="written">Called on a background thread.</param>
    public CrashWatcher(string localData, Action written)
    {
        _localData = localData;
        _written = written;
        _lastReport = DateTime.UtcNow;
        _settle = new Timer(_ => _written());
        _look = new Timer(_ => Look(), null, LookEvery, LookEvery);
        _logs =
        [
            Watch("Application", "(Provider[@Name='Application Error'] and EventID=1000) or (Provider[@Name='Application Hang'] and EventID=1002)"),
            Watch("System", CrashReader.GraphicsErrors)
        ];
    }

    private EventLogWatcher? Watch(string log, string events)
    {
        EventLogWatcher? watcher = null;
        try
        {
            watcher = new EventLogWatcher(new EventLogQuery(log, PathType.LogName, $"*[System[{events}]]"));
            watcher.EventRecordWritten += OnWritten;
            watcher.Enabled = true;
            return watcher;
        }
        catch (Exception exception) when (exception is EventLogException or UnauthorizedAccessException)
        {
            watcher?.Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        foreach (var log in _logs)
        {
            log?.Dispose();
        }

        _look.Dispose();
        _settle.Dispose();
    }

    private void OnWritten(object? sender, EventRecordWrittenEventArgs e)
    {
        e.EventRecord?.Dispose();
        Report();
    }

    private void Look()
    {
        try
        {
            var newest = CrashReader.UnrealCrashFolders(_localData, [])
                .Select(item => Directory.GetLastWriteTimeUtc(item.Folder)).DefaultIfEmpty().Max();
            if (newest > _lastReport)
            {
                _lastReport = newest;
                Report();
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Tried again in a minute.
        }
    }

    private void Report()
    {
        try
        {
            _settle.Change(Settle, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // Lumenox is closing.
        }
    }
}

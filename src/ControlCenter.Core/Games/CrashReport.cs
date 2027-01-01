using System.Text.RegularExpressions;
using ControlCenter.Core.Computer;

namespace ControlCenter.Core.Games;

/// <summary>The likely reason. Two games never fail alike, so the page always calls it "likely".</summary>
public enum CrashCause
{
    Graphics,
    GraphicsMemory,
    OutOfMemory,
    Overlay,
    Runtime,
    AntiCheat,
    Disk,
    Hardware,

    /// <summary>The error happened inside the game: a fault of its own, a damaged file or a mod.</summary>
    Game,
    Frozen,

    /// <summary>It closes when the user goes to another window.</summary>
    AltTab,
    Unknown
}

public enum CrashFixKind
{
    /// <summary>Steam compares the files of the game and downloads the damaged ones again.</summary>
    VerifyFiles,

    /// <summary>Deletes prepared graphics data, which the driver builds again.</summary>
    ShaderCache,

    /// <summary>Updates the Microsoft Visual C++ runtime.</summary>
    Runtime,

    /// <summary>Puts the settings of an Unreal game aside, so that it starts with its own.</summary>
    GameSettings,

    /// <summary>Lets an Unreal game run in a window without an edge instead of taking the screen over.</summary>
    Borderless,

    /// <summary>Gives a game back the full screen optimizations of Windows that somebody switched off for it.</summary>
    FullscreenLayer
}

/// <param name="Recommended">Ticked from the start. Nothing runs before the user has agreed.</param>
/// <param name="Target">The Steam number, the settings folder or the program.</param>
public sealed record CrashFix(CrashFixKind Kind, bool Recommended, string? Target = null);

/// <param name="Evidence">What the cause is based on, so that the user can judge it.</param>
/// <param name="Advice">What only the user can do.</param>
public sealed record GameCrash(
    string Name, int Count, DateTimeOffset Last, CrashCause Cause, IReadOnlyList<Phrase> Evidence,
    IReadOnlyList<CrashFix> Fixes, IReadOnlyList<Phrase> Advice, PartLink? Link)
{
    /// <summary>Not installed any more, so there is nothing to do.</summary>
    public bool IsGone { get; init; }
}

/// <param name="IsComplete">False when Windows did not hand over a list. Then "no crashes" must not be claimed.</param>
/// <param name="Notes">What happened to the whole computer.</param>
public sealed record CrashSummary(bool IsComplete, IReadOnlyList<GameCrash> Games, IReadOnlyList<Phrase> Notes)
{
    /// <summary>Windows is not writing crashes down at the moment.</summary>
    public bool IsRecordingOff { get; init; }
}

/// <summary>Finds the crashes of games among all crashes and says what probably caused them.</summary>
public static partial class CrashReport
{
    private static readonly TimeSpan SameCrash = TimeSpan.FromMinutes(2);

    private static readonly string[] GameFolders =
    [
        @"\steamapps\common\", @"\Epic Games\", @"\GOG Games\", @"\GOG Galaxy\Games\", @"\XboxGames\", @"\Ubisoft Game Launcher\games\",
        @"\EA Games\", @"\Origin Games\", @"\Riot Games\", @"\Rockstar Games\"
    ];

    private static readonly string[] Launchers =
        [@"\Epic Games\Launcher\", @"\Epic Games\Epic Online Services\", @"\Rockstar Games\Launcher\", @"\Riot Games\Riot Client\", @"\steamapps\common\Steamworks Shared\"];

    /// <summary>Programs that draw over games, by the start of the file they load into them.</summary>
    private static readonly (string File, string Name)[] Overlays =
    [
        ("RTSSHooks", "RivaTuner / MSI Afterburner"), ("DiscordHook", "Discord"), ("gameoverlayrenderer", "Steam"), ("nvspcap", "NVIDIA"),
        ("EOSOVH", "Epic Games"), ("graphics-hook", "OBS"), ("medal-hook", "Medal"), ("owclient", "Overwolf"), ("ow-graphics-hook", "Overwolf"),
        ("fraps", "Fraps"), ("bdcam", "Bandicam"), ("ReShade", "ReShade")
    ];

    private static readonly string[] GraphicsModules =
        ["nvwgf2um", "nvoglv", "nvd3dum", "nvgpucomp", "nvlddmkm", "nvcuda", "atidxx", "atiumd", "atio6axx", "amdxx", "amdxc", "amdxn", "amdvlk", "igd", "igc", "igvk", "intelocl",
         "d3d9.", "d3d11.", "d3d12.", "d3d12core.", "dxgi.", "dxcore.", "vulkan-1."];

    private static readonly string[] AntiCheats = ["EasyAntiCheat", "BEService", "BEClient", "BattlEye", "vgc", "vgk", "PnkBstr", "mhyprot"];

    /// <summary>The same kind of program, by the name it runs under. Steam is left out, because its games need it.</summary>
    private static readonly Dictionary<string, string> OverlayPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Discord"] = "Discord", ["RTSS"] = "RivaTuner", ["MSIAfterburner"] = "MSI Afterburner", ["Overwolf"] = "Overwolf", ["Medal"] = "Medal",
        ["obs64"] = "OBS", ["bdcam"] = "Bandicam", ["fraps"] = "Fraps"
    };

    private static readonly string[] Runtimes = ["vcruntime", "msvcp", "concrt", "vccorlib"];

    /// <summary>Every crash of a game, with the name of the game.</summary>
    internal static IEnumerable<(string Name, CrashRecord Crash, InstalledGame? Installed)> Games(CrashRecords records)
    {
        var all = Merge(records.Crashes ?? []).Select(crash => (Crash: crash, Installed: FindGame(crash, records.Games))).ToArray();
        // One crash in the engine gives a game away; its other crashes may have happened in the driver.
        var programs = all.Where(item => IsGame(item.Crash, item.Installed)).Select(item => item.Crash.ProgramPath ?? item.Crash.Program)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return all.Where(item => programs.Contains(item.Crash.ProgramPath ?? item.Crash.Program))
            .Select(item => (item.Installed is { IsGuess: false } game ? game.Name : NameOf(item.Crash), item.Crash, item.Installed));
    }

    public static CrashSummary Build(CrashRecords records)
    {
        var events = records.Events ?? [];
        var games = Games(records)
            .GroupBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => Describe(group.Key, group.Select(item => item.Crash).ToArray(),
                group.Select(item => item.Installed).FirstOrDefault(game => game is not null), events, records.WindowsManagesPageFile))
            .OrderBy(game => game.IsGone).ThenByDescending(game => game.Last)
            .ToArray();

        var notes = new List<Phrase>();
        void Note(SystemEventKind kind, string key)
        {
            if (events.Count(item => item.Kind == kind) is > 0 and var count)
            {
                notes.Add(new Phrase(key, count, DateOnly.FromDateTime(events.Where(item => item.Kind == kind).Max(item => item.At).LocalDateTime)));
            }
        }

        Note(SystemEventKind.SuddenRestart, "Crash.Note.Restart");
        Note(SystemEventKind.GraphicsReset, "Crash.Note.Graphics");
        Note(SystemEventKind.GraphicsStop, "Crash.Note.GraphicsStop");
        Note(SystemEventKind.HardwareError, "Crash.Note.Hardware");
        Note(SystemEventKind.MemoryShortage, "Crash.Note.Memory");
        Note(SystemEventKind.DiskError, "Crash.Note.Disk");
        return new CrashSummary(records.Crashes is not null && records.Events is not null && records.IsRecording != false, games, notes)
        {
            IsRecordingOff = records.IsRecording == false
        };
    }

    /// <summary>The running programs that draw over games.</summary>
    /// <param name="running">Names of processes.</param>
    public static IReadOnlyList<string> OverlaysAmong(IEnumerable<string> running) =>
        running.Select(name => OverlayPrograms.GetValueOrDefault(name)).OfType<string>().Distinct().Order().ToArray();

    /// <summary>
    /// For a game the user says closes with Alt+Tab. That often leaves no record, so this looks at what is known to cause it.
    /// </summary>
    /// <param name="mode">Null when the game does not say how it fills the screen.</param>
    public static GameCrash ForSwitching(InstalledGame game, CrashRecords records, ScreenMode? mode, IReadOnlyList<string> overlays)
    {
        var known = Build(records).Games.FirstOrDefault(item => item.Name.Equals(game.Name, StringComparison.OrdinalIgnoreCase));
        var evidence = new List<Phrase>();
        if (mode is not null)
        {
            evidence.Add(new Phrase($"AltTab.Mode.{mode}"));
        }

        if (overlays.Count > 0)
        {
            evidence.Add(new Phrase("AltTab.Overlays", string.Join(", ", overlays)));
        }

        if (known is not null)
        {
            evidence.Add(new Phrase("AltTab.Recorded", known.Count, new Phrase($"Crash.Cause.{known.Cause}.Title")));
            evidence.AddRange(known.Evidence);
        }
        else
        {
            evidence.Add(new Phrase(records.Crashes is null || records.IsRecording == false ? "AltTab.NotReadable" : "AltTab.NoRecord"));
        }

        var fixes = new List<CrashFix>();
        AddScreenFixes(fixes, ProjectIn(game), game.Programs, true);
        foreach (var fix in known?.Fixes ?? [])
        {
            if (fixes.All(item => item.Kind != fix.Kind))
            {
                fixes.Add(fix);
            }
        }

        if (game.SteamId is { } id && fixes.All(fix => fix.Kind != CrashFixKind.VerifyFiles))
        {
            fixes.Add(new CrashFix(CrashFixKind.VerifyFiles, false, id));
        }

        var advice = new List<Phrase>
        {
            new(mode switch
            {
                ScreenMode.Exclusive => "AltTab.Advice.Exclusive",
                null => "AltTab.Advice.Borderless",
                _ => "AltTab.Advice.NotScreen"
            }),
            overlays.Count > 0 ? new Phrase("AltTab.Advice.Overlays", string.Join(", ", overlays)) : new Phrase("AltTab.Advice.OtherOverlays"),
            new("AltTab.Advice.Driver")
        };
        // A reason that was written down says more than what is true of Alt+Tab in general.
        if (known?.Cause is not (null or CrashCause.AltTab or CrashCause.Unknown or CrashCause.Game or CrashCause.Frozen))
        {
            advice.InsertRange(0, known.Advice);
        }

        return new GameCrash(game.Name, known?.Count ?? 0, known?.Last ?? default, CrashCause.AltTab, evidence, fixes, advice, known?.Link ?? new PartLink("Game.Link.Computer", "page:Computer"));
    }

    /// <summary>The project of an Unreal game, read from where its program lies.</summary>
    public static string? ProjectIn(InstalledGame game) =>
        game.Programs.Select(program => ProjectFolder().Match(program)).FirstOrDefault(match => match.Success)?.Groups[1].Value;

    private static void AddScreenFixes(List<CrashFix> fixes, string? project, IEnumerable<string> programs, bool recommended)
    {
        if (project is not null)
        {
            fixes.Add(new CrashFix(CrashFixKind.Borderless, recommended, project));
        }

        fixes.AddRange(programs.Distinct(StringComparer.OrdinalIgnoreCase).Select(program => new CrashFix(CrashFixKind.FullscreenLayer, recommended, program)));
    }

    /// <summary>The cause of one crash and what points to it.</summary>
    public static (CrashCause Cause, Phrase? Evidence) Judge(CrashRecord crash, IReadOnlyList<SystemEvent> events)
    {
        bool Near(SystemEventKind kind, int minutes) =>
            events.Any(item => item.Kind == kind && item.At >= crash.At.AddMinutes(-minutes) && item.At <= crash.At.AddMinutes(1));
        bool IsModule(IEnumerable<string> names) =>
            crash.Module is { } module && names.Any(name => module.StartsWith(name, StringComparison.OrdinalIgnoreCase));

        if (crash.Report is { } report)
        {
            if (VideoMemory().IsMatch(report))
            {
                return (CrashCause.GraphicsMemory, null);
            }

            if (DeviceLost().IsMatch(report))
            {
                return (CrashCause.Graphics, null);
            }

            if (Memory().IsMatch(report))
            {
                return (CrashCause.OutOfMemory, null);
            }
        }

        if (crash.RanOutOfMemory || crash.Code is 0xC0000017 or 0xC000012D or 0xE0000008)
        {
            return (CrashCause.OutOfMemory, null);
        }

        // Windows and the driver saw it happen: stronger than the name of a file.
        if (crash.LostGraphics || crash.Code is 0x887A0005 or 0x887A0006 or 0x887A0007 or 0x887A0020)
        {
            return (CrashCause.Graphics, null);
        }

        if (Near(SystemEventKind.GraphicsReset, 2))
        {
            return (CrashCause.Graphics, new Phrase("Crash.Evidence.Graphics"));
        }

        if (Near(SystemEventKind.MemoryShortage, 10))
        {
            return (CrashCause.OutOfMemory, new Phrase("Crash.Evidence.Memory"));
        }

        if (Overlays.FirstOrDefault(overlay => IsModule([overlay.File])) is { Name: { } name })
        {
            return (CrashCause.Overlay, new Phrase("Crash.Evidence.Overlay", name));
        }

        if (crash.Code is 0xC0000006 || Near(SystemEventKind.DiskError, 5))
        {
            return (CrashCause.Disk, null);
        }

        if (crash.Code is 0xC000001D || Near(SystemEventKind.HardwareError, 10))
        {
            return (CrashCause.Hardware, null);
        }

        return IsModule(GraphicsModules) ? (CrashCause.Graphics, null)
            : IsModule(AntiCheats) || AntiCheats.Any(item => crash.Program.StartsWith(item, StringComparison.OrdinalIgnoreCase)) ? (CrashCause.AntiCheat, null)
            : IsModule(Runtimes) || crash.Code is 0xC0000135 or 0xC0000139 or 0xC000007B ? (CrashCause.Runtime, null)
            : crash.Froze ? (CrashCause.Frozen, null)
            : crash.Report is not null || IsKnown(crash.Module) ? (CrashCause.Game, null)
            : (CrashCause.Unknown, null);
    }

    public static bool IsGame(CrashRecord crash, InstalledGame? installed) =>
        crash.Project is not null
        || (!Launchers.Any(folder => crash.ProgramPath?.Contains(folder, StringComparison.OrdinalIgnoreCase) == true)
            && (installed is not null
                || GameFolders.Any(folder => crash.ProgramPath?.Contains(folder, StringComparison.OrdinalIgnoreCase) == true)
                || crash.Module?.Equals("UnityPlayer.dll", StringComparison.OrdinalIgnoreCase) == true
                || crash.Program.EndsWith("-Shipping.exe", StringComparison.OrdinalIgnoreCase)));

    /// <summary>The name of the folder in which an Unreal game keeps its settings. Null for other games.</summary>
    public static string? ProjectOf(CrashRecord crash) =>
        crash.Project ?? (crash.ProgramPath is { } path && ProjectFolder().Match(path) is { Success: true } match ? match.Groups[1].Value : null);

    private static GameCrash Describe(
        string name, IReadOnlyList<CrashRecord> crashes, InstalledGame? installed, IReadOnlyList<SystemEvent> events, bool? windowsManagesPageFile)
    {
        var last = crashes.MaxBy(crash => crash.At)!;
        // What happens most often is what has to be solved; between equals the latest counts.
        var main = crashes.Select(crash => (Crash: crash, Verdict: Judge(crash, events)))
            .GroupBy(item => item.Verdict.Cause)
            .OrderBy(group => group.Key == CrashCause.Unknown).ThenByDescending(group => group.Count()).ThenByDescending(group => group.Max(item => item.Crash.At))
            .First();
        var cause = main.Key;

        var evidence = new List<Phrase>();
        var switched = crashes.Where(crash => crash.SecondsAfterSwitch is not null).ToArray();
        if (switched.Length > 0)
        {
            evidence.Add(new Phrase("Crash.Evidence.Switch", switched.MaxBy(crash => crash.At)!.SecondsAfterSwitch!, switched.Length));
            // A name of a file inside the game says less than what the user did just before.
            if (cause is CrashCause.Unknown or CrashCause.Game && switched.Length * 2 >= crashes.Count)
            {
                cause = CrashCause.AltTab;
            }
        }

        if (main.Select(item => item.Crash.Report).FirstOrDefault(report => report is not null) is { } report)
        {
            evidence.Add(new Phrase("Crash.Evidence.Report", report.Length > 180 ? report[..180] + "…" : report));
        }

        evidence.AddRange(main.Select(item => item.Verdict.Evidence).OfType<Phrase>().DistinctBy(phrase => phrase.Key));
        evidence.AddRange(crashes.Where(crash => IsKnown(crash.Module)).GroupBy(crash => (Module: crash.Module!.ToLowerInvariant(), crash.Code))
            .OrderByDescending(group => group.Count()).Take(2)
            .Select(group => group.Key.Code is { } code
                ? new Phrase("Crash.Evidence.Module", group.First().Module!, code.ToString("X8"), group.Count())
                : new Phrase("Crash.Evidence.ModuleOnly", group.First().Module!, group.Count())));
        if (crashes.Max(crash => crash.GpuTemperature) is { } degrees)
        {
            evidence.Add(new Phrase("Crash.Evidence.Heat", degrees));
        }

        if (crashes.Count(crash => crash.Froze) is > 0 and var frozen)
        {
            evidence.Add(new Phrase("Crash.Evidence.Frozen", frozen));
        }

        if (crashes.All(crash => crash.IsGone))
        {
            return new GameCrash(name, crashes.Count, last.At, cause, evidence, [], [new Phrase("Crash.Advice.Gone")], null) { IsGone = true };
        }

        var fixes = new List<CrashFix>();
        var advice = new List<Phrase> { new($"Crash.Advice.{cause}") };
        if (switched.Length > 0 || cause is CrashCause.Graphics or CrashCause.Frozen or CrashCause.Unknown)
        {
            AddScreenFixes(fixes, crashes.Select(ProjectOf).FirstOrDefault(project => project is not null),
                crashes.Select(crash => crash.ProgramPath).OfType<string>(), switched.Length > 0);
        }

        if (cause is CrashCause.Graphics or CrashCause.GraphicsMemory)
        {
            fixes.Add(new CrashFix(CrashFixKind.ShaderCache, true));
        }

        if (cause is CrashCause.Runtime)
        {
            fixes.Add(new CrashFix(CrashFixKind.Runtime, true));
        }

        if (cause is not (CrashCause.Overlay or CrashCause.Hardware or CrashCause.OutOfMemory))
        {
            if (installed?.SteamId is { } id)
            {
                fixes.Add(new CrashFix(CrashFixKind.VerifyFiles, cause is not (CrashCause.Graphics or CrashCause.GraphicsMemory or CrashCause.AltTab), id));
            }
            else
            {
                advice.Add(new Phrase("Crash.Advice.Verify"));
            }
        }

        if (cause is CrashCause.Game or CrashCause.GraphicsMemory or CrashCause.Graphics or CrashCause.Frozen or CrashCause.AltTab or CrashCause.Unknown
            && crashes.Select(ProjectOf).FirstOrDefault(project => project is not null) is { } settings)
        {
            fixes.Add(new CrashFix(CrashFixKind.GameSettings, false, settings));
        }

        var link = cause switch
        {
            CrashCause.Graphics or CrashCause.Disk or CrashCause.AltTab => new PartLink("Game.Link.Computer", "page:Computer"),
            CrashCause.Hardware => new PartLink("Crash.Link.Hardware", "page:Hardware"),
            _ => null
        };
        if (cause is CrashCause.OutOfMemory or CrashCause.GraphicsMemory && windowsManagesPageFile == false)
        {
            advice.Add(new Phrase("Crash.Advice.PageFile"));
            link = new PartLink("Crash.Link.PageFile", "SystemPropertiesPerformance.exe");
        }

        return new GameCrash(name, crashes.Count, last.At, cause, evidence, fixes, advice, link);
    }

    /// <summary>The game and Windows often note the same crash. What the game says is more precise.</summary>
    private static IEnumerable<CrashRecord> Merge(IReadOnlyList<CrashRecord> crashes)
    {
        var reports = crashes.Where(crash => crash.Project is not null).ToArray();
        bool Same(CrashRecord windows, CrashRecord report) => (windows.At - report.At).Duration() <= SameCrash
            && (windows.Program.Equals(report.Program, StringComparison.OrdinalIgnoreCase) || ProjectOf(windows) == report.Project);

        foreach (var report in reports)
        {
            yield return crashes.FirstOrDefault(crash => crash.Project is null && Same(crash, report)) is { } twin
                ? report with
                {
                    ProgramPath = twin.ProgramPath ?? report.ProgramPath, Code = twin.Code,
                    Module = report.Module ?? twin.Module, ModulePath = twin.ModulePath,
                    SecondsAfterSwitch = twin.SecondsAfterSwitch ?? report.SecondsAfterSwitch
                }
                : report;
        }

        foreach (var crash in crashes.Where(crash => crash.Project is null && !reports.Any(report => Same(crash, report))))
        {
            yield return crash;
        }
    }

    private static InstalledGame? FindGame(CrashRecord crash, IReadOnlyList<InstalledGame> games)
    {
        InstalledGame? At(string? path) => path is null ? null : games
            .Where(game => path.StartsWith(game.Folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).MaxBy(game => game.Folder.Length);
        return At(crash.ProgramPath) ?? At(crash.ModulePath)
            // The report of an Unreal game names only its project, which is a folder inside the game.
            ?? (crash.Project is { } project
                ? games.FirstOrDefault(game => Path.GetFileName(game.Folder.TrimEnd('\\')).Replace(" ", "").Equals(project, StringComparison.OrdinalIgnoreCase)
                    || game.Name.Replace(" ", "").Equals(project, StringComparison.OrdinalIgnoreCase))
                : null);
    }

    private static string NameOf(CrashRecord crash)
    {
        foreach (var folder in GameFolders)
        {
            if (crash.ProgramPath?.IndexOf(folder, StringComparison.OrdinalIgnoreCase) is >= 0 and var start
                && crash.ProgramPath[(start + folder.Length)..].Split('\\') is { Length: > 1 } rest)
            {
                return rest[0];
            }
        }

        return crash.Project ?? Regex.Replace(crash.Program, @"(-Win64-Shipping|-WinGDK-Shipping)?\.exe$", string.Empty, RegexOptions.IgnoreCase);
    }

    private static bool IsKnown(string? module) => !string.IsNullOrWhiteSpace(module) && !module.Equals("unknown", StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"out of video memory|video memory exhausted|VK_ERROR_OUT_OF_DEVICE_MEMORY", RegexOptions.IgnoreCase)]
    private static partial Regex VideoMemory();

    [GeneratedRegex(@"D3D device (being )?lost|DXGI_ERROR_(DEVICE|DRIVER)|DEVICE_(HUNG|REMOVED|RESET|LOST)|GPU (has )?crash", RegexOptions.IgnoreCase)]
    private static partial Regex DeviceLost();

    [GeneratedRegex(@"(ran )?out of memory|E_OUTOFMEMORY|paging file is too small", RegexOptions.IgnoreCase)]
    private static partial Regex Memory();

    [GeneratedRegex(@"\\([^\\]+)\\Binaries\\(?:Win64|WinGDK)\\", RegexOptions.IgnoreCase)]
    private static partial Regex ProjectFolder();
}

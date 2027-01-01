using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ControlCenter.Core.Games;

/// <summary>One program that closed by itself or stopped answering, as Windows or the game wrote it down.</summary>
/// <param name="Program">The file name, such as "Ships.exe".</param>
/// <param name="Module">The file the error happened in. Null when Windows does not know.</param>
public sealed record CrashRecord(
    DateTimeOffset At, string Program, string? ProgramPath, string? Module = null, string? ModulePath = null, uint? Code = null)
{
    /// <summary>It stopped answering and was closed.</summary>
    public bool Froze { get; init; }

    /// <summary>What the game's own crash report says.</summary>
    public string? Report { get; init; }

    /// <summary>The program is not on this computer any more.</summary>
    public bool IsGone { get; init; }

    public bool RanOutOfMemory { get; init; }

    public bool LostGraphics { get; init; }

    /// <summary>The name an Unreal game gives its folder of settings and reports.</summary>
    public string? Project { get; init; }

    /// <summary>The user had just gone to another window, for example with Alt+Tab. Null when that is not known.</summary>
    public int? SecondsAfterSwitch { get; init; }

    /// <summary>The highest temperature of the graphics card in the minute before. Null when it was not measured.</summary>
    public int? GpuTemperature { get; init; }
}

public enum SystemEventKind
{
    /// <summary>The graphics driver stopped and was started again, or reported an error.</summary>
    GraphicsReset,

    /// <summary>Windows itself warned that memory was running out.</summary>
    MemoryShortage,

    /// <summary>The processor, memory or a slot reported an error.</summary>
    HardwareError,
    DiskError,

    /// <summary>The computer went off without shutting down. A power cut looks the same.</summary>
    SuddenRestart,

    /// <summary>Windows stopped with a blue screen because the graphics driver did not come back.</summary>
    GraphicsStop
}

public sealed record SystemEvent(DateTimeOffset At, SystemEventKind Kind)
{
    /// <summary>The highest temperature of the graphics card in the minute before. Null when it was not measured.</summary>
    public int? GpuTemperature { get; init; }

    /// <param name="code">What Windows stopped with, zero when it did not stop itself.</param>
    public static SystemEventKind AfterRestart(uint code) =>
        code is 0x113 or 0x116 or 0x117 or 0x119 or 0xEA or 0x10E ? SystemEventKind.GraphicsStop : SystemEventKind.SuddenRestart;
}

/// <param name="SteamId">Null when the game does not come from Steam.</param>
public sealed record InstalledGame(string Name, string Folder, string? SteamId = null)
{
    /// <summary>Only Windows takes it for a game, and the name is the one of its file.</summary>
    public bool IsGuess { get; init; }

    /// <summary>The programs of the game that were seen, with their paths. May be empty.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];
}

/// <summary>A list that could not be read is null, never empty.</summary>
public sealed record CrashRecords(
    IReadOnlyList<CrashRecord>? Crashes, IReadOnlyList<SystemEvent>? Events, IReadOnlyList<InstalledGame> Games)
{
    /// <summary>How far back the events reach. Before that, nothing is known. Null when unknown.</summary>
    public DateTimeOffset? EventsFrom { get; init; }

    /// <summary>False when the service that writes crashes down is switched off, so newer ones are missing. Null when unknown.</summary>
    public bool? IsRecording { get; init; }

    /// <summary>False when somebody fixed the size of the page file or switched it off. Null when unknown.</summary>
    public bool? WindowsManagesPageFile { get; init; }
}

public interface ICrashReader
{
    /// <summary>Changes nothing and sends nothing.</summary>
    Task<CrashRecords> ReadAsync(TimeSpan period, CancellationToken cancellationToken = default);
}

/// <summary>The report an Unreal Engine game writes when it crashes. It also names the user and the computer; those are not read.</summary>
public static partial class UnrealReport
{
    /// <returns>Null for a file that is damaged or describes no crash.</returns>
    public static CrashRecord? Parse(string xml, DateTimeOffset at, string project)
    {
        XElement root;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            root = XElement.Load(reader);
        }
        catch (XmlException)
        {
            return null;
        }

        string Value(string name) => root.Descendants(name).FirstOrDefault()?.Value.Trim() ?? string.Empty;
        var type = Value("CrashType");
        if (type is "Ensure" or "Stall")
        {
            // Noted by the developers; the game went on.
            return null;
        }

        var message = Spaces().Replace(Value("ErrorMessage"), " ");
        var program = Value("ExecutableName");
        var module = Value("PCallStack") is { Length: > 0 } stack ? stack.Split([' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)[0] : null;
        return new CrashRecord(at, program.Length > 0 ? program + ".exe" : project, null, module is null or "Unknown" ? null : module)
        {
            Project = project,
            Report = message.Length > 0 ? message : null,
            Froze = type is "Hang",
            LostGraphics = type is "GPUCrash",
            RanOutOfMemory = type is "OutOfMemory" || Value("MemoryStats.bIsOOM") is "1" or "true"
        };
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>The small text files in which Steam keeps its library.</summary>
public static partial class SteamFiles
{
    public static IReadOnlyList<string> Libraries(string text) =>
        Pair().Matches(text).Where(match => match.Groups[1].Value == "path").Select(match => Unescape(match.Groups[2].Value)).ToArray();

    public static InstalledGame? Game(string manifest, string library)
    {
        // The first value of each name belongs to the game; later ones belong to its parts.
        string? Value(string name) => Pair().Matches(manifest).FirstOrDefault(match => match.Groups[1].Value.Equals(name, StringComparison.OrdinalIgnoreCase))
            is { } match ? Unescape(match.Groups[2].Value) : null;
        return Value("appid") is { } id && IsId(id) && Value("name") is { Length: > 0 } name && Value("installdir") is { Length: > 0 } folder
            && folder.IndexOfAny(['/', '\\', ':']) < 0 && folder is not ".."
                ? new InstalledGame(name, Path.Combine(library, "steamapps", "common", folder), id)
                : null;
    }

    /// <summary>It ends up in an address that Windows opens, so nothing but a number will do.</summary>
    public static bool IsId(string id) => id.Length is > 0 and <= 10 && id.All(char.IsAsciiDigit);

    private static string Unescape(string value) => value.Replace(@"\\", @"\").Replace("\\\"", "\"");

    [GeneratedRegex("""
        "([^"]+)"\s+"((?:[^"\\]|\\.)*)"
        """)]
    private static partial Regex Pair();
}

/// <summary>Numbers Windows gives to errors.</summary>
public static class ErrorCodes
{
    public static uint? Parse(string? text) => uint.TryParse(
        text?.StartsWith("0x", StringComparison.OrdinalIgnoreCase) == true ? text[2..] : text,
        NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code) ? code : null;
}

using System.Text;
using System.Text.Json;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Games;

/// <summary>How a game fills the screen. The numbers are those of the Unreal Engine.</summary>
public enum ScreenMode
{
    /// <summary>The game takes the screen over, and Windows has to take it back when the user switches to another window.</summary>
    Exclusive = 0,

    /// <summary>A window without an edge, as large as the screen.</summary>
    Borderless = 1,
    Window = 2
}

/// <param name="Place">The section and the name, such as "/Script/Engine.GameUserSettings|FullscreenMode".</param>
public sealed record ScreenValue(string Place, string Value);

/// <summary>Something Lumenox changed for one game, with what was there before.</summary>
/// <param name="Target">The project of an Unreal game or the path of a program.</param>
public sealed record ScreenChange(CrashFixKind Kind, string Title, string Target, IReadOnlyList<ScreenValue> Old, string? Written = null);

/// <summary>
/// Makes a game easier to leave with Alt+Tab. What was there before is saved first, and only the lines about the
/// screen are changed, so that everything else the user has set stays.
/// </summary>
/// <param name="localData">The folder in which Unreal games keep their data.</param>
public sealed class GameScreen(IRegistryStore registry, string localData, string storePath)
{
    private const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private const string LayerOff = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
    private const long LargestFile = 1 << 20;
    private static readonly string[] Names = ["FullscreenMode", "LastConfirmedFullscreenMode", "PreferredFullscreenMode"];
    private List<ScreenChange>? _changes;

    public IReadOnlyList<ScreenChange> Changes => _changes ??= Load();

    /// <summary>Null for a game that is not made with Unreal or does not say.</summary>
    public ScreenMode? ModeOf(string project)
    {
        if (FileOf(project) is not { } file || Read(file) is not { } text)
        {
            return null;
        }

        var modes = Values(text.Content).Where(value => value.Place.EndsWith("|" + Names[0], StringComparison.OrdinalIgnoreCase)).Select(value => value.Value).ToArray();
        return modes.Contains("0") ? ScreenMode.Exclusive : modes.Contains("1") ? ScreenMode.Borderless : modes.Contains("2") ? ScreenMode.Window : null;
    }

    /// <summary>Somebody switched off the part of Windows that lets a full screen game share the screen.</summary>
    public bool IsLayerOff(string program) =>
        registry.Read(RegistryRoot.CurrentUser, Layers, program)?.Data is string value && Words(value).Contains(LayerOff, StringComparer.OrdinalIgnoreCase);

    public bool CanChange(CrashFixKind kind, string target) => kind switch
    {
        CrashFixKind.Borderless => ModeOf(target) == ScreenMode.Exclusive,
        CrashFixKind.FullscreenLayer => IsLayerOff(target),
        _ => false
    };

    public void Change(CrashFixKind kind, string title, string target)
    {
        if (!CanChange(kind, target))
        {
            throw new InvalidOperationException($"Nothing to change: {target}");
        }

        if (kind == CrashFixKind.Borderless)
        {
            var file = FileOf(target)!;
            var text = Read(file)!.Value;
            var old = Values(text.Content).Where(value => value.Value == "0").ToArray();
            var changed = Replace(text.Content, old.ToDictionary(value => value.Place, _ => "1", StringComparer.OrdinalIgnoreCase));
            Keep(new ScreenChange(kind, title, target, old), () => Write(file, changed, text.Encoding));
        }
        else
        {
            var old = (string)registry.Read(RegistryRoot.CurrentUser, Layers, target)!.Data;
            var rest = string.Join(' ', Words(old).Where(word => !word.Equals(LayerOff, StringComparison.OrdinalIgnoreCase)));
            var written = rest is "~" ? string.Empty : rest;
            Keep(new ScreenChange(kind, title, target, [new ScreenValue(target, old)], written), () => WriteLayer(target, written));
        }
    }

    public void Undo(ScreenChange change)
    {
        if (change.Kind == CrashFixKind.Borderless)
        {
            // A game that is gone has nothing left to put back.
            if (FileOf(change.Target) is { } file && Read(file) is { } text)
            {
                Write(file, Replace(text.Content, change.Old.ToDictionary(value => value.Place, value => value.Value, StringComparer.OrdinalIgnoreCase)), text.Encoding);
            }
        }
        else
        {
            var now = registry.Read(RegistryRoot.CurrentUser, Layers, change.Target)?.Data as string ?? string.Empty;
            // Something else may have been set for the program since; that stays.
            if (now == change.Written)
            {
                WriteLayer(change.Target, change.Old[0].Value);
            }
            else if (!IsLayerOff(change.Target))
            {
                WriteLayer(change.Target, $"{(now.StartsWith('~') ? now : ("~ " + now).TrimEnd())} {LayerOff}");
            }
        }

        Save(Except(change));
    }

    private void WriteLayer(string program, string value)
    {
        if (value.Length == 0)
        {
            registry.DeleteValue(RegistryRoot.CurrentUser, Layers, program);
        }
        else
        {
            registry.Write(RegistryRoot.CurrentUser, Layers, program, RegistryData.Text(value));
        }
    }

    /// <summary>The note comes first: a change that is interrupted can then still be taken back.</summary>
    private void Keep(ScreenChange change, Action apply)
    {
        var before = Except(change);
        Save([.. before, change]);
        try
        {
            apply();
        }
        catch
        {
            Save(before);
            throw;
        }
    }

    private List<ScreenChange> Except(ScreenChange change) =>
        Changes.Where(item => item.Kind != change.Kind || !item.Target.Equals(change.Target, StringComparison.OrdinalIgnoreCase)).ToList();

    private void Save(List<ScreenChange> changes)
    {
        AtomicFile.WriteAllText(storePath, JsonSerializer.Serialize(changes));
        _changes = changes;
    }

    private List<ScreenChange> Load()
    {
        try
        {
            return File.Exists(storePath)
                ? (JsonSerializer.Deserialize<List<ScreenChange>>(File.ReadAllText(storePath)) ?? []).Where(change => change is { Target: not null, Title: not null, Old: not null }).ToList()
                : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>The file the game wrote last; the folder is named after the platform and differs between versions of the engine.</summary>
    private string? FileOf(string project)
    {
        if (!GameSettingsFolder.IsName(project))
        {
            return null;
        }

        try
        {
            var folder = new DirectoryInfo(Path.Combine(localData, project, "Saved", "Config"));
            return folder.Exists
                ? folder.GetDirectories("Win*").Select(platform => new FileInfo(Path.Combine(platform.FullName, "GameUserSettings.ini")))
                    .Where(file => file.Exists && file.Length <= LargestFile).MaxBy(file => file.LastWriteTimeUtc)?.FullName
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static (string Content, Encoding Encoding)? Read(string file)
    {
        try
        {
            var bytes = File.ReadAllBytes(file);
            // Without a mark every byte is kept as it is, whatever the game wrote.
            var encoding = bytes is [0xFF, 0xFE, ..] ? Encoding.Unicode : Encoding.Latin1;
            return (encoding.GetString(bytes), encoding);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Write(string file, string content, Encoding encoding)
    {
        var temporary = file + ".lumenox";
        File.WriteAllBytes(temporary, encoding.GetBytes(content));
        try
        {
            File.Move(temporary, file, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }

    private static List<ScreenValue> Values(string content)
    {
        var found = new List<ScreenValue>();
        Walk(content, (place, value) =>
        {
            found.Add(new ScreenValue(place, value));
            return null;
        });
        return found;
    }

    private static string Replace(string content, Dictionary<string, string> values) => Walk(content, (place, _) => values.GetValueOrDefault(place));

    /// <summary>Visits the lines about the screen and leaves every other character alone.</summary>
    private static string Walk(string content, Func<string, string, string?> visit)
    {
        var lines = content.Split('\n');
        var section = string.Empty;
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].TrimEnd('\r');
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                section = trimmed[1..^1];
            }
            else if (line.IndexOf('=') is > 0 and var equals && Names.FirstOrDefault(name => name.Equals(line[..equals].Trim(), StringComparison.OrdinalIgnoreCase)) is { } key
                && visit($"{section}|{key}", line[(equals + 1)..].Trim()) is { } value)
            {
                lines[index] = line[..(equals + 1)] + value + lines[index][line.Length..];
            }
        }

        return string.Join('\n', lines);
    }

    private static string[] Words(string value) => value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

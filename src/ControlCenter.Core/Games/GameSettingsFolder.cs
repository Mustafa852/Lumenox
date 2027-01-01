namespace ControlCenter.Core.Games;

/// <summary>
/// Puts the settings of an Unreal game aside and back. They are renamed, never deleted, and saved games are not touched.
/// </summary>
/// <param name="localData">The folder in which Unreal games keep their data.</param>
public sealed class GameSettingsFolder(string localData)
{
    private const string Settings = "Config";
    private const string Backup = "Config.lumenox-backup";

    /// <summary>The games whose settings are put aside.</summary>
    public IReadOnlyList<string> Projects()
    {
        try
        {
            return Directory.Exists(localData)
                ? Directory.EnumerateDirectories(localData).Where(folder => Directory.Exists(Path.Combine(folder, "Saved", Backup)))
                    .Select(folder => Path.GetFileName(folder)).Order(StringComparer.CurrentCultureIgnoreCase).ToArray()
                : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    public bool CanReset(string project) =>
        Folder(project) is { } saved && Directory.Exists(Path.Combine(saved, Settings)) && !Directory.Exists(Path.Combine(saved, Backup));

    public void Reset(string project)
    {
        if (!CanReset(project))
        {
            throw new InvalidOperationException($"No settings to put aside: {project}");
        }

        var saved = Folder(project)!;
        Directory.Move(Path.Combine(saved, Settings), Path.Combine(saved, Backup));
    }

    public void Restore(string project)
    {
        var saved = Folder(project);
        if (saved is null || !Directory.Exists(Path.Combine(saved, Backup)))
        {
            throw new InvalidOperationException($"No settings to bring back: {project}");
        }

        var current = Path.Combine(saved, Settings);
        if (Directory.Exists(current))
        {
            // Whatever the user has set since then is kept as well.
            var name = Settings + ".lumenox-new";
            var number = 1;
            while (Directory.Exists(Path.Combine(saved, number == 1 ? name : name + number)))
            {
                number++;
            }

            Directory.Move(current, Path.Combine(saved, number == 1 ? name : name + number));
        }

        Directory.Move(Path.Combine(saved, Backup), current);
    }

    /// <summary>The name comes from a crash report, so it must be one plain folder name.</summary>
    private string? Folder(string project) => IsName(project) ? Path.Combine(localData, project, "Saved") : null;

    internal static bool IsName(string project) =>
        project.Trim(' ', '.').Length > 0 && project.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && project == Path.GetFileName(project)
        && !project.EndsWith('.');
}

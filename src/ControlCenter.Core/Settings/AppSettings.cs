using System.Text.Json;

namespace ControlCenter.Core.Settings;

public static class UpdateModes
{
    public const string Automatic = "auto";
    public const string Notify = "notify";
    public const string Off = "off";
}

public static class AnimationModes
{
    public const string On = "on";
    public const string System = "system";
    public const string Off = "off";
}

public static class ViewModes
{
    public const string Simple = "simple";
    public const string Expert = "expert";
}

public sealed class AppSettings
{
    /// <summary>How much the pages show. What the simple view leaves out is named in its place and can be opened there.</summary>
    public string? View { get; set; }

    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "tr";
    public string Accent { get; set; } = "aurora";

    /// <summary>Whether things on screen move. Follows Windows until the user decides here.</summary>
    public string Animations { get; set; } = AnimationModes.System;

    /// <summary>The user was told once that Windows keeps Lumenox still, and chose.</summary>
    public bool AnimationsAsked { get; set; }

    public bool MinimizeToTray { get; set; }
    public bool CloseToTray { get; set; }
    public bool ConfirmChanges { get; set; } = true;

    /// <summary>Says next to the clock why a game crashed while Lumenox is open or in the tray.</summary>
    public bool NotifyCrashes { get; set; } = true;

    /// <summary>Before settings of the whole computer. Off by default because it takes a minute or two.</summary>
    public bool CreateRestorePoint { get; set; }

    /// <summary>Lets the "My PC" page ask NVIDIA, AMD, Windows Update and winget. Off until the user agrees.</summary>
    public bool AllowOnlineChecks { get; set; }

    /// <summary>Anonymous statistics once a week. Off until the user switches it on.</summary>
    public bool ShareStatistics { get; set; }

    /// <summary>The user was asked for statistics, or chose in the settings. Nobody is asked twice.</summary>
    public bool StatisticsAsked { get; set; }

    /// <summary>The pages opened since the last report. Empty while statistics are off.</summary>
    public List<string> StatisticsPages { get; set; } = new();

    /// <summary>When statistics were switched on or last sent.</summary>
    public DateTimeOffset? StatisticsSince { get; set; }

    public string UpdateMode { get; set; } = UpdateModes.Automatic;

    /// <summary>The last version Lumenox tried to install, which stops a failing update from looping.</summary>
    public string? LastAttemptedUpdate { get; set; }

    public string? LastSeenVersion { get; set; }

    /// <summary>False until the welcome was finished or skipped. Null only before the very first start.</summary>
    public bool? WelcomeDone { get; set; }

    public List<DisplayPreset> CustomDisplayPreset { get; set; } = new();
}

public sealed record DisplayPreset(string DeviceId, int Brightness, int? Contrast);

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public SettingsStore(string directory)
    {
        _path = Path.Combine(directory, "settings.json");
        Current = Load(_path);
    }

    public AppSettings Current { get; }

    /// <summary>Saves settings. Returns false when the profile folder is not writable.</summary>
    public bool Save()
    {
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(Current, Options));
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static AppSettings Load(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return Fresh();
            }

            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
            settings.Theme = settings.Theme is "dark" or "light" ? settings.Theme : "system";
            settings.Language = string.Equals(settings.Language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
            settings.Accent ??= "aurora";
            settings.Animations = settings.Animations is AnimationModes.On or AnimationModes.Off ? settings.Animations : AnimationModes.System;
            settings.UpdateMode = settings.UpdateMode is UpdateModes.Notify or UpdateModes.Off
                ? settings.UpdateMode
                : UpdateModes.Automatic;
            settings.StatisticsPages ??= new List<string>();
            settings.CustomDisplayPreset ??= new List<DisplayPreset>();
            // Nothing disappears for somebody who already knows all of it.
            settings.View = settings.View == ViewModes.Simple ? ViewModes.Simple : ViewModes.Expert;
            // A file from before there was a welcome belongs to somebody who knows Lumenox already.
            settings.WelcomeDone ??= true;
            return settings;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return Fresh();
        }
    }

    private static AppSettings Fresh() => new() { View = ViewModes.Simple };
}

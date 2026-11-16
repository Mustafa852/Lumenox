using System.IO;
using System.Text.Json;

namespace ControlCenter.App.Services;

public sealed class UserPreferencesService : IUserPreferencesService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _settingsPath;

    public UserPreferencesService()
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lumenox");
        Directory.CreateDirectory(directory);
        _settingsPath = Path.Combine(directory, "settings.json");
        Current = Load(_settingsPath);
    }

    public UserPreferences Current { get; }

    public void Save()
    {
        var temporaryPath = _settingsPath + ".tmp";
        var json = JsonSerializer.Serialize(Current, JsonOptions);
        File.WriteAllText(temporaryPath, json);

        if (File.Exists(_settingsPath))
        {
            File.Replace(temporaryPath, _settingsPath, null, ignoreMetadataErrors: true);
        }
        else
        {
            File.Move(temporaryPath, _settingsPath);
        }
    }

    private static UserPreferences Load(string path)
    {
        if (!File.Exists(path))
        {
            return new UserPreferences();
        }

        try
        {
            var preferences = JsonSerializer.Deserialize<UserPreferences>(File.ReadAllText(path));
            if (preferences is null)
            {
                return new UserPreferences();
            }

            preferences.Theme = preferences.Theme is "dark" or "light" ? preferences.Theme : "system";
            preferences.Language = preferences.Language.Equals("en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";
            return preferences;
        }
        catch (JsonException)
        {
            return new UserPreferences();
        }
        catch (IOException)
        {
            return new UserPreferences();
        }
        catch (UnauthorizedAccessException)
        {
            return new UserPreferences();
        }
    }
}

namespace ControlCenter.App.Services;

public sealed class UserPreferences
{
    public string Theme { get; set; } = "system";
    public string Language { get; set; } = "tr";
    public bool MinimizeToTray { get; set; }
}

public interface IUserPreferencesService
{
    UserPreferences Current { get; }
    void Save();
}

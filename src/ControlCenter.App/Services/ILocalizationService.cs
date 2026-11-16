namespace ControlCenter.App.Services;

public interface ILocalizationService
{
    string CurrentLanguage { get; }
    void ToggleLanguage();
}

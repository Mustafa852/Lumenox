using System.Windows;
using Application = System.Windows.Application;

namespace ControlCenter.App.Services;

public sealed class LocalizationService : ILocalizationService
{
    private const string TurkishDictionary = "pack://application:,,,/Lumenox;component/Resources/Strings.tr.xaml";
    private const string EnglishDictionary = "pack://application:,,,/Lumenox;component/Resources/Strings.en.xaml";

    private readonly IUserPreferencesService _preferences;

    public LocalizationService(IUserPreferencesService preferences)
    {
        _preferences = preferences;
        CurrentLanguage = preferences.Current.Language;
        ApplyLanguageDictionary();
    }

    public string CurrentLanguage { get; private set; }

    public void ToggleLanguage()
    {
        CurrentLanguage = CurrentLanguage == "tr" ? "en" : "tr";
        _preferences.Current.Language = CurrentLanguage;
        _preferences.Save();
        ApplyLanguageDictionary();
    }

    private void ApplyLanguageDictionary()
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var index = -1;

        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source?.Contains("Strings.", StringComparison.OrdinalIgnoreCase) == true)
            {
                index = i;
                break;
            }
        }

        if (index >= 0)
        {
            var source = CurrentLanguage == "tr" ? TurkishDictionary : EnglishDictionary;
            dictionaries[index] = new ResourceDictionary { Source = new Uri(source, UriKind.Absolute) };
        }
    }
}

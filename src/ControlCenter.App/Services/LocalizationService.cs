using System.Windows;

namespace ControlCenter.App.Services;

public sealed class LocalizationService : ILocalizationService
{
    private const string TurkishDictionary = "pack://application:,,,/Lumenox;component/Resources/Strings.tr.xaml";
    private const string EnglishDictionary = "pack://application:,,,/Lumenox;component/Resources/Strings.en.xaml";

    public string CurrentLanguage { get; private set; } = "tr";

    public void ToggleLanguage()
    {
        CurrentLanguage = CurrentLanguage == "tr" ? "en" : "tr";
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

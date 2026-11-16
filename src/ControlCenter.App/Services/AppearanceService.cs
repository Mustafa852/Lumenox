using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;

namespace ControlCenter.App.Services;

public sealed class AppearanceService : IAppearanceService
{
    private const string DarkPalette = "pack://application:,,,/Lumenox;component/Resources/Colors.Dark.xaml";
    private const string LightPalette = "pack://application:,,,/Lumenox;component/Resources/Colors.Light.xaml";
    private readonly IUserPreferencesService _preferences;

    public AppearanceService(IUserPreferencesService preferences) => _preferences = preferences;

    public void ApplySystemTheme()
    {
        var savedTheme = _preferences.Current.Theme;
        if (savedTheme == "system")
        {
            ApplicationThemeManager.ApplySystemTheme();
            var systemTheme = ApplicationThemeManager.GetAppTheme();
            if (systemTheme is ApplicationTheme.Dark or ApplicationTheme.Light)
            {
                ApplicationThemeManager.Apply(systemTheme, WindowBackdropType.Mica);
            }
        }
        else
        {
            ApplicationThemeManager.Apply(savedTheme == "dark" ? ApplicationTheme.Dark : ApplicationTheme.Light, WindowBackdropType.Mica);
        }

        SetPalette(ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark);
    }

    public void ToggleTheme()
    {
        var dark = ApplicationThemeManager.GetAppTheme() != ApplicationTheme.Dark;
        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica);
        SetPalette(dark);
        _preferences.Current.Theme = dark ? "dark" : "light";
        _preferences.Save();
    }

    private static void SetPalette(bool dark)
    {
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString;
            if (source?.Contains("Colors.", StringComparison.OrdinalIgnoreCase) == true)
            {
                var palette = dark ? DarkPalette : LightPalette;
                dictionaries[i] = new ResourceDictionary { Source = new Uri(palette, UriKind.Absolute) };
                break;
            }
        }
    }
}

using System.Windows;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ControlCenter.App.Services;

public sealed class AppearanceService : IAppearanceService
{
    private const string DarkPalette = "pack://application:,,,/Lumenox;component/Resources/Colors.Dark.xaml";
    private const string LightPalette = "pack://application:,,,/Lumenox;component/Resources/Colors.Light.xaml";

    public void ApplySystemTheme()
    {
        ApplicationThemeManager.ApplySystemTheme();
        SetPalette(ApplicationThemeManager.GetAppTheme() == ApplicationTheme.Dark);
    }

    public void ToggleTheme()
    {
        var dark = ApplicationThemeManager.GetAppTheme() != ApplicationTheme.Dark;
        var theme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(theme, WindowBackdropType.Mica);
        SetPalette(dark);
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

using System.Windows;
using System.Windows.Media;
using ControlCenter.Core.Abstractions;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace ControlCenter.App.Platform;

/// <summary>Applies the light or dark palette and the accent colour to the running app.</summary>
public sealed class AppearanceHost(IRegistryStore registry) : IAppearanceHost
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public Window? Window { get; set; }

    public bool IsWindowHidden => Window is null || !Window.IsVisible || Window.WindowState == WindowState.Minimized;

    public bool IsDark { get; private set; } = true;

    public bool IsWindowsStill => !SystemParameters.ClientAreaAnimation;

    public void SetAnimations(string mode) => Motion.Mode = mode;

    public void Apply(string theme, string accent)
    {
        var dark = IsDark = theme == "dark" || (theme != "light" && SystemPrefersDark());
        var applicationTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var match = SettingsViewModel.Accents.FirstOrDefault(item => item.Id == accent, SettingsViewModel.Accents[0]);
        var color = (Color)ColorConverter.ConvertFromString(dark ? match.Color : match.Light);

        // The library's brushes read the accent once, when its theme loads, so the accent goes first.
        ApplicationAccentColorManager.Apply(color, applicationTheme);
        ApplicationThemeManager.Apply(applicationTheme, WindowBackdropType.None, updateAccent: false);

        var resources = Application.Current.Resources;
        var dictionaries = resources.MergedDictionaries;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            // Our files are called Palette.*: the UI library has its own Theme/Dark.xaml, which must stay.
            var source = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("Theme/Palette.", StringComparison.OrdinalIgnoreCase))
            {
                dictionaries[i] = new ResourceDictionary
                {
                    Source = new Uri($"pack://application:,,,/Lumenox;component/Theme/Palette.{(dark ? "Dark" : "Light")}.xaml")
                };
                break;
            }
        }

        resources["App.Accent"] = Brush(color);
        resources["App.AccentSoft"] = Brush(Color.FromArgb(dark ? (byte)0x26 : (byte)0x1C, color.R, color.G, color.B));
        resources["App.OnAccent"] = Brush(dark ? Color.FromRgb(0x1E, 0x1B, 0x0A) : Colors.White);
    }

    private bool SystemPrefersDark() =>
        registry.Read(RegistryRoot.CurrentUser, Personalize, "AppsUseLightTheme")?.Data is int value && value == 0;

    private static SolidColorBrush Brush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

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

    public void Apply(string theme, string accent)
    {
        var dark = theme == "dark" || (theme != "light" && SystemPrefersDark());
        var applicationTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var match = SettingsViewModel.Accents.FirstOrDefault(item => item.Id == accent);
        var color = (Color)ColorConverter.ConvertFromString(match.Color ?? SettingsViewModel.Accents[0].Color);
        if (!dark)
        {
            // Bright accents need to be deeper to stay readable on white.
            color = Color.FromRgb((byte)(color.R * 0.66), (byte)(color.G * 0.66), (byte)(color.B * 0.66));
        }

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
        resources["App.OnAccent"] = Brush(dark ? Color.FromRgb(0x06, 0x10, 0x18) : Colors.White);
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

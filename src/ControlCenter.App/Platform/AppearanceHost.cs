using System.Windows;
using System.Windows.Media;
using ControlCenter.Core.Abstractions;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using Color = System.Windows.Media.Color;
using SystemColors = System.Windows.SystemColors;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace ControlCenter.App.Platform;

/// <summary>The colours somebody chose in Windows for high contrast.</summary>
public sealed record ContrastColors(Color Window, Color Text, Color Highlight, Color HighlightText)
{
    public static ContrastColors OfWindows => new(SystemColors.WindowColor, SystemColors.WindowTextColor, SystemColors.HighlightColor, SystemColors.HighlightTextColor);

    /// <summary>Window and text only, mixed where a surface has to stand out: everything stays readable.</summary>
    public Color Surface(double text) => Color.FromRgb(Mix(Window.R, Text.R, text), Mix(Window.G, Text.G, text), Mix(Window.B, Text.B, text));

    private static byte Mix(byte window, byte text, double share) => (byte)(window + (text - window) * share);
}

/// <summary>Applies the light or dark palette and the accent colour to the running app.</summary>
public sealed class AppearanceHost(IRegistryStore registry) : IAppearanceHost
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public Window? Window { get; set; }

    public bool IsWindowHidden => Window is null || !Window.IsVisible || Window.WindowState == WindowState.Minimized;

    public bool IsDark { get; private set; } = true;

    /// <summary>Set by the smoke run, which must not touch the colours of Windows.</summary>
    public ContrastColors? Contrast { get; set; }

    public bool IsHighContrast => Contrast is not null || SystemParameters.HighContrast;

    public bool IsWindowsStill => !SystemParameters.ClientAreaAnimation;

    public void SetAnimations(string mode) => Motion.Mode = mode;

    public void Apply(string theme, string accent)
    {
        if (IsHighContrast)
        {
            ApplyContrast(Contrast ?? ContrastColors.OfWindows);
            return;
        }

        var dark = IsDark = theme == "dark" || (theme != "light" && SystemPrefersDark());
        var applicationTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        var match = SettingsViewModel.Accents.FirstOrDefault(item => item.Id == accent, SettingsViewModel.Accents[0]);
        var color = (Color)ColorConverter.ConvertFromString(dark ? match.Color : match.Light);

        // The library's brushes read the accent once, when its theme loads, so the accent goes first.
        ApplicationAccentColorManager.Apply(color, applicationTheme);
        ApplicationThemeManager.Apply(applicationTheme, WindowBackdropType.None, updateAccent: false);

        ReplacePalette(new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Lumenox;component/Theme/Palette.{(dark ? "Dark" : "Light")}.xaml")
        });

        SetAccent(color, Color.FromArgb(dark ? (byte)0x26 : (byte)0x1C, color.R, color.G, color.B), dark ? Color.FromRgb(0x1E, 0x1B, 0x0A) : Colors.White);
    }

    private void ApplyContrast(ContrastColors colors)
    {
        IsDark = colors.Window.R + colors.Window.G + colors.Window.B < 384;
        // The library's own high contrast has fixed colours, which need not be the ones chosen in Windows.
        var applicationTheme = IsDark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationAccentColorManager.Apply(colors.Highlight, applicationTheme);
        ApplicationThemeManager.Apply(applicationTheme, WindowBackdropType.None, updateAccent: false);
        var window = Brush(colors.Window);
        var text = Brush(colors.Text);
        var overlay = colors.Window;
        overlay.A = 0xD0;
        var palette = new ResourceDictionary
        {
            ["App.WindowColor"] = colors.Window,
            ["App.WindowFade"] = Color.FromArgb(0, colors.Window.R, colors.Window.G, colors.Window.B),
            ["App.Window"] = window,
            ["App.Card"] = window,
            ["App.CardRaised"] = window,
            ["App.Border"] = text,
            ["App.ButtonEdge"] = text,
            ["App.CardEdge"] = new Thickness(1),
            ["App.Foreground"] = text,
            // Words say what is good or bad, so these need no colour of their own.
            ["App.Muted"] = text,
            ["App.Success"] = text,
            ["App.Warning"] = text,
            ["App.Danger"] = text,
            ["App.OnDanger"] = window,
            ["App.Leader"] = text,
            ["App.Track"] = Brush(colors.Surface(0.16)),
            ["App.Hover"] = Brush(colors.Surface(0.24)),
            ["App.Overlay"] = Brush(overlay),
            ["App.Backdrop"] = window
        };
        foreach (var key in LibraryBrushes())
        {
            if (ContrastRole(key) is { } isText)
            {
                palette[key] = isText ? text : window;
            }
        }

        ReplacePalette(palette);

        SetAccent(colors.Highlight, colors.Surface(0.16), colors.HighlightText);
    }

    private static IEnumerable<string> LibraryBrushes() => Application.Current.Resources.MergedDictionaries
        .Where(dictionary => dictionary.Contains("TextFillColorPrimaryBrush"))
        .SelectMany(dictionary => dictionary.Keys.OfType<string>().Where(key => dictionary[key] is Brush));

    /// <summary>True for what is drawn in the text colour, false for the surfaces behind it, null for what follows the accent.</summary>
    private static bool? ContrastRole(string key)
    {
        bool Has(params string[] parts) => parts.Any(part => key.Contains(part, StringComparison.Ordinal));
        return Has("Accent", "Inverse", "Disabled", "Smoke", "Focus", "FillOn", "StrokeOn", "Checked", "Selected") ? null
            : Has("Stroke", "BorderBrush", "TextFillColor", "Foreground") ? true
            : Has("SolidBackground", "FlyoutBackground", "DropDownBackground", "ToolTipBackground", "ComboBoxBackground", "ComboBoxPopupBackground", "TextControlBackground") ? false
            : null;
    }

    private static void ReplacePalette(ResourceDictionary palette)
    {
        palette["App.IsPalette"] = true;
        var dictionaries = Application.Current.Resources.MergedDictionaries;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            // The first one comes from App.xaml. The UI library has its own Theme/Dark.xaml, which must stay.
            var source = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("Theme/Palette.", StringComparison.OrdinalIgnoreCase) || dictionaries[i].Contains("App.IsPalette"))
            {
                dictionaries[i] = palette;
                break;
            }
        }

    }

    private static void SetAccent(Color accent, Color soft, Color onAccent)
    {
        var resources = Application.Current.Resources;
        resources["App.Accent"] = Brush(accent);
        resources["App.AccentSoft"] = Brush(soft);
        resources["App.OnAccent"] = Brush(onAccent);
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

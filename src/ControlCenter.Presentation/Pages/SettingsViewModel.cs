using System.Collections.ObjectModel;
using ControlCenter.Core.Settings;

namespace ControlCenter.Presentation.Pages;

public sealed record Option(string Value, string Label)
{
    public override string ToString() => Label;
}

public sealed record AccentOption(string Id, string Name, string Color, bool IsSelected, RelayCommand SelectCommand);

public sealed record Shortcut(string Keys, string Text);

public sealed class SettingsViewModel : PageViewModel
{
    /// <summary>A bright colour for the dark theme and a deep one that stays readable on white.</summary>
    public static IReadOnlyList<(string Id, string Color, string Light)> Accents { get; } =
    [
        ("aurora", "#FFDF6B", "#3A3FC4"),
        ("violet", "#B7A6FF", "#6A3FCB"),
        ("emerald", "#7BE3B4", "#0B7B52"),
        ("rose", "#FF9FB0", "#C02650"),
        ("amber", "#FFB070", "#A64B00")
    ];

    public SettingsViewModel(Shell shell) : base(shell, "Settings", "Settings24")
    {
        OpenDataFolderCommand = new RelayCommand(() => Services.Shell.Open(Services.DataDirectory));
        OpenRepositoryCommand = new RelayCommand(() => Services.Shell.Open("https://github.com/Mustafa852/Lumenox"));
        ShowStatisticsCommand = Command(ShowStatisticsAsync);
        OpenWelcomeCommand = new RelayCommand(() => Shell.Welcome.Open());
        // Language names never change, so this list is not rebuilt while its own selection is changing.
        Replace(Languages, [new Option("tr", "Türkçe"), new Option("en", "English")]);
        Build();
    }

    private AppSettings Settings => Services.Settings.Current;

    public RelayCommand OpenDataFolderCommand { get; }

    public RelayCommand OpenRepositoryCommand { get; }

    public RelayCommand OpenWelcomeCommand { get; }

    public AsyncCommand FeedbackCommand => Shell.Feedback.OpenCommand;

    public UpdateViewModel Updates => Shell.Updates;

    public ObservableCollection<Option> Themes { get; } = new();

    public ObservableCollection<Option> AnimationOptions { get; } = new();

    public ObservableCollection<Option> Languages { get; } = new();

    public ObservableCollection<Option> UpdateModeOptions { get; } = new();

    public ObservableCollection<AccentOption> AccentOptions { get; } = new();

    public Option? Theme
    {
        get => Themes.FirstOrDefault(option => option.Value == Settings.Theme);
        set
        {
            if (value is not null && value.Value != Settings.Theme)
            {
                Settings.Theme = value.Value;
                Services.Appearance.Apply(Settings.Theme, Settings.Accent);
                Shell.RaiseTheme();
                Persist();
                // The colours to choose from differ between light and dark.
                BuildAccents();
                Raise();
            }
        }
    }

    public Option? Animations
    {
        get => AnimationOptions.FirstOrDefault(option => option.Value == Settings.Animations);
        set
        {
            if (value is not null && value.Value != Settings.Animations)
            {
                SetAnimations(value.Value);
            }
        }
    }

    internal void SetAnimations(string mode)
    {
        Settings.Animations = mode;
        Settings.AnimationsAsked = true;
        Services.Appearance.SetAnimations(mode);
        Persist();
        Raise(nameof(Animations));
    }

    public ObservableCollection<Option> Views { get; } = new();

    /// <summary>Theme and accent wait while Windows is in high contrast.</summary>
    public bool IsHighContrast => Services.Appearance.IsHighContrast;

    public IReadOnlyList<Shortcut> Shortcuts => new[] { ("Ctrl + K", "Search"), ("Ctrl + PageDown / PageUp", "Pages"), ("F6", "Area"), ("Ctrl + ,", "Settings") }
        .Select(line => new Shortcut(line.Item1, T["Settings.Keys." + line.Item2])).ToArray();


    public Option? View
    {
        get => Views.FirstOrDefault(option => option.Value == Settings.View);
        set
        {
            if (value is not null && value.Value != Settings.View)
            {
                Shell.SetView(value.Value);
                Persist();
            }
        }
    }

    public Option? Language
    {
        get => Languages.FirstOrDefault(option => option.Value == Settings.Language);
        set
        {
            if (value is not null && value.Value != Settings.Language)
            {
                Shell.SetLanguage(value.Value);
            }
        }
    }

    public Option? UpdateMode
    {
        get => UpdateModeOptions.FirstOrDefault(option => option.Value == Settings.UpdateMode);
        set
        {
            if (value is not null && value.Value != Settings.UpdateMode)
            {
                Settings.UpdateMode = value.Value;
                Persist();
            }
        }
    }

    public bool StartWithWindows
    {
        get => Services.Autostart.IsEnabled;
        set
        {
            try
            {
                Services.Autostart.Set(value);
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                Shell.Toasts.Error(exception);
            }

            Raise();
        }
    }

    public bool MinimizeToTray
    {
        get => Settings.MinimizeToTray;
        set
        {
            Settings.MinimizeToTray = value;
            Persist();
        }
    }

    public bool CloseToTray
    {
        get => Settings.CloseToTray;
        set
        {
            Settings.CloseToTray = value;
            Persist();
        }
    }

    public bool NotifyCrashes
    {
        get => Settings.NotifyCrashes;
        set
        {
            Settings.NotifyCrashes = value;
            Persist();
        }
    }

    public bool ConfirmChanges
    {
        get => Settings.ConfirmChanges;
        set
        {
            Settings.ConfirmChanges = value;
            Persist();
        }
    }

    public bool AllowOnlineChecks
    {
        get => Settings.AllowOnlineChecks;
        set
        {
            Settings.AllowOnlineChecks = value;
            Persist();
        }
    }

    public bool IsStatisticsOffered => Shell.Statistics.IsOffered;

    public bool ShareStatistics
    {
        get => Shell.Statistics.IsOn;
        set
        {
            Shell.Statistics.IsOn = value;
            Persist();
            Raise(nameof(ShareStatistics));
            _ = ShowStatisticsAsync();
        }
    }

    /// <summary>What the next report would say, shown before anybody switches it on.</summary>
    public string StatisticsText { get; private set; } = string.Empty;

    public AsyncCommand ShowStatisticsCommand { get; }

    private async Task ShowStatisticsAsync()
    {
        StatisticsText = await Shell.Statistics.ReadAsync();
        Raise(nameof(StatisticsText));
    }

    public bool CreateRestorePoint
    {
        get => Settings.CreateRestorePoint;
        set
        {
            Settings.CreateRestorePoint = value;
            Persist();
        }
    }

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    private void Persist()
    {
        if (!Services.Settings.Save())
        {
            Shell.Toasts.Error(T["Settings.SaveFailed"]);
        }

        RaiseAll();
    }

    private void Build()
    {
        Replace(Themes,
        [
            new Option("system", T["Settings.Theme.System"]),
            new Option("light", T["Settings.Theme.Light"]),
            new Option("dark", T["Settings.Theme.Dark"])
        ]);
        Replace(Views, [new Option(ViewModes.Simple, T["Settings.View.Simple"]), new Option(ViewModes.Expert, T["Settings.View.Expert"])]);
        Replace(AnimationOptions,
        [
            new Option(AnimationModes.On, T["Settings.Animations.On"]),
            new Option(AnimationModes.System, T["Settings.Animations.System"]),
            new Option(AnimationModes.Off, T["Settings.Animations.Off"])
        ]);
        Replace(UpdateModeOptions,
        [
            new Option(UpdateModes.Automatic, T["Settings.Update.Auto"]),
            new Option(UpdateModes.Notify, T["Settings.Update.Notify"]),
            new Option(UpdateModes.Off, T["Settings.Update.Off"])
        ]);
        BuildAccents();
    }

    private void BuildAccents() => Replace(AccentOptions, Accents.Select(accent => new AccentOption(
        accent.Id,
        T["Settings.Accent." + accent.Id],
        Services.Appearance.IsDark ? accent.Color : accent.Light,
        accent.Id == Settings.Accent,
        new RelayCommand(() =>
        {
            Settings.Accent = accent.Id;
            Services.Appearance.Apply(Settings.Theme, Settings.Accent);
            Persist();
            BuildAccents();
        }))).ToArray());
}

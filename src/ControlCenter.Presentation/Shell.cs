using ControlCenter.Core;
using ControlCenter.Core.Localization;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.Presentation;

/// <summary>The window's view model: navigation, dialogs, toasts and the update banner.</summary>
public sealed class Shell : ObservableObject
{
    private PageViewModel _current;
    private bool _ticking;

    public Shell(AppServices services)
    {
        Services = services;
        Dialog = new DialogViewModel(services.Text);
        Dialog.PropertyChanged += (_, _) => Raise(nameof(IsContentEnabled));
        Toasts = new ToastViewModel();
        Telemetry = new TelemetryService(services.Hardware);
        Updates = new UpdateViewModel(this);
        Statistics = new UsageStatistics(this);

        Monitors = new MonitorsViewModel(this);
        Cleaner = new CleanerViewModel(this);
        Startup = new StartupViewModel(this);
        History = new HistoryViewModel(this);
        Computer = new ComputerViewModel(this);
        Tweaks = new TweaksViewModel(this);
        Hardware = new HardwareViewModel(this);
        Settings = new SettingsViewModel(this);
        Dashboard = new DashboardViewModel(this);
        Game = new GameViewModel(this);
        Repair = new RepairViewModel(this);
        Processes = new ProcessesViewModel(this);
        Network = new NetworkViewModel(this);
        Welcome = new WelcomeViewModel(this);
        Feedback = new FeedbackViewModel(this);
        Feedback.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FeedbackViewModel.IsOpen))
            {
                Raise(nameof(IsContentEnabled));
            }
        };
        Search = new SearchViewModel(this);
        Search.PropertyChanged += (_, _) => Raise(nameof(IsContentEnabled));
        Welcome.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(WelcomeViewModel.IsOpen))
            {
                Stage.Scene = Scene;
                Raise(nameof(Scene));
                Raise(nameof(IsContentEnabled));
            }
        };

        Groups =
        [
            new PageGroup(T, "Status", Dashboard, Computer, Hardware),
            new PageGroup(T, "Performance", Game, Processes, Startup),
            new PageGroup(T, "Care", Cleaner, Network, Repair, History),
            new PageGroup(T, "Personal", Monitors, Tweaks)
        ];
        Pages = Groups.SelectMany(group => group.Pages).ToArray();

        _current = Dashboard;
        _current.IsSelected = true;
        Stage.Scene = _current.Scene;
        NavigateCommand = new RelayCommand(parameter =>
        {
            if (parameter is PageViewModel page)
            {
                _ = NavigateAsync(page);
            }
        });
        ToggleThemeCommand = new RelayCommand(() =>
        {
            Settings.Theme = Settings.Themes.Single(option => option.Value == (Services.Appearance.IsDark ? "light" : "dark"));
            RaiseTheme();
        });
        ToggleLanguageCommand = new RelayCommand(() => SetLanguage(T.Language == "tr" ? "en" : "tr"));
    }

    public AppServices Services { get; }

    private Localizer T => Services.Text;

    public DialogViewModel Dialog { get; }

    public WelcomeViewModel Welcome { get; }

    public SearchViewModel Search { get; }

    public FeedbackViewModel Feedback { get; }

    /// <summary>Something on the open page should be scrolled into view: a row, or the name of a part of the page.</summary>
    public event Action<object>? Pointed;

    public void Point(object target) => Pointed?.Invoke(target);

    /// <summary>Keyboard focus stays out of the page while a question or the welcome is open.</summary>
    public bool IsContentEnabled => !Dialog.IsOpen && !Welcome.IsOpen && !Search.IsOpen && !Feedback.IsOpen;

    public ToastViewModel Toasts { get; }

    public TelemetryService Telemetry { get; }

    public UpdateViewModel Updates { get; }

    public UsageStatistics Statistics { get; }

    public DashboardViewModel Dashboard { get; }

    public MonitorsViewModel Monitors { get; }

    public HardwareViewModel Hardware { get; }

    public CleanerViewModel Cleaner { get; }

    public StartupViewModel Startup { get; }

    public TweaksViewModel Tweaks { get; }

    public ComputerViewModel Computer { get; }

    public GameViewModel Game { get; }

    public RepairViewModel Repair { get; }

    public ProcessesViewModel Processes { get; }

    public NetworkViewModel Network { get; }

    /// <summary>What the computer drawn behind the pages shows.</summary>
    public StageState Stage { get; } = new();

    /// <summary>The welcome looks the computer over, so it stands beside it as it does for a check.</summary>
    public StageScene Scene => Welcome.IsOpen ? StageScene.Repair : Current.Scene;

    public HistoryViewModel History { get; }

    public SettingsViewModel Settings { get; }

    /// <summary>The sidebar.</summary>
    public IReadOnlyList<PageGroup> Groups { get; }

    /// <summary>Every page of the sidebar, from top to bottom.</summary>
    public IReadOnlyList<PageViewModel> Pages { get; }

    public RelayCommand NavigateCommand { get; }

    public RelayCommand ToggleLanguageCommand { get; }

    public RelayCommand ToggleThemeCommand { get; }

    /// <summary>The theme the button leads to.</summary>
    public string ThemeButtonText => T[Services.Appearance.IsDark ? "App.Day" : "App.Night"];

    public string ThemeButtonIcon => Services.Appearance.IsDark ? "WeatherSunny24" : "WeatherMoon24";

    public void RaiseTheme()
    {
        Raise(nameof(ThemeButtonText));
        Raise(nameof(ThemeButtonIcon));
    }

    public string LanguageButtonText => T.Language == "tr" ? "EN" : "TR";

    public PageViewModel Current
    {
        get => _current;
        private set => Set(ref _current, value);
    }

    public async Task NavigateAsync(PageViewModel page)
    {
        if (!ReferenceEquals(page, Current))
        {
            var left = Current;
            left.IsSelected = false;
            page.IsSelected = true;
            Current = page;
            left.Leave();
            Stage.Scene = Scene;
        }

        Statistics.Opened(page.Key);
        await ActivateCurrentAsync();
    }

    public async Task ActivateCurrentAsync()
    {
        try
        {
            await Current.ActivateAsync();
        }
        catch (Exception exception)
        {
            Toasts.Error(exception);
        }
    }

    /// <summary>
    /// The app timer. The open page refreshes only while the window can be seen, but a fan on
    /// manual speed needs fresh temperatures on every tick, whatever is on screen.
    /// </summary>
    public async Task OnTimerAsync(bool windowVisible)
    {
        var polls = Telemetry.PollCount;
        if (windowVisible)
        {
            await TickAsync();
        }

        if (Hardware.HasManualFan && Telemetry.PollCount == polls)
        {
            try
            {
                await Telemetry.PollAsync();
            }
            catch
            {
                // Without temperatures nobody is watching the fan, so hand it back to the system.
                Hardware.ResetFans();
                throw;
            }
        }

        Hardware.EnforceFanSafety();
    }

    public async Task TickAsync()
    {
        if (_ticking)
        {
            return;
        }

        _ticking = true;
        try
        {
            await Current.TickAsync();
        }
        catch (Exception exception)
        {
            Toasts.Error(exception);
        }
        finally
        {
            _ticking = false;
        }
    }

    /// <summary>The page before or after the open one, in the order of the sidebar.</summary>
    public PageViewModel Neighbour(int by)
    {
        var all = Pages.Append(Settings).ToArray();
        return all[(Array.IndexOf(all, Current) + by + all.Length) % all.Length];
    }

    /// <param name="view">One of <see cref="Core.Settings.ViewModes"/>.</param>
    public void SetView(string view)
    {
        Services.Settings.Current.View = view;
        foreach (var page in Pages)
        {
            page.OnViewChanged();
        }
    }

    public void SetLanguage(string language)
    {
        T.SetLanguage(language);
        Services.Settings.Current.Language = T.Language;
        Services.Settings.Save();
        foreach (var page in Pages)
        {
            page.OnLanguageChanged();
        }

        foreach (var group in Groups)
        {
            group.OnLanguageChanged();
        }

        Settings.OnLanguageChanged();
        Welcome.OnLanguageChanged();
        Feedback.OnLanguageChanged();
        Updates.Refresh();
        Raise(nameof(LanguageButtonText));
        RaiseTheme();
    }
}

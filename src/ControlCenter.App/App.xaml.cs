using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ControlCenter.App.Platform;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Feedback;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;
using ControlCenter.Core.Updates;
using ControlCenter.Infrastructure;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace ControlCenter.App;

public partial class App : Application
{
    private readonly SingleInstance _instance = new();
    private string _dataDirectory = string.Empty;
    private Shell? _shell;
    private MainWindow? _window;
    private AppearanceHost? _appearance;
    private WindowsHardwareMonitorService? _hardware;
    private TaskbarEffectService? _taskbar;
    private TrayIcon? _tray;
    private DispatcherTimer? _ticker;
    private DispatcherTimer? _heat;
    private DispatcherTimer? _updateTimer;
    private CrashWatcher? _crashes;
    private FocusWatcher? _focus;
    private bool _sessionEnding;
    private bool _smokeTest;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandledException;
        var smokeFolder = Argument(e.Args, "--smoke-test");
        _smokeTest = smokeFolder is not null;
        Motion.Disabled = _smokeTest;
        Motion.WatchButtons();
        Spoken.WatchTextBoxes();
        _dataDirectory = smokeFolder is not null
            ? Path.GetFullPath(smokeFolder)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lumenox");

        try
        {
            Directory.CreateDirectory(_dataDirectory);
            WaitForPreviousProcess(Argument(e.Args, "--wait-pid"));
            if (!_smokeTest && !_instance.TryAcquire(() => Dispatcher.BeginInvoke(() => _window?.Reveal())))
            {
                Shutdown();
                return;
            }

            Compose(e.Args);
            if (!_smokeTest)
            {
                // Before the window appears, so the pages do not flash by first.
                _shell!.Welcome.OpenOnFirstStart();
            }

            var minimized = e.Args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
            if (!minimized)
            {
                _window!.Show();
            }

            if (smokeFolder is not null)
            {
                await RunSmokeTestAsync(_dataDirectory, Argument(e.Args, "--pages")?.Split(','));
                return;
            }

            await StartServicesAsync();
        }
        catch (Exception exception)
        {
            Log(exception);
            if (!_smokeTest)
            {
                System.Windows.MessageBox.Show(exception.Message, "Lumenox", MessageBoxButton.OK, MessageBoxImage.Error);
            }

            Shutdown(1);
        }
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        _sessionEnding = true;
        _window?.AllowClose();
        base.OnSessionEnding(e);
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _ticker?.Stop();
        _updateTimer?.Stop();
        _crashes?.Dispose();
        SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        _tray?.Dispose();
        // Fans go back to automatic control before anything else can go wrong.
        _hardware?.Dispose();
        _taskbar?.Dispose();
        if (!_sessionEnding && !_smokeTest)
        {
            _shell?.Updates.InstallOnExit();
        }

        _instance.Dispose();
        base.OnExit(e);
    }

    private void Compose(string[] arguments)
    {
        var settings = new SettingsStore(_dataDirectory);
        if (settings.Current.WelcomeDone is null)
        {
            // The very first start speaks the language of Windows; the welcome lets the user change it.
            settings.Current.Language = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "tr" ? "tr" : "en";
            settings.Current.WelcomeDone = false;
        }

        var text = Localizer.Instance;
        text.SetLanguage(settings.Current.Language);

        var executable = Environment.ProcessPath!;
        var applicationDirectory = Path.GetDirectoryName(executable)!;
        var version = VersionNumbers.Normalize(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0));
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var downloads = Path.Combine(localData, "Lumenox", "Updates");
        var kind = File.Exists(Path.Combine(applicationDirectory, "unins000.exe"))
            ? UpdatePackageKind.Installer
            : UpdatePackageKind.Portable;
        PortableInstaller.RemoveOldFiles(applicationDirectory);
        RemoveOldDownloads(downloads, version);

        var (owner, repository, statistics, feedback) = ReadUpdateRepository();
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"Lumenox/{VersionNumbers.Display(version)}");
        var updates = new UpdateManager(
            new GitHubReleaseClient(http, owner, repository),
            settings,
            new InstallEnvironment(version, kind, applicationDirectory, executable, downloads),
            start => Process.Start(start) is not null);

        var build = Environment.OSVersion.Version.Build;
        var registry = new WindowsRegistryStore();
        var advanced = arguments.Contains("--advanced-sensors", StringComparer.OrdinalIgnoreCase);
        _hardware = new WindowsHardwareMonitorService(advanced);
        _taskbar = new TaskbarEffectService();
        var power = new PowerPlanService();
        var recycleBin = new RecycleBin();
        _appearance = new AppearanceHost(registry);
        var helper = new MachineTweakClient(executable);
        var scheduling = GpuSchedulingReader.Read();

        var services = new AppServices
        {
            Text = text,
            Settings = settings,
            Hardware = _hardware,
            Fans = _hardware,
            Displays = new WindowsDisplayControlService(),
            Processes = new ProcessService(),
            Memory = new MemoryService(),
            Power = power,
            Shell = new ShellService(RequestExit),
            Appearance = _appearance,
            Tweaks = new TweakEngine(registry, _taskbar, power, new ShellNotifier(), helper, _dataDirectory, build, scheduling),
            Startup = new StartupManager(
                registry,
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)),
            Autostart = new AutostartSetting(registry, executable),
            Cleanup = new CleanupService(
                new CleanupFolders(
                    Path.GetTempPath(),
                    Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                    localData,
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)),
                recycleBin),
            Network = new NetworkMonitor(),
            Probe = new NetworkProbe(http),
            System = SystemInformation.Read(registry, build),
            Updates = updates,
            Usage = new UsageServer(http, statistics),
            Feedback = new FeedbackServer(http, feedback),
            Computer = new WindowsComputerInspector(registry, build),
            Online = new OnlineChecker(
                new NvidiaDriverClient(http), new AmdChipsetClient(http), new AmdGraphicsClient(http), new WindowsUpdateDrivers(), new WingetPrograms(),
                Path.Combine(_dataDirectory, "online-check.json")),
            Programs = new ProgramService(),
            Measurer = new Measurer(NetworkMonitor.PingAsync, new MouseMeter(), new StartupClock(registry),
                TimeSpan.FromMilliseconds(250), Path.Combine(_dataDirectory, "measurements.json")),
            Repair = new RepairService(helper, registry),
            Checker = new SystemChecker(http),
            Installer = new SoftwareInstaller(helper),
            Crashes = new CrashReader(registry, localData),
            GameSettings = new GameSettingsFolder(localData),
            GameScreen = new GameScreen(registry, localData, Path.Combine(_dataDirectory, "game-changes.json")),
            Switches = new SwitchLog(Path.Combine(_dataDirectory, "game-switches.json")),
            Heat = new HeatLog(Path.Combine(_dataDirectory, "crash-heat.json")),
            Scheduling = scheduling,
            DataDirectory = _dataDirectory
        };

        _shell = new Shell(services);
        _window = new MainWindow(_shell, settings.Current);
        _window.Closed += (_, _) => Shutdown();
        MainWindow = _window;
        _appearance.Window = _window;
        _appearance.Apply(settings.Current.Theme, settings.Current.Accent);
        _appearance.SetAnimations(settings.Current.Animations);
        _shell.RaiseTheme();
    }

    private async Task StartServicesAsync()
    {
        var shell = _shell!;
        var settings = shell.Services.Settings;
        _tray = new TrayIcon(shell, () => _window!.Reveal());
        SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        shell.Game.Crashes.Found += message => _tray.Tell(message, () =>
        {
            _window!.Reveal();
            _ = ShowCrashesAsync();
        });
        shell.Settings.PropertyChanged += (_, _) => WatchCrashes();
        WatchCrashes();
        _window!.IsVisibleChanged += (_, _) => OnWindowShown(_window.IsVisible);

        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _ticker.Tick += async (_, _) => await GuardAsync(TickAsync);
        _ticker.Start();
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromHours(4) };
        _updateTimer.Tick += async (_, _) =>
        {
            await GuardAsync(shell.Updates.RunPeriodicCheckAsync);
            await GuardAsync(() => shell.Statistics.SendWhenDueAsync(DateTimeOffset.Now));
        };
        _updateTimer.Start();

        var version = VersionNumbers.Display(shell.Services.Updates.CurrentVersion);
        if (settings.Current.LastSeenVersion is { } previous && previous != version)
        {
            shell.Toasts.Success(shell.Services.Text.Format("Update.Installed", "v" + version));
        }

        settings.Current.LastSeenVersion = version;
        settings.Save();

        await GuardAsync(() =>
        {
            shell.Services.Tweaks.Resume();
            return Task.CompletedTask;
        });
        if (_window.IsVisible)
        {
            await shell.ActivateCurrentAsync();
        }

        await GuardAsync(shell.Updates.RunStartupCheckAsync);
        await GuardAsync(() => shell.Statistics.SendWhenDueAsync(DateTimeOffset.Now));
        if (!_window.IsVisible)
        {
            OnWindowShown(false);
        }
    }

    /// <summary>In the tray nothing is drawn or measured, except for a fan that the user controls by hand.</summary>
    private void OnWindowShown(bool shown)
    {
        if (shown)
        {
            _ticker?.Start();
            QuietMode.Leave();
        }
        else if (!_shell!.Hardware.HasManualFan)
        {
            _ticker?.Stop();
            // After the window is really gone.
            Dispatcher.BeginInvoke(() =>
            {
                if (!_window!.IsVisible)
                {
                    QuietMode.Enter();
                }
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    /// <summary>Follows the switch in the settings.</summary>
    private void WatchCrashes()
    {
        if (!_shell!.Services.Settings.Current.NotifyCrashes)
        {
            _crashes?.Dispose();
            _crashes = null;
            _focus?.Dispose();
            _focus = null;
            _heat?.Stop();
            _heat = null;
        }
        else
        {
            if (_heat is null)
            {
                // Waking a sleeping card of a laptop only to measure it would cost battery, so only while something fills the screen.
                _heat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
                _heat.Tick += async (_, _) => await GuardAsync(MeasureHeatAsync);
                _heat.Start();
            }

            _focus ??= new FocusWatcher(program => _shell!.Services.Switches.Left(program, DateTimeOffset.Now));
            _crashes ??= new CrashWatcher(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                () => Dispatcher.BeginInvoke(() => GuardAsync(_shell!.Game.Crashes.CheckAsync)));
        }
    }

    private async Task MeasureHeatAsync()
    {
        if (FullScreen.IsActive && await _hardware!.ReadGpuTemperatureAsync() is { } degrees)
        {
            _shell!.Services.Heat.Add(degrees, DateTimeOffset.Now);
        }
    }

    private async Task ShowCrashesAsync()
    {
        await _shell!.NavigateAsync(_shell.Game);
        await GuardAsync(() => _shell.Game.SelectAsync(_shell.Game.Crashes));
    }

    private Task TickAsync() => _shell!.OnTimerAsync(!_appearance!.IsWindowHidden);

    private void RequestExit() => Dispatcher.BeginInvoke(() =>
    {
        _window?.AllowClose();
        Shutdown();
    });

    private bool _wasHighContrast = System.Windows.SystemParameters.HighContrast;

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.Accessibility or UserPreferenceCategory.Color))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            // High contrast comes, goes or changes its colours whatever theme is chosen here.
            if (_shell?.Services.Settings.Current is { } settings
                && (settings.Theme == "system" || _appearance!.IsHighContrast || _wasHighContrast))
            {
                _wasHighContrast = _appearance!.IsHighContrast;
                _appearance!.Apply(settings.Theme, settings.Accent);
                _shell.RaiseTheme();
            }
        });
    }

    private async Task GuardAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception exception)
        {
            Log(exception);
            _shell?.Toasts.Error(exception);
        }
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        e.Handled = true;
        if (_smokeTest)
        {
            Shutdown(1);
            return;
        }

        _shell?.Toasts.Error(e.Exception);
    }

    private void Log(Exception exception)
    {
        try
        {
            var path = Path.Combine(_dataDirectory, "lumenox.log");
            if (File.Exists(path) && new FileInfo(path).Length > 512 * 1024)
            {
                File.Delete(path);
            }

            File.AppendAllText(path, $"{DateTime.Now:s} {exception}{Environment.NewLine}");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Logging must never cause a second failure.
        }
    }

    /// <summary>The list of updates with made-up programs; nothing is asked for and nothing is installed.</summary>
    private async Task CaptureUpdatesAsync(string folder, string theme)
    {
        var updates = _shell!.Computer.Updates;
        updates.Show(
        [
            new UpdateChoice("a.a", "7-Zip 26.06 (x64)", "26.06", "26.07", true, UpdateCaution.None),
            new UpdateChoice("b.b", "Git", "2.56.1", "2.56.1.2", true, UpdateCaution.None),
            new UpdateChoice("c.c", "Telegram Desktop", "7.5.4", "7.6.0", false, UpdateCaution.None),
            new UpdateChoice("d.d", "GitHub Desktop", "3.7.0", "4.0.1", false, UpdateCaution.MajorVersion),
            new UpdateChoice("e.e", "Unity 6000.4.7f1", "6000.4.7f1", "6000.7.1f1", true, UpdateCaution.VersionBound),
            new UpdateChoice("f.f", "Realtek - Net - 1168.31", "", "", true, UpdateCaution.Driver),
            new UpdateChoice("g.g", "App Installer", "1.30.319.0", "1.30.320", false, UpdateCaution.NotHere)
        ], new HashSet<string> { "c.c" });
        await Task.Delay(600);
        Capture(Path.Combine(folder, $"{theme}-Computer.Updates.png"));
        updates.Report("a.a", new UpdateResult(UpdateOutcome.Done));
        updates.Report("b.b", new UpdateResult(UpdateOutcome.InUse));
        updates.Report("c.c", new UpdateResult(UpdateOutcome.Downloading, Bytes: 48_000_000));
        updates.Report("d.d", new UpdateResult(UpdateOutcome.Waiting));
        await Task.Delay(400);
        Capture(Path.Combine(folder, $"{theme}-Computer.Updates.Running.png"));
        updates.CloseCommand.Execute(null);
    }

    /// <summary>The list of crashes with made-up games; no fix is started.</summary>
    private async Task CaptureCrashesAsync(string folder, string theme)
    {
        var shell = _shell!;
        var now = DateTimeOffset.Now;
        var games = new[]
        {
            new InstalledGame("Example Ships", @"C:\Steam\steamapps\common\Example Ships", "10"),
            new InstalledGame("Example Racer", @"C:\Steam\steamapps\common\Example Racer", "20")
        };
        await shell.Game.SelectAsync(shell.Game.Crashes);
        shell.Game.Crashes.Show(new CrashRecords(
        [
            new CrashRecord(now.AddHours(-2), "ExampleShips-Win64-Shipping.exe", @"C:\Steam\steamapps\common\Example Ships\ExampleShips\Binaries\Win64\ExampleShips-Win64-Shipping.exe")
            {
                Project = "ExampleShips", Report = "Unreal Engine is exiting due to D3D device being lost. (Error: 0x887A0006 - 'HUNG')"
            },
            new CrashRecord(now.AddDays(-3), "Racer.exe", @"C:\Steam\steamapps\common\Example Racer\Racer.exe", "RTSSHooks64.dll", null, 0xC0000005)
        ], [new SystemEvent(now.AddHours(-2), SystemEventKind.GraphicsReset)], games));
        FindScroller(_window!)?.ScrollToTop();
        await Task.Delay(400);
        Capture(Path.Combine(folder, $"{theme}-Game.Crashes.Found.png"));
        FindScroller(_window!)?.ScrollToTop();
        await shell.Game.Crashes.SwitchCommand.ExecuteAsync();
        await Task.Delay(300);
        Capture(Path.Combine(folder, $"{theme}-Game.Crashes.AltTab.png"));
        // Closes the answer above it, so that the picture shows the whole card.
        shell.Game.Crashes.SwitchGame = shell.Game.Crashes.SwitchGames[^1];
        shell.Game.Crashes.Show(GraphicsCheck.Build(
            new CrashRecords([], new[] { 1, 3, 4, 9 }.Select(days => new SystemEvent(now.AddDays(-days), SystemEventKind.GraphicsReset) { GpuTemperature = 71 }).ToArray(), games)
            {
                EventsFrom = now.AddDays(-60)
            },
            new Core.Computer.ComputerFacts
            {
                Graphics = [new Core.Computer.GraphicsCard("Example RTX", "32.0.1", DateOnly.FromDateTime(now.AddDays(-20).Date), 0) { InstalledAt = now.AddDays(-12) }]
            }, ["MSI Afterburner"], now), false);
        FindScroller(_window!)?.ScrollToVerticalOffset(330);
        await Task.Delay(300);
        Capture(Path.Combine(folder, $"{theme}-Game.Crashes.Graphics.png"));
        // The switches at the end of the page.
        FindScroller(_window!)?.ScrollToEnd();
        await Task.Delay(200);
        Capture(Path.Combine(folder, $"{theme}-Game.Crashes.End.png"));
    }

    /// <summary>A few moments of the moving drawing, and what it costs while nothing else happens.</summary>
    private async Task CaptureMotionAsync(string folder)
    {
        var shell = _shell!;
        Controls.Stage.MovesInBackground = true;
        Motion.Mode = Core.Settings.AnimationModes.On;
        await shell.NavigateAsync(shell.Startup);
        Motion.Disabled = false;
        async Task Shoot(string name, int wait)
        {
            await Task.Delay(wait);
            Capture(Path.Combine(folder, $"motion-{name}.png"));
        }

        await shell.NavigateAsync(shell.Dashboard);
        await Shoot("1-home", 1200);
        await shell.NavigateAsync(shell.Cleaner);
        await Shoot("2-on-the-way", 250);
        await Shoot("3-drive", 1000);
        // Nothing is deleted; only the drawing is told so.
        shell.Stage.Cleared = shell.Stage.Blocks.Count(block => block.IsSelected) / 2;
        await Shoot("4-blocks", 500);
        shell.Stage.Cleared = 0;
        await shell.NavigateAsync(shell.Dashboard);
        await Task.Delay(1500);

        using var process = Process.GetCurrentProcess();
        async Task<double> Cost()
        {
            process.Refresh();
            var (before, clock) = (process.TotalProcessorTime, Stopwatch.StartNew());
            await Task.Delay(4000);
            process.Refresh();
            return (process.TotalProcessorTime - before) / clock.Elapsed / Environment.ProcessorCount * 100;
        }

        var moving = await Cost();
        Motion.Disabled = true;
        var still = await Cost();
        Controls.Stage.MovesInBackground = false;
        await File.WriteAllTextAsync(Path.Combine(folder, "motion.txt"),
            string.Create(CultureInfo.InvariantCulture, $"Moving: {moving:0.00} % processor\nStill: {still:0.00} % processor\n"));
    }

    /// <summary>Writes down what Lumenox costs while it only sits in the tray, after every page was open.</summary>
    private async Task MeasureBackgroundAsync(string path)
    {
        using var process = Process.GetCurrentProcess();
        string Memory()
        {
            process.Refresh();
            return $"{process.WorkingSet64 >> 20} MB in use, {process.PrivateMemorySize64 >> 20} MB reserved";
        }

        var open = Memory();
        _window!.Hide();
        await Task.Delay(500);
        QuietMode.Enter();
        using var watcher = new CrashWatcher(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), () => { });
        using var focus = new FocusWatcher(_ => { });
        await Task.Delay(1000);
        process.Refresh();
        var before = process.TotalProcessorTime;
        var clock = Stopwatch.StartNew();
        await Task.Delay(TimeSpan.FromSeconds(10));
        var tray = Memory();
        var cost = (process.TotalProcessorTime - before) / clock.Elapsed / Environment.ProcessorCount * 100;
        await File.WriteAllTextAsync(path, string.Create(CultureInfo.InvariantCulture, $"Open: {open}\nTray: {tray}, {cost:0.000} % processor\n"));
    }

    /// <summary>Opens another program and waits to be told that this one was left. Only in CI, because it takes the screen.</summary>
    private async Task CheckFocusAsync(string path)
    {
        _window!.Activate();
        await Task.Delay(500);
        var left = new List<string>();
        using var focus = new FocusWatcher(left.Add);
        using (var other = Process.Start("charmap.exe"))
        {
            for (var i = 0; i < 20 && left.Count == 0; i++)
            {
                await Task.Delay(250);
            }

            other.Kill();
        }

        await File.WriteAllTextAsync(path, $"Watching: {focus.IsWatching}, left: {string.Join(", ", left)}\n");
    }

    /// <summary>
    /// Opens every page and saves a picture of it. XAML mistakes only surface when a view is built,
    /// so CI runs this on Windows. No update check is made and no setting is changed.
    /// </summary>
    /// <param name="only">The keys of a few pages, for a quick look while working on them.</param>
    private async Task RunSmokeTestAsync(string folder, string[]? only)
    {
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        using var bindingLog = new TextWriterTraceListener(Path.Combine(folder, "binding-errors.log"));
        PresentationTraceSources.DataBindingSource.Listeners.Add(bindingLog);

        var shell = _shell!;
        var pages = shell.Pages.Append(shell.Settings).Where(page => only is null || only.Contains(page.Key)).ToArray();
        foreach (var (theme, language) in new[] { ("dark", "tr"), ("light", "en") })
        {
            shell.SetLanguage(language);
            shell.SetView(theme == "dark" ? Core.Settings.ViewModes.Expert : Core.Settings.ViewModes.Simple);
            _appearance!.Apply(theme, "aurora");
            shell.RaiseTheme();
            CheckTheme(theme);
            foreach (var page in pages)
            {
                await shell.NavigateAsync(page);
                if (page == shell.History)
                {
                    // A message with a button is otherwise never drawn here.
                    shell.History.Announce(shell.Services.Text["Power.Activated"], new ChangeEntry());
                }

                for (var i = 0; i < 2; i++)
                {
                    await Task.Delay(900);
                    await shell.TickAsync();
                }

                Capture(Path.Combine(folder, $"{theme}-{page.Key}.png"));
                if (theme == "light")
                {
                    var (stops, missed) = AccessCheck.TabOrder((UIElement)_window!.Content);
                    File.AppendAllLines(Path.Combine(folder, "tab-order.txt"), stops.Prepend($"== {page.Key}"));
                    File.AppendAllLines(Path.Combine(folder, "access-problems.log"), missed.Select(place => $"{page.Key}: Tab does not reach {place}"));
                }

                if (page == shell.Game)
                {
                    foreach (var section in shell.Game.Sections.Skip(1))
                    {
                        await shell.Game.SelectAsync(section);
                        await Task.Delay(600);
                        Capture(Path.Combine(folder, $"{theme}-{section.Key}.png"));
                    }

                    await CaptureCrashesAsync(folder, theme);

                    await shell.Game.SelectAsync(shell.Game.Sections[0]);
                }

                if (page == shell.Computer)
                {
                    await CaptureUpdatesAsync(folder, theme);
                }

                if (page == shell.Dashboard)
                {
                    shell.Search.OpenCommand.Execute(null);
                    shell.Search.Typed = "dis";
                    await Task.Delay(200);
                    Capture(Path.Combine(folder, $"{theme}-search.png"));
                    shell.Search.CloseCommand.Execute(null);
                    await shell.Feedback.OpenCommand.ExecuteAsync();
                    shell.Feedback.Message = theme == "dark" ? "Ekranlar sayfası ikinci ekranı göstermiyor." : "The Displays page does not show my second screen.";
                    shell.Feedback.Contact = "ada";
                    await Task.Delay(400);
                    Capture(Path.Combine(folder, $"{theme}-feedback.png"));
                    shell.Feedback.CloseCommand.Execute(null);
                    // The question about statistics waits for the one about motion.
                    shell.Dashboard.KeepStillCommand.Execute(null);
                    await shell.Dashboard.ShowStatisticsCommand.ExecuteAsync();
                    await Task.Delay(400);
                    Capture(Path.Combine(folder, $"{theme}-ask.png"));
                }

                if (page == shell.Repair && !shell.Repair.HasFine)
                {
                    await shell.Repair.CheckCommand.ExecuteAsync();
                    await Task.Delay(300);
                }

                if (page == shell.Network && !shell.Network.HasStations)
                {
                    await shell.Network.CheckCommand.ExecuteAsync();
                    await shell.Network.MeasureDnsCommand.ExecuteAsync();
                    await Task.Delay(300);
                }

                if (page == shell.Processes && shell.Processes.Items.FirstOrDefault(item => item.CanClose) is { } program)
                {
                    program.ToggleCommand.Execute(null);
                    await Task.Delay(300);
                    Capture(Path.Combine(folder, $"{theme}-{page.Key}-open.png"));
                    program.ToggleCommand.Execute(null);
                }

                if (page == shell.Cleaner && shell.Cleaner.Items.FirstOrDefault(item => item.HasFiles) is { } category)
                {
                    category.IsOpen = true;
                    await Task.Delay(300);
                    Capture(Path.Combine(folder, $"{theme}-{page.Key}-open.png"));
                    category.IsOpen = false;
                }

                if (page == shell.Tweaks)
                {
                    // Far down the page, so it is searched for.
                    shell.Tweaks.Search = shell.Services.Text["Tweak.fast-startup-off.Title"];
                    await Task.Delay(300);
                    Capture(Path.Combine(folder, $"{theme}-{page.Key}-administrator.png"));
                    shell.Tweaks.Search = string.Empty;
                }
            }
        }

        await CheckKeysAsync(folder);
        // High contrast with two of the colour sets that come with Windows, without switching anything in Windows.
        foreach (var (name, colors) in new[]
        {
            ("contrast", new ContrastColors(Colors.Black, Colors.White, Color.FromRgb(0xD6, 0xB4, 0xFD), Color.FromRgb(0x2B, 0x2B, 0x2B))),
            ("desert", new ContrastColors(Color.FromRgb(0xFF, 0xFA, 0xEF), Color.FromRgb(0x3D, 0x3D, 0x3D), Color.FromRgb(0x90, 0x39, 0x09), Color.FromRgb(0xFF, 0xF5, 0xE3)))
        })
        {
            _appearance!.Contrast = colors;
            _appearance.Apply("system", "aurora");
            shell.RaiseTheme();
            foreach (var page in name == "contrast" ? pages : pages.Take(1))
            {
                await shell.NavigateAsync(page);
                await Task.Delay(500);
                Capture(Path.Combine(folder, $"{name}-{page.Key}.png"));
            }
        }

        _appearance!.Contrast = null;
        _appearance.Apply("light", "aurora");
        shell.RaiseTheme();
        await CaptureMotionAsync(folder);
        if (only is not null)
        {
            Finish();
            return;
        }

        // The smallest window, where the sidebar has to scroll to the last page.
        var (width, height) = (_window!.Width, _window.Height);
        (_window.Width, _window.Height) = (_window.MinWidth, _window.MinHeight);
        foreach (var page in new[] { shell.Pages[0], shell.Pages[^1] })
        {
            await shell.NavigateAsync(page);
            await Task.Delay(900);
            Capture(Path.Combine(folder, $"small-{page.Key}.png"));
        }

        (_window.Width, _window.Height) = (width, height);
        foreach (var (theme, language) in new[] { ("dark", "tr"), ("light", "en") })
        {
            shell.Settings.Theme = shell.Settings.Themes.Single(option => option.Value == theme);
            shell.SetLanguage(language);
            shell.Welcome.Open();
            foreach (var step in Enum.GetValues<WelcomeStep>())
            {
                await Task.Delay(600);
                Capture(Path.Combine(folder, $"{theme}-Welcome.{step}.png"));
                // Waits for the scan; the last step closes the welcome.
                await shell.Welcome.NextCommand.ExecuteAsync();
            }
        }

        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            await CheckFocusAsync(Path.Combine(folder, "focus.txt"));
        }

        await MeasureBackgroundAsync(Path.Combine(folder, "background.txt"));
        Finish();

        void Finish()
        {
            bindingLog.Flush();
            PresentationTraceSources.DataBindingSource.Listeners.Remove(bindingLog);
            // Shutdown keeps an earlier failure code if a handler already set one.
            _window!.AllowClose();
            Shutdown(0);
        }
    }

    /// <summary>The list of pages with the arrow keys, and a question that gives the keyboard back.</summary>
    private async Task CheckKeysAsync(string folder)
    {
        var (shell, window) = (_shell!, _window!);
        await shell.NavigateAsync(shell.Pages[0]);
        string Place() => (Keyboard.FocusedElement as FrameworkElement) switch
        {
            null => string.Empty,
            { DataContext: PageViewModel page } element and System.Windows.Controls.Button => page.Key,
            var element => element.Name
        };
        var places = new List<string>();
        AccessCheck.Press(window, Key.F6);
        if (Keyboard.FocusedElement is null or Window)
        {
            return;
        }

        places.Add(Place());
        AccessCheck.Press(window, Key.Down);
        places.Add(Place());
        var answer = shell.Dialog.ConfirmAsync("Lumenox", "?", "Ok");
        await Task.Delay(300);
        places.Add(Place());
        shell.Dialog.CancelCommand.Execute(null);
        await answer;
        await Task.Delay(300);
        places.Add(Place());
        shell.Search.OpenCommand.Execute(null);
        await Task.Delay(300);
        places.Add(Place());
        shell.Search.CloseCommand.Execute(null);
        await Task.Delay(300);
        places.Add(Place());
        var expected = $"{shell.Pages[0].Key} {shell.Pages[1].Key} DialogCancel {shell.Pages[1].Key} Box {shell.Pages[1].Key}";
        if (string.Join(' ', places) != expected)
        {
            File.AppendAllLines(Path.Combine(folder, "access-problems.log"), [$"keys: expected {expected} but was {string.Join(' ', places)}"]);
        }
    }

    /// <summary>The one that holds the page; the sidebar has its own.</summary>
    private static System.Windows.Controls.ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (var i = VisualTreeHelper.GetChildrenCount(parent) - 1; i >= 0; i--)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is System.Windows.Controls.ScrollViewer { ScrollableHeight: > 0, IsVisible: true, DataContext: GameViewModel } found)
            {
                return found;
            }

            if (FindScroller(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    /// <summary>A palette that did not switch, or lost library brushes, still renders without any error.</summary>
    private void CheckTheme(string theme)
    {
        var window = ((SolidColorBrush)FindResource("App.Window")).Color;
        if ((theme == "dark") != (window.R < 128))
        {
            throw new InvalidOperationException($"The {theme} palette was not applied (window colour {window}).");
        }

        // Switches and check boxes are drawn with these; without them they are invisible.
        if (TryFindResource("TextFillColorPrimaryBrush") is not SolidColorBrush text || (theme == "dark") != (text.Color.R > 128))
        {
            throw new InvalidOperationException($"The control library's {theme} theme is missing.");
        }

        var switchColor = (TryFindResource("ToggleSwitchFillOn") as SolidColorBrush)?.Color;
        if (!Equals(switchColor, TryFindResource("SystemAccentColorPrimary")))
        {
            throw new InvalidOperationException($"Switches kept an old accent in the {theme} theme ({switchColor}).");
        }
    }

    private void Capture(string path)
    {
        var root = (FrameworkElement)_window!.Content;
        root.UpdateLayout();
        File.AppendAllLines(Path.Combine(Path.GetDirectoryName(path)!, "access-problems.log"),
            AccessCheck.Problems(root).Distinct().Select(problem => $"{Path.GetFileNameWithoutExtension(path)}: {problem}"));
        var bitmap = new RenderTargetBitmap(
            Math.Max(1, (int)root.ActualWidth), Math.Max(1, (int)root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static string? Argument(string[] arguments, string name)
    {
        var index = Array.FindIndex(arguments, argument => argument.Equals(name, StringComparison.OrdinalIgnoreCase));
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : null;
    }

    private static void WaitForPreviousProcess(string? processId)
    {
        if (!int.TryParse(processId, out var id))
        {
            return;
        }

        try
        {
            using var process = Process.GetProcessById(id);
            process.WaitForExit(20000);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It has already exited.
        }
    }

    private static void RemoveOldDownloads(string directory, Version current)
    {
        try
        {
            if (!Directory.Exists(directory))
            {
                return;
            }

            foreach (var folder in Directory.GetDirectories(directory))
            {
                if (VersionNumbers.TryParse(Path.GetFileName(folder), out var version) && version <= current)
                {
                    Directory.Delete(folder, recursive: true);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The installer that just ran may still hold its file; it is removed next time.
        }
    }

    private static (string Owner, string Repository, string Statistics, string Feedback) ReadUpdateRepository()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ControlCenter.App.UpdateRepository.json")
            ?? throw new InvalidOperationException("The update repository setting is missing.");
        using var document = JsonDocument.Parse(stream);
        return (document.RootElement.GetProperty("owner").GetString()!, document.RootElement.GetProperty("repository").GetString()!,
            document.RootElement.GetProperty("statistics").GetString()!, document.RootElement.GetProperty("feedback").GetString()!);
    }
}

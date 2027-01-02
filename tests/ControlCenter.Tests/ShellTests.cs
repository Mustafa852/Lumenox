using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;
using ControlCenter.Core.Updates;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.Tests;

/// <summary>Builds every page against fake hardware, so view model mistakes show up without Windows.</summary>
internal sealed class ShellTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeShell _windows = new();
    private readonly FakeFans _fans = new();
    private readonly FakeHardware _hardware = new();
    private readonly FakeDisplays _displays = new();
    private readonly FakeMemory _memory = new();
    private readonly FakeProcesses _processes = new();
    private readonly FakeProbe _probe = new();
    private readonly FakeAppearance _appearance = new();
    private readonly FakeGitHub _github = new();
    private readonly FakeUsageServer _usage = new();
    private readonly FakeFeedbackServer _feedback = new();
    private readonly FakeComputer _computer = new();
    private readonly List<string> _launched = new();
    private readonly FakePrograms _programs = new();
    private readonly FakeMeters _meters = new();
    private readonly FakeRepair _repair = new();
    private readonly FakeChecker _checker = new();
    private readonly FakeInstaller _installer = new();
    private readonly FakeCrashes _crashes = new();
    private FakeMachine? _machine;

    private sealed class FakeAppearance : IAppearanceHost
    {
        public (string Theme, string Accent) Applied { get; private set; }
        public bool IsWindowHidden { get; set; }
        public bool IsHighContrast { get; set; }
        public bool IsDark => Applied.Theme != "light";
        public bool IsWindowsStill { get; set; }
        public string Animations { get; private set; } = string.Empty;
        public void Apply(string theme, string accent) => Applied = (theme, accent);
        public void SetAnimations(string mode) => Animations = mode;
    }

    /// <summary>What the user answers to every question.</summary>
    private bool _accept = true;

    private Shell Build(string language = "tr")
    {
        var settings = new SettingsStore(Path.Combine(_folder.Path, "data"));
        settings.Current.Language = language;
        var power = new FakePower();
        var application = Path.Combine(_folder.Path, "app");
        var shell = new Shell(new AppServices
        {
            Text = new Localizer(language),
            Settings = settings,
            Hardware = _hardware,
            Fans = _fans,
            Displays = _displays,
            Processes = _processes,
            Memory = _memory,
            Power = power,
            Shell = _windows,
            Appearance = _appearance,
            Tweaks = new TweakEngine(_registry, new FakeTaskbar(), power, new FakeNotifier(), _machine = new FakeMachine(_registry), _folder.Path, 22631,
                new GpuScheduling(true, false)),
            Programs = _programs,
            Measurer = new Measurer(_meters.PingAsync, _meters, _meters, TimeSpan.Zero, Path.Combine(_folder.Path, "measurements.json")),
            Repair = _repair,
            Checker = _checker,
            Installer = _installer,
            Crashes = _crashes,
            GameSettings = new GameSettingsFolder(Path.Combine(_folder.Path, "l")),
            GameScreen = new GameScreen(_registry, Path.Combine(_folder.Path, "l"), Path.Combine(_folder.Path, "data", "game-changes.json")),
            Switches = new SwitchLog(Path.Combine(_folder.Path, "data", "game-switches.json")),
            Heat = new HeatLog(Path.Combine(_folder.Path, "data", "crash-heat.json")),
            Scheduling = new GpuScheduling(true, false),
            Startup = new StartupManager(_registry, Path.Combine(_folder.Path, "startup"), string.Empty),
            Autostart = new AutostartSetting(_registry, "Lumenox.exe"),
            Cleanup = new CleanupService(new CleanupFolders(
                Path.Combine(_folder.Path, "temp"), Path.Combine(_folder.Path, "w"),
                Path.Combine(_folder.Path, "l"), Path.Combine(_folder.Path, "p")), new FakeRecycleBin()),
            Network = new NetworkMonitor(),
            Probe = _probe,
            System = new SystemInformation("Windows 11", "Test PC", null, null, 22631),
            Updates = new UpdateManager(_github.Client(), settings,
                new InstallEnvironment(new Version(2, 0, 0, 0), UpdatePackageKind.Installer, application,
                    Path.Combine(application, "Lumenox.exe"), Path.Combine(_folder.Path, "downloads")),
                start =>
                {
                    _launched.Add(string.Join(' ', start.ArgumentList));
                    return true;
                }),
            Usage = _usage,
            Feedback = _feedback,
            DataDirectory = _folder.Path,
            Computer = _computer,
            Online = new OnlineChecker(_computer, _computer, _computer, _computer, _computer, Path.Combine(_folder.Path, "online.json"))
        });

        // Say yes to every question, as the user would.
        shell.Dialog.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DialogViewModel.IsOpen) && shell.Dialog.IsOpen)
            {
                _ = Task.Run(() => (_accept ? shell.Dialog.AcceptCommand : shell.Dialog.CancelCommand).Execute(null));
            }
        };
        return shell;
    }

    private static void NoErrors(Shell shell)
    {
        var errors = shell.Toasts.Items.Where(toast => toast.Kind == ToastKind.Error).Select(toast => toast.Message).ToArray();
        Assert.True(errors.Length == 0, "errors: " + string.Join(" | ", errors));
    }

    [Test]
    public async Task Every_page_opens_in_both_languages()
    {
        _folder.File("temp/old.tmp", "1234", TimeSpan.FromDays(1));
        _registry.Write(Core.Abstractions.RegistryRoot.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run",
            "Chat", Core.Abstractions.RegistryData.Text("chat.exe"));
        var shell = Build();
        shell.SetView(ViewModes.Expert);
        foreach (var language in new[] { "tr", "en", "tr" })
        {
            shell.SetLanguage(language);
            foreach (var page in shell.Pages.Append(shell.Settings))
            {
                await shell.NavigateAsync(page);
                await shell.TickAsync();
                await shell.TickAsync();
                Assert.False(page.Title.StartsWith("Nav.", StringComparison.Ordinal), "untranslated title " + page.Title);
            }
        }

        NoErrors(shell);
        Assert.Equal(4, shell.Dashboard.Figures.Count);
        Assert.Equal(2, shell.Monitors.Displays.Count);
        // Recall exists only from 24H2 on; this computer is on 23H2. Nobody switched its crash records off.
        Assert.Sequence(["recall-off", TweakCatalog.CrashRecordsId], TweakCatalog.All.Select(tweak => tweak.Id)
            .Except(shell.Tweaks.Sections.SelectMany(section => section.Items).Select(item => item.Definition.Id)));
    }

    [Test]
    public async Task Changing_the_theme_and_accent_applies_and_saves_them()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Settings);
        shell.Settings.Theme = shell.Settings.Themes.Single(option => option.Value == "dark");
        shell.Settings.AccentOptions.Single(option => option.Id == "rose").SelectCommand.Execute(null);
        Assert.Equal(("dark", "rose"), _appearance.Applied);
        Assert.Equal("rose", new SettingsStore(Path.Combine(_folder.Path, "data")).Current.Accent);
        shell.Settings.Language = shell.Settings.Languages.Single(option => option.Value == "en");
        Assert.Equal("Settings", shell.Settings.Title);
        NoErrors(shell);
    }

    [Test]
    public async Task Profiles_save_and_apply_brightness()
    {
        var shell = Build();
        await shell.Monitors.ApplyProfileAsync("Night");
        Assert.Sequence([("one", 30), ("two", 30)], _displays.Brightness);
        await shell.Monitors.SaveProfileCommand.ExecuteAsync();
        await shell.Monitors.ApplyProfileAsync("Game");
        await shell.Monitors.ApplyProfileAsync("Custom");
        Assert.Equal(30, (int)shell.Monitors.Displays[0].Brightness!.Value);
        NoErrors(shell);
    }

    [Test]
    public async Task Fans_are_commanded_only_when_the_user_moves_a_slider()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Hardware);
        var fan = shell.Hardware.Fans.Single();

        // The fan reports 20% while the slider starts at 30%: a clamped echo must not take control.
        fan.Percent = 30;
        Assert.Equal(0, _fans.Commands.Count);
        Assert.False(fan.IsManual);

        fan.Percent = 70;
        Assert.Sequence([("fan1", 70)], _fans.Commands);
        Assert.True(fan.IsManual);

        _hardware.CpuTemperature = 92;
        await shell.Telemetry.PollAsync();
        shell.Hardware.EnforceFanSafety();
        Assert.False(fan.IsManual);
        Assert.Equal(1, _fans.Resets);
    }

    [Test]
    public async Task A_manual_fan_is_watched_from_any_page()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Hardware);
        var fan = shell.Hardware.Fans.Single();
        fan.Percent = 70;
        await shell.NavigateAsync(shell.Tweaks);

        _hardware.CpuTemperature = 92;
        await shell.OnTimerAsync(windowVisible: true);
        Assert.False(fan.IsManual);
        Assert.Equal(1, _fans.Resets);
    }

    [Test]
    public async Task The_cleaner_keeps_what_the_user_unticked()
    {
        _folder.File("temp/old.tmp", "1234", TimeSpan.FromDays(1));
        var shell = Build();
        await shell.NavigateAsync(shell.Cleaner);
        var temporary = shell.Cleaner.Items.Single(item => item.Scan.Kind == CleanupCategoryKind.UserTemporaryFiles);
        Assert.True(temporary.IsSelected);
        temporary.IsSelected = false;

        await shell.Cleaner.ScanCommand.ExecuteAsync();
        shell.SetLanguage("en");
        Assert.False(shell.Cleaner.Items.Single(item => item.Scan.Kind == CleanupCategoryKind.UserTemporaryFiles).IsSelected);
    }

    [Test]
    public async Task Try_again_repeats_a_failed_check()
    {
        var shell = Build();
        _github.Offline = true;
        await shell.Updates.CheckCommand.ExecuteAsync();
        _github.Offline = false;
        await shell.Updates.PrimaryCommand.ExecuteAsync();
        Assert.True(shell.Updates.IsBannerVisible);
    }

    [Test]
    public async Task Confirmed_actions_run()
    {
        _folder.File("temp/old.tmp", "1234", TimeSpan.FromDays(1));
        var shell = Build();
        await shell.Cleaner.RelieveMemoryAsync();
        Assert.Equal(1, _memory.Calls);
        Assert.True(shell.Cleaner.HasMemoryResult);

        await shell.NavigateAsync(shell.Cleaner);
        await shell.Cleaner.CleanCommand.ExecuteAsync();
        Assert.True(shell.Cleaner.HasResult);
        Assert.False(File.Exists(Path.Combine(_folder.Path, "temp", "old.tmp")));

        await shell.NavigateAsync(shell.Tweaks);
        var dark = shell.Tweaks.Sections.SelectMany(section => section.Items).Single(item => item.Definition.Id == "dark-mode");
        dark.IsOn = true;
        await Until(() => shell.Tweaks.HasAnyBackup);
        await shell.Tweaks.RestoreAllCommand.ExecuteAsync();
        Assert.False(shell.Tweaks.HasAnyBackup);
        NoErrors(shell);
    }

    [Test]
    public async Task A_change_can_be_undone_from_its_message_and_stays_in_the_history()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.History);
        Assert.True(shell.History.IsEmpty);

        await shell.NavigateAsync(shell.Tweaks);
        shell.Tweaks.Sections.SelectMany(section => section.Items).Single(item => item.Definition.Id == "explorer-visibility").IsOn = true;
        await Until(() => shell.Toasts.Items.Any(toast => toast.HasAction));
        await shell.NavigateAsync(shell.History);
        var line = shell.History.Items.Single();
        Assert.True(line.CanUndo);
        Assert.Equal("HideFileExt: yok → 0", line.Details[0].Text);

        shell.Toasts.Items.Single(toast => toast.HasAction).ActionCommand!.Execute(null);
        await Until(() => shell.History.Items.Single().IsUndone);
        Assert.False(shell.History.HasAnyBackup);
        Assert.Equal<int?>(null, _registry.Number(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt"));
        NoErrors(shell);
    }

    [Test]
    public async Task Nothing_is_asked_online_before_the_user_allows_it()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Computer);
        Assert.True(shell.Computer.NeedsConsent);
        await shell.Computer.CheckCommand.ExecuteAsync();
        Assert.Equal(0, _computer.Asked);
        Assert.Equal("Kontrol edilmedi", shell.Computer.Items.First(item => item.Card.Part == ComputerPart.Graphics).State);

        await shell.Computer.AllowCommand.ExecuteAsync();
        Assert.Equal(4, _computer.Asked);
        Assert.False(shell.Computer.NeedsConsent);
        var card = shell.Computer.Items.First(item => item.Card.Part == ComputerPart.Graphics);
        Assert.Equal("Güncelleme var", card.State);
        Assert.Sequence(["Kurulu: 610.10 · 1 Mart 2026", "En yeni: 621.47 · 1 Aralık 2026"], card.Lines);
        card.LinkCommand.Execute(null);
        Assert.Equal("https://www.nvidia.com/en-us/drivers/details/1/", _windows.Opened.Last());

        // The answers last a day, and switching off in the settings hides them again.
        await shell.NavigateAsync(shell.Dashboard);
        await shell.NavigateAsync(shell.Computer);
        Assert.Equal(4, _computer.Asked);
        shell.Settings.AllowOnlineChecks = false;
        await shell.ActivateCurrentAsync();
        Assert.True(shell.Computer.NeedsConsent);
        Assert.Equal("Kontrol edilmedi", shell.Computer.Items.First(item => item.Card.Part == ComputerPart.Graphics).State);
        NoErrors(shell);
    }

    [Test]
    public async Task Without_internet_the_page_says_so_and_keeps_working()
    {
        var shell = Build();
        _computer.Offline = true;
        await shell.NavigateAsync(shell.Computer);
        await shell.Computer.AllowCommand.ExecuteAsync();
        foreach (var part in new[] { ComputerPart.Graphics, ComputerPart.Chipset, ComputerPart.Drivers, ComputerPart.Programs })
        {
            Assert.Equal("Kontrol edilemedi", shell.Computer.Items.First(item => item.Card.Part == part).State);
        }

        Assert.Equal("Sorun görülmedi", shell.Computer.Items.First(item => item.Card.Part == ComputerPart.Memory).State);
        NoErrors(shell);
    }

    [Test]
    public async Task A_picture_nobody_confirms_goes_back()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Monitors);
        shell.Services.Settings.Current.ConfirmChanges = false;
        _accept = false;

        await shell.Monitors.Displays[0].RefreshRateChosen!(shell.Monitors.Displays[0], new Choice(144, "144 Hz"));
        // The new rate is only saved once it is confirmed.
        Assert.Sequence([(144, false), (60, true)], _displays.RefreshRates);
        await shell.Monitors.Displays[0].HdrChosen!(shell.Monitors.Displays[0], true);
        Assert.Sequence([true, false], _displays.Hdr);

        _accept = true;
        await shell.Monitors.Displays[0].RefreshRateChosen!(shell.Monitors.Displays[0], new Choice(144, "144 Hz"));
        Assert.Sequence([(144, false), (144, true)], _displays.RefreshRates.Skip(2));
        NoErrors(shell);
    }

    [Test]
    public async Task Undoing_everything_asks_about_values_changed_elsewhere()
    {
        const string mouse = @"Control Panel\Desktop";
        var shell = Build();
        await shell.Services.Tweaks.SetAsync("fast-menus", true);
        await shell.Services.Tweaks.SetAsync("dark-mode", true);
        _registry.Write(Core.Abstractions.RegistryRoot.CurrentUser, mouse, "MenuShowDelay", Core.Abstractions.RegistryData.Text("200"));

        // Yes to "undo everything", no to overwriting.
        var questions = 0;
        shell.Dialog.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(DialogViewModel.Title))
            {
                _accept = ++questions == 1;
            }
        };
        await shell.History.RestoreAllCommand.ExecuteAsync();
        Assert.Equal(2, questions);
        Assert.Equal("200", _registry.Read(Core.Abstractions.RegistryRoot.CurrentUser, mouse, "MenuShowDelay")!.Data as string);
        Assert.False(shell.Services.Tweaks.HasBackup("dark-mode"));
        Assert.True(shell.Services.Tweaks.HasBackup("fast-menus"));
        NoErrors(shell);
    }

    [Test]
    public async Task Protected_processes_cannot_be_ended()
    {
        var shell = Build();
        var page = shell.Pages.OfType<ProcessesViewModel>().Single();
        await shell.NavigateAsync(page);
        Assert.False(page.Items.Single(item => item.Name == "explorer").CanEnd);
        Assert.Equal("browser", page.Items[0].Name);
        page.Order = ProcessOrder.Cpu;
        Assert.Equal("editor", page.Items[0].Name);
        page.Search = "brow";
        Assert.Equal(1, page.Items.Count);
        await page.Items[0].EndCommand.ExecuteAsync();
        NoErrors(shell);
    }

    [Test]
    public async Task The_largest_programs_keep_their_tower_and_slowing_one_can_be_taken_back()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Processes);
        Assert.Equal(StageScene.Processes, shell.Stage.Scene);
        int SlotOf(string name) => shell.Stage.Towers.Single(tower => tower.Name == name).Slot;
        var (browser, editor) = (SlotOf("browser"), SlotOf("editor"));
        _processes.Groups[1] = _processes.Groups[1] with { MemoryBytes = 4000L << 20 };
        _processes.Groups.RemoveAt(2);
        await shell.Processes.TickAsync();
        Assert.Equal((browser, editor), (SlotOf("browser"), SlotOf("editor")));
        Assert.False(shell.Stage.Towers.Any(tower => tower.Name == "explorer"));

        var item = shell.Processes.Items.Single(row => row.Name == "editor");
        await item.SlowCommand.ExecuteAsync();
        Assert.True(item.Group.IsSlowed);
        await item.SlowCommand.ExecuteAsync();
        Assert.False(item.Group.IsSlowed);

        shell.Processes.Filters[3].SelectCommand.Execute(null);
        Assert.Equal(0, shell.Processes.Items.Count);
        NoErrors(shell);
    }

    [Test]
    public async Task The_connection_check_names_the_station_that_loses_packets()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Network);
        shell.Network.Pause = TimeSpan.Zero;
        await shell.Network.CheckCommand.ExecuteAsync();
        Assert.Equal(shell.Services.Text["Network.Verdict.Good.Title"], shell.Network.Heading);
        Assert.Equal(3, shell.Network.Stations.Count);
        Assert.True(shell.Stage.Packet is null && shell.Stage.Hops.All(hop => hop.Result is not null));

        _probe.LostAt.Add(FakeProbe.Internet);
        await shell.Network.CheckCommand.ExecuteAsync();
        Assert.Equal(shell.Services.Text["Network.Verdict.Provider.Title"], shell.Network.Heading);
        Assert.False(shell.Network.Stations[2].IsFine);

        _probe.LostAt.Add(FakeProbe.Modem);
        await shell.Network.CheckCommand.ExecuteAsync();
        Assert.Equal(shell.Services.Text["Network.Verdict.Modem.Title"], shell.Network.Heading);
        NoErrors(shell);
    }

    [Test]
    public async Task Search_finds_settings_and_tools_without_special_letters()
    {
        var shell = Build();
        shell.Search.OpenCommand.Execute(null);
        Assert.True(shell.Search.IsOpen && !shell.IsContentEnabled);
        shell.Search.Typed = "yazici kuyrugu";
        Assert.Equal(shell.Services.Text["Repair.Tool.print-queue.Title"], shell.Search.Selected!.Title);
        await shell.Search.RunCommand.ExecuteAsync();
        Assert.True(ReferenceEquals(shell.Repair, shell.Current) && !shell.Search.IsOpen);
        Assert.True(shell.Repair.Groups.SelectMany(group => group.Tools).Single(tool => tool.Tool.Id == RepairTools.PrintQueue).IsOpen);

        shell.Search.OpenCommand.Execute(null);
        shell.Search.Typed = "qqqq";
        Assert.True(shell.Search.NoMatch && shell.Search.Selected is null);

        foreach (var letter in "aeiournslt")
        {
            shell.Search.Typed = letter.ToString();
            foreach (var item in shell.Search.Results)
            {
                // A missing text would show its key.
                Assert.False(new[] { item.Title, item.Place, item.Body }.Any(text => text.Contains('.') && !text.Contains(' ')), item.Title + item.Body);
            }
        }

        // A page comes before a setting that only mentions the word.
        shell.Search.Typed = "onarim";
        Assert.True(shell.Search.Results[0].Title == shell.Repair.Title);
        shell.Search.Move(-1);
        Assert.Equal(shell.Search.Results[0], shell.Search.Selected);
    }

    [Test]
    public async Task Another_dns_server_can_be_chosen_and_taken_back()
    {
        const string key = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\" + FakeProbe.Card;
        _registry.Write(RegistryRoot.LocalMachine, key, "NameServer", RegistryData.Text("10.0.0.1"));
        object? Now() => _registry.Read(RegistryRoot.LocalMachine, key, "NameServer")?.Data;

        var shell = Build();
        await shell.NavigateAsync(shell.Network);
        await shell.Network.MeasureDnsCommand.ExecuteAsync();
        Assert.Equal("quad9", shell.Network.Servers.Single(item => item.IsFastest).Id);

        await shell.Network.Servers.Single(item => item.Id == "quad9").UseCommand.ExecuteAsync();
        Assert.Equal("9.9.9.9,149.112.112.112", Now());
        Assert.Equal("9.9.9.9,149.112.112.112", _machine!.Dns.Single().Servers);

        await shell.Network.Servers.Single(item => item.Id == "google").UseCommand.ExecuteAsync();
        await shell.NavigateAsync(shell.History);
        Assert.Equal("Quad9 → Google", shell.History.Items[0].Change);

        // The older change first: its original goes over to the newer one.
        await shell.Services.Tweaks.UndoAsync(shell.Services.Tweaks.History[1].Entry.Id);
        Assert.Equal("8.8.8.8,8.8.4.4", Now());
        Assert.Equal(0, (await shell.Services.Tweaks.RestoreAllAsync()).Count);
        Assert.Equal("10.0.0.1", Now());
        Assert.Equal("10.0.0.1", _machine.Dns[^1].Servers);
        NoErrors(shell);
    }

    [Test]
    public void The_helper_takes_only_dns_servers_from_its_own_list()
    {
        var card = Guid.NewGuid();
        var request = MachineRequest.Parse(MachineRequest.Dns(card, "quad9", true).ToArguments());
        Assert.True(request is { Action: MachineAction.Dns, Enabled: true });
        foreach (var bad in new[] { new[] { "dns", card.ToString("N"), "6.6.6.6", "ipv4" }, ["dns", "..", "quad9", "ipv4"], ["dns", card.ToString("N"), "quad9"] })
        {
            Assert.True(MachineRequest.Parse(bad.Prepend(MachineRequest.Switch).ToArray()) is null);
        }

        Assert.True(DnsMessage.IsAnswer([0x12, 0x34, 0x81, 0x80, 0, 1, 0, 1, 0, 0, 0, 0], 0x1234));
        Assert.False(DnsMessage.IsAnswer([0x12, 0x34, 0x81, 0x83, 0, 1, 0, 0, 0, 0, 0, 0], 0x1234));
    }

    [Test]
    public async Task Services_of_other_sessions_offer_no_end_button()
    {
        var shell = Build();
        var page = shell.Pages.OfType<ProcessesViewModel>().Single();
        await shell.NavigateAsync(page);
        Assert.False(page.Items.Single(item => item.Name == "backup-service").CanEnd);
        Assert.True(page.Items.Single(item => item.Name == "editor").CanEnd);
    }

    [Test]
    public async Task Rows_stay_put_while_the_pointer_is_on_the_list()
    {
        var shell = Build();
        var page = shell.Pages.OfType<ProcessesViewModel>().Single();
        await shell.NavigateAsync(page);
        string Names() => string.Join(' ', page.Items.Select(item => item.Name));

        page.HoldOrder = true;
        _processes.Groups[1] = _processes.Groups[1] with { MemoryBytes = 2000L << 20 };
        _processes.Groups.RemoveAt(2);
        _processes.Groups.Add(new("new-app", [20], 5000L << 20, 0));
        await page.TickAsync();
        await page.TickAsync();
        Assert.Equal("browser editor backup-service new-app", Names());

        page.HoldOrder = false;
        Assert.Equal("new-app editor browser backup-service", Names());
    }

    [Test]
    public async Task Health_is_not_claimed_before_the_checks_have_run()
    {
        var shell = Build();
        Assert.False(shell.Dashboard.IsHealthy);
        Assert.Equal("—", shell.Dashboard.HealthText);
        Assert.True(shell.Dashboard.Figures.All(figure => figure.Value == "—"));
        Assert.Equal("Bilgisayarına bakıyorum", shell.Dashboard.Heading);

        await shell.ActivateCurrentAsync();
        Assert.Equal(shell.Dashboard.HealthScore.ToString(), shell.Dashboard.HealthText);
        Assert.False(shell.Dashboard.Heading == "Bilgisayarına bakıyorum");
        NoErrors(shell);
    }

    [Test]
    public async Task A_profile_that_changes_nothing_does_not_report_success()
    {
        var shell = Build();
        var result = await shell.Monitors.ApplyProfileAsync("Custom");
        Assert.False(result.Applied);
        Assert.Equal(0, _displays.Brightness.Count);

        result = await shell.Monitors.ApplyProfileAsync("Night");
        Assert.True(result.Applied);
        Assert.Equal(2, _displays.Brightness.Count);
    }

    [Test]
    public async Task Start_up_update_installs_at_once_when_the_window_is_hidden()
    {
        _appearance.IsWindowHidden = true;
        var shell = Build();
        await shell.Updates.RunStartupCheckAsync();
        Assert.True(_windows.ExitRequested);
        Assert.True(_launched.Single().Contains("/RELAUNCHMIN"));
    }

    [Test]
    public async Task Start_up_update_can_be_postponed_during_the_countdown()
    {
        var shell = Build();
        var check = shell.Updates.RunStartupCheckAsync();
        await Until(() => shell.Updates.IsCountingDown);
        Assert.True(shell.Updates.CountdownText.Contains("v2.1.0", StringComparison.Ordinal));
        shell.Updates.PostponeCommand.Execute(null);
        await check;
        Assert.False(_windows.ExitRequested);
        Assert.True(shell.Updates.IsBannerVisible);
        Assert.Equal("• Faster", shell.Updates.ReleaseNotes.Split('\n')[1]);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "condition never became true");
    }

    [Test]
    public async Task A_package_lists_everything_applies_what_is_ticked_and_comes_back()
    {
        var shell = Build();
        await shell.NavigateAsync(shell.Game);
        var packages = shell.Game.Packages;
        await shell.Game.SelectAsync(packages);
        var before = _registry.Dump();

        packages.Select(PackageKind.Game);
        Assert.Equal(before, _registry.Dump());
        // Settings with a side effect are offered but never ticked for the user.
        Assert.Sequence(["power-throttling-off", "background-apps-off"],
            packages.Lines.Where(line => line.CanSelect && !line.IsSelected).Select(line => line.Definition.Id));
        // Game Mode is already on in Windows, so it is shown and left alone.
        Assert.True(packages.Lines.Single(line => line.Definition.Id == TweakCatalog.GameModeId).IsActive);
        Assert.True(packages.Lines.All(line => line.Details.Count == (line.IsActive ? 0 : line.Definition.Changes.Count)));

        packages.Lines.Single(line => line.Definition.Id == "mouse-precision-off").IsSelected = false;
        await packages.ApplyCommand.ExecuteAsync();
        NoErrors(shell);
        Assert.Equal(1, _machine!.Prompts);
        var made = shell.Services.Tweaks.History.Select(record => record.Entry.TweakId).Order().ToArray();
        Assert.Sequence(["game-dvr-off", "gpu-scheduling", "sticky-keys-prompt-off", "widgets-off"], made);

        // Coming back later, the card still knows how to undo it.
        await shell.ActivateCurrentAsync();
        var card = packages.Cards.Single(item => item.Kind == PackageKind.Game);
        Assert.True(card.Applied.Length > 0);
        await card.UndoCommand.ExecuteAsync();
        NoErrors(shell);
        Assert.Equal(before, _registry.Dump());
        Assert.Equal(2, _machine.Prompts);
        Assert.Equal(string.Empty, packages.Cards.Single(item => item.Kind == PackageKind.Game).Applied);
    }

    [Test]
    public async Task Only_picked_programs_are_closed_and_can_be_opened_again()
    {
        var shell = Build();
        var prepare = shell.Game.Prepare;
        await shell.Game.SelectAsync(prepare);
        Assert.Sequence(["Chat", "Player", "Sync"], prepare.Items.Select(item => item.Title));
        Assert.False(prepare.CanClose, "nothing may be picked beforehand");
        await prepare.CloseCommand.ExecuteAsync();
        Assert.Equal(0, _programs.Closed.Count);

        _programs.Outcomes["player"] = CloseOutcome.StillOpen;
        prepare.Items[0].IsSelected = prepare.Items[1].IsSelected = true;
        _accept = false;
        await prepare.CloseCommand.ExecuteAsync();
        Assert.Equal(0, _programs.Closed.Count);
        _accept = true;
        await prepare.CloseCommand.ExecuteAsync();
        Assert.Sequence(["chat", "player"], _programs.Closed);

        Assert.True(prepare.CanReopen);
        await prepare.ReopenCommand.ExecuteAsync();
        Assert.Sequence([@"C:\Apps\chat.exe"], _windows.Opened);
        Assert.False(prepare.CanReopen);
    }

    [Test]
    public async Task Repairs_are_always_asked_about_and_the_network_is_written_down_first()
    {
        var shell = Build();
        shell.Services.Settings.Current.ConfirmChanges = false;
        await shell.NavigateAsync(shell.Repair);
        _accept = false;
        await shell.Repair.RepairCommand.ExecuteAsync();
        await shell.Repair.ResetNetworkCommand.ExecuteAsync();
        Assert.Equal(0, _repair.Repairs + _repair.Resets);

        _accept = true;
        _repair.Answer = MachineResult.Declined;
        await shell.Repair.ResetNetworkCommand.ExecuteAsync();
        Assert.Equal(0, Directory.GetFiles(_folder.Path, "network-before-reset-*").Length);
        Assert.False(shell.Repair.HasNotes);

        _repair.Answer = MachineResult.Partly;
        await shell.Repair.ResetNetworkCommand.ExecuteAsync();
        NoErrors(shell);
        var notes = await File.ReadAllTextAsync(Directory.GetFiles(_folder.Path, "network-before-reset-*").Single());
        Assert.True(notes.Contains("192.168.1.50") && notes.Contains("9.9.9.9") && notes.Contains("192.168.1.1"), notes);
        Assert.True(shell.Repair.HasNotes);
    }

    [Test]
    public async Task The_check_marks_what_it_saw_and_offers_help_only_for_trouble()
    {
        var shell = Build();
        shell.Repair.Pause = TimeSpan.Zero;
        _checker.Findings[SystemCheck.PrintQueue] = new(SystemCheck.PrintQueue, FindingState.Problem, "2");
        _checker.Findings[SystemCheck.MemoryExhausted] = new(SystemCheck.MemoryExhausted, FindingState.Unknown);
        await shell.NavigateAsync(shell.Repair);
        await shell.Repair.CheckCommand.ExecuteAsync();
        Assert.Equal(2, shell.Repair.Findings.Count);
        Assert.Equal(10, shell.Repair.Fine.Count);
        Assert.Equal(shell.Services.Text.Format("Repair.FoundOne", 1), shell.Repair.Heading);
        Assert.False(shell.Stage.Marks[StagePart.Ports]);
        Assert.True(shell.Stage.Marks[StagePart.Disk]);
        Assert.False(shell.Stage.Marks.ContainsKey(StagePart.Memory));
        Assert.True(shell.Stage.Scan is null);
        Assert.Equal(0, _repair.Tools.Count);

        await shell.Repair.Findings[0].ActionCommand!.ExecuteAsync();
        Assert.Sequence([RepairTools.PrintQueue], _repair.Tools);
        Assert.False(shell.Repair.Findings[1].HasAction);
        NoErrors(shell);
    }

    [Test]
    public async Task Every_repair_tool_asks_first_and_reaches_only_its_own_helper()
    {
        var shell = Build();
        shell.SetView(ViewModes.Expert);
        await shell.NavigateAsync(shell.Repair);
        var tools = shell.Repair.Groups.SelectMany(group => group.Tools).ToArray();
        Assert.Equal(RepairTools.All.Count, tools.Length);
        _accept = false;
        foreach (var tool in tools)
        {
            await tool.RunCommand.ExecuteAsync();
        }

        Assert.Equal(0, _repair.Tools.Count + _repair.Repairs + _repair.Resets);
        foreach (var tool in RepairTools.All)
        {
            var request = MachineRequest.Parse(MachineRequest.Tool(tool.Id).ToArguments());
            Assert.Equal(RepairTools.IsHelperTool(tool.Id), request is not null);
            Assert.True(!RepairTools.IsHelperTool(tool.Id) || tool.RequiresAdministrator, tool.Id);
        }

        _accept = true;
        _repair.Scan = new DiskScanStatus(1, DateTimeOffset.Now, 100, DateTimeOffset.Now, 3);
        await tools.Single(tool => tool.Tool.Id == RepairTools.DiskScan).RunCommand.ExecuteAsync();
        Assert.Equal("Warning", tools.Single(tool => tool.Tool.Id == RepairTools.DiskScan).StateColor);
    }

    [Test]
    public async Task A_repair_is_shown_as_running_healthy_or_interrupted()
    {
        var shell = Build();
        var status = new RepairStatus { ProcessId = 1, StartedAt = DateTimeOffset.Now, Step = RepairStep.SystemFiles, Percent = 40, ComponentStoreCode = 0 };
        (_repair.Status, _repair.Running) = (status, true);
        await shell.NavigateAsync(shell.Repair);
        Assert.True(shell.Repair is { IsRunning: true, CanRepair: false, HasResult: false, Percent: 40 });

        _repair.Running = false;
        await shell.TickAsync();
        Assert.True(shell.Repair is { IsRunning: false, CanRepair: true, HasResult: true, StateColor: "Warning", FilesResult: "" });

        _repair.Status = status with { FinishedAt = DateTimeOffset.Now, SystemFiles = SystemFileResult.Healthy };
        await shell.NavigateAsync(shell.Repair);
        Assert.Equal("Success", shell.Repair.StateColor);
        _repair.Status = _repair.Status with { SystemFiles = SystemFileResult.Unknown };
        await shell.NavigateAsync(shell.Repair);
        Assert.Equal("Warning", shell.Repair.StateColor);
    }

    [Test]
    public async Task Measurements_survive_a_restart_and_are_compared()
    {
        var shell = Build();
        var measure = shell.Game.Measure;
        await shell.Game.SelectAsync(measure);
        Assert.False(measure.CanMeasureAfter);
        await measure.BeforeCommand.ExecuteAsync();

        _meters.Ping = 40;
        _meters.Startup = new StartupTimes(13, 9, _meters.Startup.StartedAt!.Value.AddHours(1));
        shell = Build();
        measure = shell.Game.Measure;
        await shell.Game.SelectAsync(measure);
        Assert.True(measure.CanMeasureAfter);
        await measure.AfterCommand.ExecuteAsync();
        NoErrors(shell);
        string Color(MeasureKind kind) => measure.Items.Single(item => item.Kind == kind).StateColor;
        Assert.Equal("Warning", Color(MeasureKind.Ping));
        Assert.Equal("Muted", Color(MeasureKind.MouseRate));
        Assert.Equal("Success", Color(MeasureKind.WindowsStart));
        await measure.ClearCommand.ExecuteAsync();
        Assert.False(measure.HasBefore);
    }

    [Test]
    public async Task The_welcome_goes_from_look_to_scan_to_the_three_findings_that_matter_most()
    {
        _computer.Facts = FakeComputer.Desktop with
        {
            Problems = [new DeviceProblem("Off on purpose", 22), new DeviceProblem("Broken camera", 43)],
            Memory = [new MemoryModule(8L << 30, "DDR4", "F4-3600C18-8GTZR", 3600, 2133)],
            SystemVolume = new VolumeFacts("C:", 10L << 30, 500L << 30)
        };
        var shell = Build();
        var before = _registry.Dump();
        var welcome = shell.Welcome;
        welcome.OpenOnFirstStart();
        Assert.True(welcome is { IsOpen: true, IsLook: true, CanGoBack: false } && !shell.IsContentEnabled);

        welcome.Settings.Language = welcome.Settings.Languages.Single(option => option.Value == "en");
        welcome.Settings.Theme = welcome.Settings.Themes.Single(option => option.Value == "dark");
        Assert.Equal("Step 1 of 3", welcome.StepText);
        Assert.Equal("dark", _appearance.Applied.Theme);

        await welcome.NextCommand.ExecuteAsync();
        Assert.True(welcome is { IsScan: true, IsScanning: false, CanGoBack: true });
        Assert.True(welcome.Checks.All(check => check.State == CheckState.Done));
        Assert.Equal("The scan is done", welcome.StepTitle);

        await welcome.NextCommand.ExecuteAsync();
        Assert.Sequence([FindingKind.Devices, FindingKind.DiskSpace, FindingKind.MemorySpeed], welcome.Findings.Select(item => item.Source.Kind));
        Assert.True(welcome.Findings[0].Text.Contains("Broken camera") && !welcome.Findings[0].Text.Contains("on purpose"), welcome.Findings[0].Text);
        // Both screens below their rate count as one, and so does the single module.
        Assert.True(welcome.MoreText.Contains('2') && !welcome.CanSkip, welcome.MoreText);

        shell.SetLanguage("tr");
        Assert.Equal("1 aygıt çalışmıyor", welcome.Findings[0].Title);

        await welcome.Findings[1].LinkCommand.ExecuteAsync();
        NoErrors(shell);
        Assert.Equal<PageViewModel>(shell.Cleaner, shell.Current);
        Assert.True(!welcome.IsOpen && shell.IsContentEnabled);
        Assert.Equal(before, _registry.Dump());
        Assert.Equal(0, _computer.Asked);

        // It does not come back on its own, but the settings page can bring it back.
        shell = Build();
        shell.Welcome.OpenOnFirstStart();
        Assert.False(shell.Welcome.IsOpen);
        shell.Settings.OpenWelcomeCommand.Execute(null);
        Assert.True(shell.Welcome is { IsOpen: true, IsLook: true });
    }

    [Test]
    public async Task The_welcome_never_calls_something_fine_that_it_could_not_read()
    {
        _computer.Facts = null;
        _displays.Failure = new InvalidOperationException("no display");
        var shell = Build();
        shell.Welcome.Open();
        await shell.Welcome.NextCommand.ExecuteAsync();
        Assert.Sequence([CheckState.Failed, CheckState.Failed, CheckState.Done], shell.Welcome.Checks.Select(check => check.State));
        await shell.Welcome.NextCommand.ExecuteAsync();
        Assert.Equal(0, shell.Welcome.Findings.Count);
        Assert.Equal(shell.Services.Text["Welcome.Findings.NoneKnown"], shell.Welcome.StepTitle);
        Assert.True(shell.Welcome.MoreText.Contains('9'), shell.Welcome.MoreText);
        NoErrors(shell);

        // Once everything can be read, a second look may say so.
        (_computer.Facts, _displays.Failure, _displays.RefreshRate) = (FakeComputer.Desktop, null, 144);
        shell.Welcome.Open();
        await shell.Welcome.NextCommand.ExecuteAsync();
        await shell.Welcome.NextCommand.ExecuteAsync();
        Assert.Equal(shell.Services.Text["Welcome.Findings.None"], shell.Welcome.StepTitle);
        Assert.Equal(string.Empty, shell.Welcome.MoreText);
    }

    [Test]
    public async Task An_update_does_not_restart_Lumenox_during_the_welcome()
    {
        var shell = Build();
        shell.Welcome.Open();
        await shell.Updates.RunStartupCheckAsync();
        Assert.False(shell.Updates.IsCountingDown || _windows.ExitRequested);
        Assert.True(shell.Updates.IsBannerVisible);
    }

    [Test]
    public void Only_new_users_are_welcomed()
    {
        var folder = Path.Combine(_folder.Path, "data");
        // Never started before.
        Assert.True(new SettingsStore(folder).Current.WelcomeDone is null);

        // Closed half way: it is offered again.
        var half = new SettingsStore(folder);
        half.Current.WelcomeDone = false;
        half.Save();
        Assert.Equal<bool?>(false, new SettingsStore(folder).Current.WelcomeDone);
        Assert.Equal("simple", new SettingsStore(folder).Current.View);

        // Settings written by 2.2.0 and older know no welcome.
        File.WriteAllText(Path.Combine(folder, "settings.json"), """{ "Theme": "dark", "Language": "en", "LastSeenVersion": "2.2.0" }""");
        Assert.Equal<bool?>(true, new SettingsStore(folder).Current.WelcomeDone);
        // Nothing may vanish with an update.
        Assert.Equal("expert", new SettingsStore(folder).Current.View);
    }

    [Test]
    public async Task The_sidebar_holds_every_page_once_under_a_translated_heading()
    {
        var shell = Build();
        Assert.Sequence(["Durum", "Performans", "Bakım", "Kişiselleştirme"], shell.Groups.Select(group => group.Title));
        Assert.Equal(12, shell.Pages.Select(page => page.Key).Distinct().Count());
        Assert.Sequence(shell.Groups.SelectMany(group => group.Pages).Select(page => page.Key), shell.Pages.Select(page => page.Key));

        var raised = 0;
        shell.Groups[0].PropertyChanged += (_, _) => raised++;
        shell.SetLanguage("en");
        Assert.True(raised > 0 && shell.Groups[0].Title == "Status");

        // Exactly one entry is marked, whatever group it is in.
        foreach (var page in shell.Pages.Append(shell.Settings))
        {
            await shell.NavigateAsync(page);
            Assert.Equal(page, shell.Pages.Append(shell.Settings).Single(item => item.IsSelected));
        }
    }

    [Test]
    public async Task Updates_are_chosen_confirmed_installed_and_checked()
    {
        _computer.Programs.Clear();
        _computer.Programs.AddRange(
        [
            new ProgramUpdate("7-Zip", "7zip.7zip", "26.06", "26.07") { MachineWide = true },
            new ProgramUpdate("Chat", "Chat.Chat", "1.0", "1.1") { MachineWide = false },
            new ProgramUpdate("Liar", "Liar.Liar", "1.0", "1.1") { MachineWide = false },
            new ProgramUpdate("Studio", "Big.Studio", "3.0", "4.0") { MachineWide = false }
        ]);
        _installer.Open.Add("Chat.Chat");
        var shell = Build();
        await shell.NavigateAsync(shell.Computer);
        await shell.Computer.AllowCommand.ExecuteAsync();
        Assert.True(shell.Computer.Items.Single(item => item.Card.Part == ComputerPart.Programs).CanInstall);

        var updates = shell.Computer.Updates;
        await updates.OpenCommand.ExecuteAsync();
        Assert.True(updates.IsShown);
        // An open program and a big jump are left for the user to decide.
        Assert.Sequence(["7-Zip", "Liar"], updates.Lines.Where(line => line.IsSelected).Select(line => line.Title));

        // No to the question: nothing happens.
        _accept = false;
        await updates.InstallCommand.ExecuteAsync();
        Assert.Equal(0, _installer.AsUser.Count + _installer.AsAdministrator.Count);

        // Ticks survive a second look at the list.
        updates.Lines.Single(line => line.Title == "Studio").IsSelected = true;
        await updates.RefreshCommand.ExecuteAsync();
        Assert.Equal(3, updates.Lines.Count(line => line.IsSelected));

        _accept = true;
        _installer.Before = () =>
        {
            _computer.Programs.RemoveAll(program => program.Name is "7-Zip" or "Studio");
            // Lumenox must not restart itself in the middle of this.
            Assert.True(updates.IsRunning);
        };
        await updates.InstallCommand.ExecuteAsync();
        Assert.Sequence(["7zip.7zip"], _installer.AsAdministrator);
        Assert.Sequence(["Liar.Liar", "Big.Studio"], _installer.AsUser);
        Assert.Equal<bool?>(true, _installer.RestorePoint);
        Assert.Equal("Güncellendi", updates.Lines.Single(line => line.Title == "7-Zip").State);
        // It said "done" but the old version is still listed.
        Assert.Equal(UpdateOutcome.Unchanged, updates.Lines.Single(line => line.Title == "Liar").Result!.Outcome);
        Assert.Equal("2 güncelleme kuruldu, 1 tanesi kurulmadı.", updates.Summary);
        Assert.True(updates.IsIdle && !updates.CanInstall);
        // What did not work can be tried again, what is done cannot; another language keeps the results.
        shell.SetLanguage("en");
        Assert.Equal("Updated", updates.Lines.Single(line => line.Title == "7-Zip").State);
        shell.SetLanguage("tr");
        foreach (var line in updates.Lines)
        {
            line.IsSelected = true;
        }

        Assert.Sequence(["Chat", "Liar"], updates.Lines.Where(line => line.IsSelected).Select(line => line.Title).Order());
        NoErrors(shell);

        // A failed restore point leaves everything as it was, ready to try again.
        await updates.RefreshCommand.ExecuteAsync();
        updates.Show([new UpdateChoice("x.x", "X", "1", "1.1", true, UpdateCaution.None)], new HashSet<string>());
        _installer.Answer = MachineResult.RestorePointFailed;
        _installer.Before = null;
        await updates.InstallCommand.ExecuteAsync();
        Assert.True(updates.Lines.Single() is { Result: null, IsSelected: true });
        Assert.Equal(1, shell.Toasts.Items.Count(toast => toast.Kind == ToastKind.Error));
    }

    [Test]
    public async Task The_simple_view_names_what_it_leaves_out_and_loses_nothing()
    {
        var shell = Build();
        Assert.Equal("simple", shell.Settings.View!.Value);
        await shell.NavigateAsync(shell.Tweaks);
        string[] Shown() => shell.Tweaks.Sections.SelectMany(section => section.Items).Select(item => item.Definition.Id).ToArray();
        var hidden = shell.Services.Tweaks.Available.Count(tweak => tweak.IsExpert);
        Assert.True(hidden > 0 && !Shown().Contains("fast-startup-off"));
        Assert.Equal(shell.Services.Text.Format("View.Hidden.Tweaks", hidden), shell.Tweaks.HiddenText);

        // The search on the page looks through everything.
        shell.Tweaks.Search = shell.Services.Text["Tweak.fast-startup-off.Title"];
        Assert.True(Shown().Contains("fast-startup-off"));
        shell.Tweaks.Search = string.Empty;

        // Opened for this visit only.
        shell.Tweaks.ShowAllCommand.Execute(null);
        Assert.Equal(shell.Services.Tweaks.Available.Count, Shown().Length);
        Assert.Equal(string.Empty, shell.Tweaks.HiddenText);
        await shell.NavigateAsync(shell.Repair);
        Assert.False(shell.Repair.Groups.SelectMany(group => group.Tools).Any(tool => tool.Tool.IsExpert));
        Assert.Equal(shell.Services.Text.Format("View.Hidden.Repair", 2), shell.Repair.HiddenText);

        // The general search opens what it finds.
        shell.Search.OpenCommand.Execute(null);
        shell.Search.Typed = shell.Services.Text[$"Repair.Tool.{RepairTools.MemoryTest}.Title"];
        await ((AsyncCommand)shell.Search.RunCommand).ExecuteAsync(shell.Search.Results[0]);
        Assert.True(shell.Repair.Groups.SelectMany(group => group.Tools).Single(tool => tool.Tool.Id == RepairTools.MemoryTest).IsOpen);

        // What was changed stays in sight, so it can be changed back.
        await shell.Services.Tweaks.SetAsync("fast-startup-off", true);
        await shell.NavigateAsync(shell.Tweaks);
        Assert.True(Shown().Contains("fast-startup-off"));

        shell.Settings.View = shell.Settings.Views.Single(option => option.Value == ViewModes.Expert);
        Assert.Equal(shell.Services.Tweaks.Available.Count, Shown().Length);
        Assert.Equal("expert", new SettingsStore(Path.Combine(_folder.Path, "data")).Current.View);
    }

    [Test]
    public async Task Settings_say_what_they_cost_and_whether_they_suit_this_computer()
    {
        var shell = Build();
        shell.SetView(ViewModes.Expert);
        await shell.NavigateAsync(shell.Tweaks);
        TweakItem Item(string id) => shell.Tweaks.Sections.SelectMany(section => section.Items).Single(item => item.Definition.Id == id);
        Assert.Equal("Yan etkisi: Bilgisayarın açılışı biraz uzayabilir.", Item("fast-startup-off").Notes!.SideEffect);
        Assert.Equal($"Bu bilgisayar için şart değil: belleğin {Core.Formatting.Bytes(16L << 30)}, fark etmeyebilirsin.", Item("background-apps-off").Notes!.Advice);
        Assert.Equal(string.Empty, Item("dark-mode").Notes!.SideEffect + Item("dark-mode").Notes!.Advice);

        await shell.NavigateAsync(shell.Game);
        await shell.Game.SelectAsync(shell.Game.Packages);
        PackageLine Line(string id) => shell.Game.Packages.Lines.Single(line => line.Definition.Id == id);
        Assert.False(Line("background-apps-off").IsSelected);
        Assert.True(shell.Game.Packages.Basis.Contains("AMD Ryzen 5 5500"));

        // The same package on a small laptop: other ticks, until the user sets them.
        _computer.Facts = FakeComputer.Desktop with { IsLaptop = true, Memory = [new MemoryModule(8L << 30, "DDR4", null, 3200, 3200)] };
        await shell.Computer.GetFactsAsync(true);
        await shell.Game.SelectAsync(shell.Game.Packages);
        Assert.True(Line("background-apps-off").IsSelected);
        Assert.Equal(TweakFit.NotRecommended, Line("power-throttling-off").Notes.Fit);
        Line("background-apps-off").IsSelected = false;
        await shell.Game.SelectAsync(shell.Game.Packages);
        Assert.False(Line("background-apps-off").IsSelected);
        NoErrors(shell);
    }

    [Test]
    public void Advice_is_given_only_for_parts_that_were_read()
    {
        foreach (var tweak in TweakCatalog.All.Where(tweak => tweak.Id != "power-throttling-off"))
        {
            Assert.True(TweakAdvice.For(tweak.Id, new ComputerFacts()) is null, tweak.Id);
        }

        TweakFit? Scheduling(string card) => TweakAdvice.For(TweakCatalog.GpuSchedulingId,
            new ComputerFacts { Graphics = [new GraphicsCard(card, "1", null, 0)] })?.Fit;
        Assert.Equal<TweakFit?>(TweakFit.Recommended, Scheduling("NVIDIA GeForce RTX 4060 Laptop GPU"));
        Assert.Equal<TweakFit?>(TweakFit.Recommended, Scheduling("NVIDIA GeForce RTX 5090"));
        Assert.Equal<TweakFit?>(TweakFit.Optional, Scheduling("NVIDIA GeForce RTX 3050"));
        Assert.Equal<TweakFit?>(TweakFit.Optional, Scheduling("NVIDIA GeForce GTX 1060"));
        Assert.Equal<TweakFit?>(null, Scheduling("AMD Radeon RX 6600"));
        Assert.Equal<TweakFit?>(TweakFit.NotRecommended, TweakAdvice.For("fast-startup-off", new ComputerFacts
        {
            Disks = [new DiskFacts("d", DiskKind.HardDisk, DiskHealth.Healthy, 1) { HoldsWindows = true }]
        })?.Fit);
    }

    private static readonly InstalledGame Ships = new("Ships", @"C:\Steam\steamapps\common\Ships", "77");

    private static CrashRecord ShipCrash(DateTimeOffset at, string report) => new(at, "Ships-Win64-Shipping.exe", null) { Project = "Ships", Report = report };

    [Test]
    public async Task A_crash_is_fixed_only_after_a_yes_and_settings_come_back()
    {
        var old = _folder.File("l/Ships/Saved/Config/Windows/Game.ini", "mine");
        _folder.File("l/Ships/Saved/SaveGames/1.sav", "progress");
        var shader = _folder.File("l/D3DSCache/a.bin", "1234");
        _crashes.Records = new CrashRecords([ShipCrash(DateTimeOffset.Now.AddHours(-1), "Out of video memory trying to allocate a texture")], [], [Ships]);
        var shell = Build();
        shell.Services.Settings.Current.ConfirmChanges = false;
        await shell.NavigateAsync(shell.Game);
        await shell.Game.SelectAsync(shell.Game.Crashes);
        var page = shell.Game.Crashes;
        var card = page.Cards.Single();
        Assert.Equal(CrashCause.GraphicsMemory, card.Source.Cause);
        Assert.Sequence([CrashFixKind.ShaderCache], card.Fixes.Where(line => line.IsSelected).Select(line => line.Fix.Kind));

        // Asked even though questions are switched off; no means nothing happens.
        foreach (var line in card.Fixes)
        {
            line.IsSelected = true;
        }

        _accept = false;
        await card.FixCommand.ExecuteAsync();
        Assert.True(File.Exists(shader) && File.Exists(old) && _windows.Opened.Count == 0, "changed without permission");

        _accept = true;
        await card.FixCommand.ExecuteAsync();
        Assert.False(File.Exists(shader) || File.Exists(old), "not fixed");
        Assert.Sequence(["steam://validate/77"], _windows.Opened);
        Assert.True(File.Exists(Path.Combine(_folder.Path, "l/Ships/Saved/SaveGames/1.sav")), "a saved game was touched");
        Assert.True(page.Cards.Single().AfterFix.Contains("kayıtlı çökme yok"), page.Cards.Single().AfterFix);
        // Put aside once, so it is not offered again.
        Assert.False(page.Cards.Single().Fixes.Any(line => line.Fix.Kind == CrashFixKind.GameSettings));

        _folder.File("l/Ships/Saved/Config/Windows/Game.ini", "new");
        await page.Aside.Single().RestoreCommand.ExecuteAsync();
        Assert.Equal("mine", File.ReadAllText(old));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_folder.Path, "l/Ships/Saved/Config.lumenox-new/Windows/Game.ini")));
        Assert.False(page.HasAside);

        _crashes.Records = _crashes.Records with { Crashes = [ShipCrash(DateTimeOffset.Now.AddMinutes(5), "Out of video memory")] };
        await page.ScanCommand.ExecuteAsync();
        Assert.True(page.Cards.Single().AfterFix.Contains("yine çöktü"), page.Cards.Single().AfterFix);
        NoErrors(shell);
    }

    [Test]
    public async Task A_crashing_graphics_card_is_taken_through_one_step_at_a_time()
    {
        SystemEvent Error(double daysAgo) => new(DateTimeOffset.Now.AddDays(-daysAgo), SystemEventKind.GraphicsReset);
        _crashes.Records = new CrashRecords([], [Error(1), Error(4)], [Ships]) { EventsFrom = DateTimeOffset.Now.AddDays(-90) };
        _programs.Programs.Add(new OpenProgram("MSIAfterburner", "MSI Afterburner", @"C:\Apps\MSIAfterburner.exe", [30], 1, true));
        var shell = Build();
        await shell.NavigateAsync(shell.Game);
        await shell.Game.SelectAsync(shell.Game.Crashes);
        var page = shell.Game.Crashes;
        Assert.False(page.HasGraphics);
        await page.GraphicsCommand.ExecuteAsync();
        Assert.True(page.HasGraphics && page.GraphicsEvidence.Contains("MSI Afterburner") && page.GraphicsEvidence.Contains("bilinmiyor"), page.GraphicsEvidence);
        GraphicsStepCard Current() => page.GraphicsSteps.Single(step => step.IsCurrent);

        // The driver is old, so it comes first. Opening the page that helps does not count as having done it.
        Assert.Equal(GraphicsStep.Driver, Current().Step);
        await Current().ActionCommand.ExecuteAsync();
        Assert.Equal(shell.Computer, shell.Current);
        Assert.Equal(GraphicsStep.Driver, Current().Step);
        await Current().DoneCommand.ExecuteAsync();
        Assert.Equal(GraphicsStep.Tuning, Current().Step);
        Assert.True(page.GraphicsSteps[0].Result.Contains("yok") && page.GraphicsNext.Contains("birkaç gün"), page.GraphicsSteps[0].Result);

        _crashes.Records = _crashes.Records with { Events = [new SystemEvent(DateTimeOffset.Now.AddMinutes(1), SystemEventKind.GraphicsReset)] };
        await page.GraphicsCommand.ExecuteAsync();
        Assert.True(page.GraphicsSteps.Single(step => step.Step == GraphicsStep.Driver).Result.Contains("yine oldu: 1"), page.GraphicsSteps[0].Result);

        await Current().SkipCommand.ExecuteAsync();
        Assert.Equal(GraphicsStep.ShaderCache, Current().Step);
        _accept = false;
        await Current().ActionCommand.ExecuteAsync();
        Assert.Equal(GraphicsStep.ShaderCache, Current().Step);
        _accept = true;
        await Current().ActionCommand.ExecuteAsync();
        Assert.Equal(GraphicsStep.Heat, Current().Step);

        // It is remembered, in both languages every text is there, and it can be started again.
        var again = Build();
        await again.Game.Crashes.GraphicsCommand.ExecuteAsync();
        Assert.Equal(GraphicsStep.Heat, again.Game.Crashes.GraphicsSteps.Single(step => step.IsCurrent).Step);
        await again.Game.Crashes.GraphicsAgainCommand.ExecuteAsync();
        Assert.False(again.Game.Crashes.HasTried);
        NoErrors(shell);
    }

    [Test]
    public async Task The_crash_report_says_what_the_page_says_without_the_user_name()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _crashes.Records = new CrashRecords([ShipCrash(DateTimeOffset.Now.AddDays(-1), $@"Assertion failed in {profile}\Saved\x.cpp")],
            [new SystemEvent(DateTimeOffset.Now.AddDays(-2), SystemEventKind.GraphicsReset)], [Ships]) { EventsFrom = DateTimeOffset.Now.AddDays(-90) };
        var shell = Build();
        await shell.NavigateAsync(shell.Game);
        await shell.Game.SelectAsync(shell.Game.Crashes);
        await shell.Game.Crashes.ReportCommand.ExecuteAsync();
        var text = _windows.SavedText!;
        Assert.True(text.Contains("Ships") && text.Contains("RTX 3050") && text.Contains(shell.Game.Crashes.GraphicsCause) && text.Contains("Assertion failed"), text);
        Assert.False(text.Contains(profile, StringComparison.OrdinalIgnoreCase), text);
        Assert.Equal(@"D:\Users\…\a.log and %USERPROFILE%\b", PrivateText.WithoutNames(@"D:\Users\Ada Lovelace\a.log and c:\users\me too\b", @"C:\Users\Me Too\"));
        NoErrors(shell);
    }

    [Test]
    public async Task Feedback_on_GitHub_hands_over_what_it_shows_and_sends_nothing_itself()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var shell = Build();
        var feedback = shell.Feedback;
        await feedback.OpenCommand.ExecuteAsync();
        Assert.True(feedback.IsOpen && !shell.IsContentEnabled && !feedback.CanSend && feedback.IsBug);
        feedback.Message = $@"Oyun & ses gitti: {profile}\x" + "\nİkinci satır";
        Assert.True(feedback.CanSend && feedback.Preview.Contains("RTX 3050"), feedback.Preview);
        Assert.False(feedback.Preview.Contains(profile, StringComparison.OrdinalIgnoreCase), feedback.Preview);
        var question = feedback.Question;
        feedback.IsIdea = true;
        Assert.True(feedback.Question != question);
        feedback.AddComputer = false;
        Assert.False(feedback.IsBug);
        Assert.Equal(0, _windows.Opened.Count);
        var shown = feedback.Preview;
        feedback.GitHubCommand.Execute(null);
        Assert.Equal(0, _feedback.Sent.Count);
        var query = new Uri(_windows.Opened.Single()).Query.TrimStart('?').Split('&').Select(part => part.Split('='))
            .ToDictionary(part => part[0], part => Uri.UnescapeDataString(part[1]));
        Assert.Equal("idea.yml", query["template"]);
        Assert.Equal(shown, query["text"]);
        Assert.Equal(@"Oyun & ses gitti: %USERPROFILE%\x", query["title"]);
        Assert.True(!feedback.IsOpen && feedback.Message.Length == 0 && shell.IsContentEnabled && _windows.Copied is null);
        NoErrors(shell);
    }

    [Test]
    public async Task Feedback_arrives_without_an_account_and_stays_here_when_it_does_not()
    {
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var shell = Build();
        var feedback = shell.Feedback;
        await feedback.OpenCommand.ExecuteAsync();
        await feedback.SendCommand.ExecuteAsync();
        Assert.True(feedback.IsOpen && _feedback.Sent.Count == 0);
        (feedback.Message, feedback.Contact) = ($@" Ses gitti: {profile}\x ", " ada_1 ");
        foreach (var (fails, answer) in new[] { (true, ControlCenter.Core.Feedback.FeedbackAnswer.Arrived), (false, ControlCenter.Core.Feedback.FeedbackAnswer.TooMany) })
        {
            (_feedback.Fails, _feedback.Answer) = (fails, answer);
            shell.Toasts.Items.Clear();
            await feedback.SendCommand.ExecuteAsync();
            Assert.True(feedback.IsOpen && feedback.CanSend && feedback.Contact == " ada_1 " && shell.Toasts.Items.Single().Kind == ToastKind.Error);
        }

        shell.Toasts.Items.Clear();
        _feedback.Sent.Clear();
        (_feedback.Fails, _feedback.Answer) = (false, ControlCenter.Core.Feedback.FeedbackAnswer.Arrived);
        var shown = feedback.Preview;
        await feedback.SendCommand.ExecuteAsync();
        var sent = _feedback.Sent.Single();
        Assert.True(!feedback.IsOpen && feedback.Message.Length == 0 && feedback.Contact.Length == 0 && _windows.Opened.Count == 0);
        Assert.Equal(@"Ses gitti: %USERPROFILE%\x", sent.Text);
        Assert.True(sent.Contact == "ada_1" && sent.Computer.Contains("RTX 3050") && sent.Crashes.Length == 0);
        // Every part was shown before.
        Assert.True(new[] { sent.Text, sent.Contact, sent.Computer }.All(part => shown.Contains(part, StringComparison.Ordinal)), shown);
        using var written = System.Text.Json.JsonDocument.Parse(ControlCenter.Core.Feedback.FeedbackServer.Write(sent));
        Assert.Equal("kind,text,contact,computer", string.Join(',', written.RootElement.EnumerateObject().Select(field => field.Name)));
        Assert.Equal("bug", written.RootElement.GetProperty("kind").GetString());
        NoErrors(shell);
    }

    [Test]
    public async Task Statistics_leave_only_after_a_yes_and_once_a_week()
    {
        var shell = Build();
        var now = DateTimeOffset.Now;
        await shell.NavigateAsync(shell.Game);
        await shell.Statistics.SendWhenDueAsync(now.AddDays(30));
        Assert.True(_usage.Sent.Count == 0 && shell.Services.Settings.Current.StatisticsPages.Count == 0);
        _usage.Exists = false;
        shell.Settings.ShareStatistics = true;
        Assert.False(shell.Settings.ShareStatistics || shell.Settings.IsStatisticsOffered);
        _usage.Exists = true;
        shell.Settings.ShareStatistics = true;
        await shell.NavigateAsync(shell.Cleaner);
        await shell.NavigateAsync(shell.Game);
        await shell.Settings.ShowStatisticsCommand.ExecuteAsync();
        await shell.Statistics.SendWhenDueAsync(now.AddDays(6));
        Assert.Equal(0, _usage.Sent.Count);
        _usage.Fails = true;
        await shell.Statistics.SendWhenDueAsync(now.AddDays(8));
        _usage.Fails = false;
        await shell.Statistics.SendWhenDueAsync(now.AddDays(8));
        await shell.Statistics.SendWhenDueAsync(now.AddDays(9));
        // What was shown is what was sent.
        Assert.Equal(shell.Settings.StatisticsText, _usage.Sent.Single());
        using var report = System.Text.Json.JsonDocument.Parse(_usage.Sent[0]);
        Assert.Equal("device,graphics,language,memory,pages,version,windows", string.Join(',', report.RootElement.EnumerateObject().Select(field => field.Name).Order()));
        Assert.Equal("Cleaner,Game", string.Join(',', report.RootElement.GetProperty("pages").EnumerateArray()));
        await shell.NavigateAsync(shell.Repair);
        shell.Settings.ShareStatistics = false;
        Assert.Equal(0, shell.Services.Settings.Current.StatisticsPages.Count);
        NoErrors(shell);
    }

    [Test]
    public async Task The_start_page_asks_once_for_statistics()
    {
        _usage.Exists = false;
        Assert.False(Build().Dashboard.AsksForStatistics);
        _usage.Exists = true;
        var shell = Build();
        await shell.NavigateAsync(shell.Dashboard);
        // Asking is not a yes.
        Assert.True(shell.Dashboard.AsksForStatistics && !shell.Statistics.IsOn);
        await shell.Dashboard.ShowStatisticsCommand.ExecuteAsync();
        Assert.True(shell.Dashboard.StatisticsText.Contains("version", StringComparison.Ordinal));
        Assert.True(shell.Dashboard.AsksForStatistics && !shell.Statistics.IsOn);
        shell.Dashboard.RefuseStatisticsCommand.Execute(null);
        Assert.False(shell.Dashboard.AsksForStatistics || shell.Settings.ShareStatistics);
        // Neither the next start nor an update asks again.
        shell = Build();
        Assert.False(shell.Dashboard.AsksForStatistics || shell.Settings.ShareStatistics);

        shell.Services.Settings.Current.StatisticsAsked = false;
        shell.Dashboard.AllowStatisticsCommand.Execute(null);
        Assert.True(!shell.Dashboard.AsksForStatistics && shell.Settings.ShareStatistics);
        // Who chose in the settings has answered as well, and one question comes at a time.
        shell.Services.Settings.Current.StatisticsAsked = false;
        shell.Settings.ShareStatistics = false;
        Assert.False(shell.Dashboard.AsksForStatistics);
        NoErrors(shell);
    }

    /// <summary>The server refuses what it does not know, so both have to agree.</summary>
    [Test]
    public void The_server_knows_every_page()
    {
        var shell = Build();
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "server")))
        {
            folder = folder.Parent;
        }

        var line = File.ReadLines(Path.Combine(folder!.FullName, "server", "statistics", "worker.js")).Single(text => text.StartsWith("const PAGES", StringComparison.Ordinal));
        foreach (var page in shell.Pages.Append(shell.Settings))
        {
            Assert.True(line.Contains($"\"{page.Key}\"", StringComparison.Ordinal), page.Key);
        }

        var code = File.ReadAllText(Path.Combine(folder.FullName, "server", "statistics", "worker.js")).Replace("_", string.Empty, StringComparison.Ordinal);
        var limits = $"text: {ControlCenter.Core.Feedback.FeedbackMessage.LongestText}, contact: {ControlCenter.Core.Feedback.FeedbackMessage.LongestContact}, "
            + $"computer: {ControlCenter.Core.Feedback.FeedbackMessage.LongestComputer}, crashes: {ControlCenter.Core.Feedback.FeedbackMessage.LongestCrashes} ";
        Assert.True(code.Contains(limits, StringComparison.Ordinal), limits);
    }

    [Test]
    public async Task A_long_report_is_copied_instead()
    {
        var shell = Build();
        var feedback = shell.Feedback;
        await feedback.OpenCommand.ExecuteAsync();
        feedback.Message = new string('ş', 900);
        _windows.ClipboardBusy = true;
        feedback.GitHubCommand.Execute(null);
        // Nothing was copied, so the page stays closed and the text stays here.
        Assert.True(feedback.IsOpen && _windows.Opened.Count == 0 && feedback.Message.Length == 900);
        _windows.ClipboardBusy = false;
        var shown = feedback.Preview;
        feedback.GitHubCommand.Execute(null);
        Assert.Equal(shown, _windows.Copied);
        Assert.True(_windows.Opened.Single().Length <= ControlCenter.Core.Feedback.FeedbackText.LongestAddress, _windows.Opened.Single());
        await feedback.OpenCommand.ExecuteAsync();
        feedback.AddCrashes = true;
        await Until(() => !feedback.IsReading);
        Assert.True(feedback.Preview.Contains(shell.Services.Text["Crash.Report.Title"]), feedback.Preview);
    }

    [Test]
    public void Every_reason_and_step_of_the_graphics_check_has_its_text()
    {
        var keys = Enum.GetNames<GraphicsSuspect>().SelectMany(name => new[] { $"Graphics.Suspect.{name}.Title", $"Graphics.Suspect.{name}.Body" })
            .Concat(Enum.GetNames<GraphicsStep>().Append("PowerLaptop").SelectMany(name => new[] { $"Graphics.Step.{name}.Title", $"Graphics.Step.{name}.Body" }));
        foreach (var language in new[] { "tr", "en" })
        {
            var text = new Localizer(language);
            var missing = keys.Where(key => text[key] == key || text[key].Contains(key)).ToArray();
            Assert.True(missing.Length == 0, string.Join(", ", missing));
        }
    }

    private const string ShipsIni = "l/Ships/Saved/Config/WindowsNoEditor/GameUserSettings.ini";
    private const string FullScreen = "[ScalabilityGroups]\r\nsg.TextureQuality=3\r\n\r\n[/Script/Engine.GameUserSettings]\r\nResolutionSizeX=1920\r\nFullscreenMode=0\r\nLastConfirmedFullscreenMode=1\r\nPreferredFullscreenMode=0\r\n";

    [Test]
    public async Task A_game_that_closes_with_alt_tab_gets_a_borderless_window_and_goes_back()
    {
        const string program = @"C:\Steam\steamapps\common\Ships\Ships\Binaries\Win64\Ships-Win64-Shipping.exe";
        const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        var ini = _folder.File(ShipsIni, FullScreen);
        _registry.Write(Core.Abstractions.RegistryRoot.CurrentUser, layers, program, Core.Abstractions.RegistryData.Text("~ DISABLEDXMAXIMIZEDWINDOWEDMODE RUNASADMIN"));
        _crashes.Records = new CrashRecords([], [], [Ships with { Programs = [program] }]);
        _programs.Programs.Add(new OpenProgram("Discord", "Discord", @"C:\Apps\Discord.exe", [30], 1, true));
        var shell = Build();
        await shell.NavigateAsync(shell.Game);
        await shell.Game.SelectAsync(shell.Game.Crashes);
        var page = shell.Game.Crashes;
        Assert.Equal("Ships", page.SwitchGame!.Name);
        Assert.Equal(0, page.SwitchCards.Count);

        await page.SwitchCommand.ExecuteAsync();
        var card = page.SwitchCards.Single();
        Assert.True(card.Evidence.Contains("tam ekran") && card.Evidence.Contains("Discord") && card.Evidence.Contains("iz bırakmadan"), card.Evidence);
        Assert.Sequence([CrashFixKind.Borderless, CrashFixKind.FullscreenLayer], card.Fixes.Where(line => line.IsSelected).Select(line => line.Fix.Kind));

        _accept = false;
        await card.FixCommand.ExecuteAsync();
        Assert.Equal(FullScreen, File.ReadAllText(ini));

        // While the game is open its file stays as it is; the game would write over it.
        _accept = true;
        var open = new OpenProgram("Ships-Win64-Shipping", "Ships", program, [31], 1, true);
        _programs.Programs.Add(open);
        await card.FixCommand.ExecuteAsync();
        Assert.Equal(FullScreen, File.ReadAllText(ini));
        _programs.Programs.Remove(open);

        await page.SwitchCards.Single().FixCommand.ExecuteAsync();
        Assert.Equal(FullScreen.Replace("FullscreenMode=0", "FullscreenMode=1"), File.ReadAllText(ini));
        Assert.Equal("~ RUNASADMIN", (string)_registry.Read(Core.Abstractions.RegistryRoot.CurrentUser, layers, program)!.Data);
        Assert.True(page.SwitchCards.Single().AfterFix.Length > 0 && page.SwitchCards.Single().Evidence.Contains("kenarlıksız"), page.SwitchCards.Single().Evidence);

        // The player has changed something else since; only the screen goes back.
        File.WriteAllText(ini, File.ReadAllText(ini).Replace("TextureQuality=3", "TextureQuality=1"));
        Assert.Equal(2, page.Aside.Count);
        foreach (var undo in page.Aside.ToArray())
        {
            await undo.RestoreCommand.ExecuteAsync();
        }

        Assert.Equal(FullScreen.Replace("TextureQuality=3", "TextureQuality=1"), File.ReadAllText(ini));
        Assert.Equal("~ DISABLEDXMAXIMIZEDWINDOWEDMODE RUNASADMIN", (string)_registry.Read(Core.Abstractions.RegistryRoot.CurrentUser, layers, program)!.Data);
        Assert.False(page.HasAside);
    }

    [Test]
    public async Task A_crash_right_after_leaving_the_game_is_told_as_such()
    {
        var now = DateTimeOffset.Now;
        _folder.File(ShipsIni, FullScreen);
        var shell = Build();
        var told = new List<string>();
        shell.Game.Crashes.Found += told.Add;
        shell.Services.Switches.Left("ships-win64-shipping.exe", now.AddSeconds(1));
        _crashes.Records = new CrashRecords([ShipCrash(now.AddSeconds(4), "Fatal error!")], [], [Ships]);
        await shell.Game.Crashes.CheckAsync();
        Assert.True(told.Single().Contains("Alt+Tab"), told.Single());
        var card = shell.Game.Crashes.Cards.Single();
        Assert.Equal(CrashCause.AltTab, card.Source.Cause);
        Assert.True(card.Evidence.Contains("3 saniye sonra"), card.Evidence);
        Assert.True(card.Fixes.Single(line => line.Fix.Kind == CrashFixKind.Borderless).IsSelected);

        // Still known after a restart of Lumenox.
        var later = Build();
        await later.Game.SelectAsync(later.Game.Crashes);
        Assert.Equal(CrashCause.AltTab, later.Game.Crashes.Cards.Single().Source.Cause);
    }

    [Test]
    public async Task Only_a_new_crash_of_a_game_is_announced()
    {
        _crashes.Records = new CrashRecords([ShipCrash(DateTimeOffset.Now.AddDays(-1), "Fatal error!")], [], [Ships]);
        var shell = Build();
        var told = new List<string>();
        shell.Game.Crashes.Found += told.Add;
        await shell.Game.Crashes.CheckAsync();
        Assert.Equal(0, told.Count);

        var now = DateTimeOffset.Now.AddSeconds(1);
        _crashes.Records = _crashes.Records with { Crashes = [new CrashRecord(now, "service.exe", @"C:\Windows\service.exe", "service.exe", null, 0xC0000005)] };
        await shell.Game.Crashes.CheckAsync();
        Assert.Equal(0, told.Count);

        _crashes.Records = _crashes.Records with { Crashes = [ShipCrash(now, "Fatal error!")] };
        await shell.Game.Crashes.CheckAsync();
        await shell.Game.Crashes.CheckAsync();
        Assert.Sequence(["Ships kapandı. Olası neden: oyunun kendisi. Ayrıntı ve çözüm için tıkla."], told);
    }

    [Test]
    public async Task Unreadable_records_are_not_called_no_crashes()
    {
        _crashes.Records = new CrashRecords(null, [], []);
        var shell = Build();
        await shell.Game.SelectAsync(shell.Game.Crashes);
        Assert.Equal(shell.Services.Text["Crash.Unknown"], shell.Game.Crashes.Summary);
    }

    [Test]
    public async Task Switched_off_crash_records_are_pointed_out_and_can_come_back()
    {
        const string service = @"SYSTEM\CurrentControlSet\Services\WerSvc";
        var root = Core.Abstractions.RegistryRoot.LocalMachine;
        _registry.Write(root, service, "Start", Core.Abstractions.RegistryData.DWord(3));
        var shell = Build();
        Assert.False(shell.Services.Tweaks.Available.Any(tweak => tweak.Id == TweakCatalog.CrashRecordsId), "offered without need");

        _registry.Write(root, service, "Start", Core.Abstractions.RegistryData.DWord(4));
        _crashes.Records = new CrashRecords([], [], []) { IsRecording = false };
        await shell.Game.SelectAsync(shell.Game.Crashes);
        Assert.Equal(shell.Services.Text["Crash.NotRecorded"], shell.Game.Crashes.Summary);
        Assert.True(shell.Game.Crashes.IsRecordingOff);

        _accept = false;
        await shell.Game.Crashes.RecordCommand.ExecuteAsync();
        Assert.Equal<object?>(4, _registry.Read(root, service, "Start")?.Data);
        _accept = true;
        await shell.Game.Crashes.RecordCommand.ExecuteAsync();
        Assert.Equal<object?>(3, _registry.Read(root, service, "Start")?.Data);
        await shell.Services.Tweaks.SetAsync(TweakCatalog.CrashRecordsId, false);
        Assert.Equal<object?>(4, _registry.Read(root, service, "Start")?.Data);
        NoErrors(shell);
    }

    [Test]
    public async Task The_runtime_is_updated_with_one_prompt()
    {
        _crashes.Records = new CrashRecords([new CrashRecord(DateTimeOffset.Now, "Ships.exe", @"C:\Steam\steamapps\common\Ships\Ships.exe", "VCRUNTIME140.dll", null, 0xC0000005)], [], [Ships]);
        var shell = Build();
        await shell.Game.SelectAsync(shell.Game.Crashes);
        var card = shell.Game.Crashes.Cards.Single();
        Assert.Equal(CrashCause.Runtime, card.Source.Cause);
        await card.FixCommand.ExecuteAsync();
        Assert.Sequence(["Microsoft.VCRedist.2015+.x64", "Microsoft.VCRedist.2015+.x86"], _installer.AsAdministrator);
        NoErrors(shell);
    }

    public void Dispose() => _folder.Dispose();
}

using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Tests;

internal sealed class HistoryTests : IDisposable
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string MachinePower = @"SYSTEM\CurrentControlSet\Control\Session Manager\Power";
    private const string FastStartup = "fast-startup-off";

    private readonly TempFolder _folder = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeTaskbar _taskbar = new();
    private readonly FakePower _power = new();
    private readonly FakeMachine _machine;

    public HistoryTests() => _machine = new FakeMachine(_registry);

    private TweakEngine Engine() => new(_registry, _taskbar, _power, new FakeNotifier(), _machine, _folder.Path, 22631);

    private int? Transparency => _registry.Number(Personalize, "EnableTransparency");

    private void Write(string key, string name, int value) =>
        _registry.Write(RegistryRoot.CurrentUser, key, name, RegistryData.DWord(value));

    private async Task UndoNewestAsync(TweakEngine engine, string id) =>
        await engine.UndoAsync(engine.History.First(record => record.Entry.TweakId == id && record.CanUndo).Entry.Id);

    [Test]
    public async Task Every_tweak_returns_to_exactly_what_was_there()
    {
        foreach (var start in new[] { "missing", "windows default", "already on" })
        {
            foreach (var tweak in TweakCatalog.All)
            {
                if (start != "missing" && tweak.Id == TweakCatalog.CrashRecordsId)
                {
                    // Already on, and Lumenox only ever switches this one on.
                    continue;
                }

                foreach (var change in tweak.Changes)
                {
                    if (start != "missing" && (start == "already on" ? change.Value : change.WindowsDefault) is { } data)
                    {
                        _registry.Write(tweak.Root, change.KeyPath, change.ValueName, data);
                    }
                }

                foreach (var way in new[] { "history", "switch", "everything" })
                {
                    var before = _registry.Dump();
                    var engine = Engine();
                    var target = !engine.IsActive(tweak);
                    var entry = await engine.SetAsync(tweak.Id, target);
                    Assert.True(entry is not null && engine.IsActive(tweak) == target, $"{tweak.Id} did not switch ({start})");

                    // A restart in between must not matter.
                    engine = Engine();
                    await (way switch
                    {
                        "history" => engine.UndoAsync(entry!.Id),
                        "switch" => engine.SetAsync(tweak.Id, !target),
                        _ => (Task)engine.RestoreAllAsync()
                    });
                    Assert.True(before == _registry.Dump(), $"{tweak.Id}, {start}, {way}:\n{before}\n--- became ---\n{_registry.Dump()}");
                    Assert.False(engine.HasAnyBackup, $"{tweak.Id} still has a backup ({start}, {way})");
                }
            }
        }
    }

    [Test]
    public async Task Steps_of_one_setting_are_undone_newest_first()
    {
        Write(Personalize, "EnableTransparency", 0);
        var engine = Engine();
        await engine.SetAsync("transparency-off", false);
        Write(Personalize, "EnableTransparency", 0);
        await engine.SetAsync("dark-mode", true);
        Write(Personalize, "AppsUseLightTheme", 1);
        await engine.SetAsync("dark-mode", true);

        var steps = engine.History.Where(record => record.Entry.TweakId == "dark-mode").ToArray();
        Assert.Sequence([true, false], steps.Select(record => record.CanUndo));
        await UndoNewestAsync(engine, "dark-mode");
        Assert.Equal<int?>(1, _registry.Number(Personalize, "AppsUseLightTheme"));
        await UndoNewestAsync(engine, "dark-mode");
        Assert.Equal<int?>(null, _registry.Number(Personalize, "AppsUseLightTheme"));
        Assert.Equal(3, engine.History.Count);
    }

    [Test]
    public async Task Two_settings_sharing_a_value_can_be_undone_in_any_order()
    {
        foreach (var order in new[] { new[] { "transparency-off", TweakCatalog.AcrylicId }, [TweakCatalog.AcrylicId, "transparency-off"] })
        {
            Write(Personalize, "EnableTransparency", 1);
            var engine = Engine();
            await engine.SetAsync("transparency-off", true);
            await engine.SetAsync(TweakCatalog.AcrylicId, true);
            await UndoNewestAsync(engine, order[0]);
            // The taskbar effect needs transparency for as long as it is on.
            Assert.Equal<int?>(order[0] == TweakCatalog.AcrylicId ? 0 : 1, Transparency);
            await UndoNewestAsync(engine, order[1]);
            Assert.Equal<int?>(1, Transparency);
            Assert.False(engine.HasAnyBackup);
        }
    }

    [Test]
    public async Task A_setting_Windows_protects_says_so_and_leaves_nothing_behind()
    {
        const string key = @"SOFTWARE\Policies\Microsoft\Dsh";
        _registry.ProtectedKey = key;
        var engine = Engine();
        var message = string.Empty;
        try
        {
            await engine.SetAsync("widgets-off", true);
        }
        catch (InvalidOperationException exception)
        {
            message = exception.Message;
        }

        Assert.Equal(Core.Localization.Localizer.Instance["Error.MachineBlocked"], message);
        Assert.Equal(0, engine.History.Count);

        // 2.8.0 left such a line behind. It goes by itself, because nothing was changed.
        var stuck = new BackupDocument();
        stuck.History.Add(new ChangeEntry
        {
            TweakId = "widgets-off", Enabled = true, Time = DateTimeOffset.Now,
            Before = [RegistryValueBackup.From(key, "AllowNewsAndInterests", null, false)],
            After = [RegistryValueBackup.From(key, "AllowNewsAndInterests", Core.Abstractions.RegistryData.DWord(0))]
        });
        Assert.Equal(0, new ChangeJournal(_registry, Core.Abstractions.RegistryRoot.LocalMachine, stuck, _ => { }).Entries.Count);
    }

    [Test]
    public async Task A_change_cut_off_halfway_can_still_be_undone()
    {
        Write(Advanced, "HideFileExt", 1);
        var path = Path.Combine(_folder.Path, "windows-tweak-backup.json");
        // The power goes out after the first of two values.
        ChangeJournal.Open(_registry, RegistryRoot.CurrentUser, path).Begin(TweakCatalog.Find("explorer-visibility")!, true);
        Write(Advanced, "HideFileExt", 0);

        var engine = Engine();
        Assert.False(engine.History.Single().Entry.IsComplete);
        Assert.Equal(0, (await engine.FindForeignChangesAsync()).Count);
        await UndoNewestAsync(engine, "explorer-visibility");
        Assert.Equal<int?>(1, _registry.Number(Advanced, "HideFileExt"));
        Assert.Equal<int?>(null, _registry.Number(Advanced, "Hidden"));
    }

    [Test]
    public async Task A_refused_write_leaves_nothing_behind()
    {
        Write(Advanced, "HideFileExt", 1);
        var before = _registry.Dump();
        var engine = Engine();
        _registry.WritesBeforeFailure = 1;
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => engine.SetAsync("explorer-visibility", true));
        Assert.Equal(before, _registry.Dump());
        Assert.Equal(0, engine.History.Count);
        Assert.Equal(0, Engine().History.Count);
    }

    [Test]
    public async Task Values_changed_by_something_else_are_noticed()
    {
        Write(Personalize, "EnableTransparency", 1);
        var engine = Engine();
        await engine.SetAsync("transparency-off", true);
        await engine.SetAsync("fast-menus", true);
        Assert.Equal(0, (await engine.FindForeignChangesAsync()).Count);

        _registry.Write(RegistryRoot.CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", RegistryData.Text("200"));
        Assert.Sequence(["fast-menus"], await engine.FindForeignChangesAsync());

        // Put back by hand: undoing would change nothing, so there is nothing to ask.
        Write(Personalize, "EnableTransparency", 1);
        Assert.Sequence(["fast-menus"], await engine.FindForeignChangesAsync());

        await engine.ActivatePowerPlanAsync("fast");
        await _power.ActivateAsync("third");
        Assert.True((await engine.FindForeignChangesAsync()).Contains(TweakCatalog.PowerPlanId));
    }

    [Test]
    public async Task Power_plans_are_undone_step_by_step()
    {
        var engine = Engine();
        await engine.ActivatePowerPlanAsync("fast");
        Assert.Equal(null, await engine.ActivatePowerPlanAsync("fast"));
        await engine.ActivatePowerPlanAsync(WellKnownPowerPlan.UltimatePerformance);
        await UndoNewestAsync(engine, TweakCatalog.PowerPlanId);
        Assert.Equal("fast", _power.Active);
        Assert.Sequence(["created"], _power.Deleted);
        await UndoNewestAsync(engine, TweakCatalog.PowerPlanId);
        Assert.Equal("balanced", _power.Active);
        Assert.False(engine.HasAnyBackup);
    }

    [Test]
    public async Task Backups_of_version_2_still_restore()
    {
        var path = _folder.File("windows-tweak-backup.json", """
            {
              "Tweaks": {
                "taskbar-acrylic": {
                  "RegistryValues": [
                    { "KeyPath": "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "ValueName": "EnableTransparency", "KeyExisted": true, "ValueExisted": true, "Kind": "DWord", "NumberValue": 0 }
                  ],
                  "Order": 2,
                  "AccentPolicies": { "Shell_TrayWnd": { "AccentState": 0, "AccentFlags": 0, "GradientColor": 0, "AnimationId": 0 } }
                },
                "transparency-off": {
                  "RegistryValues": [
                    { "KeyPath": "Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize", "ValueName": "EnableTransparency", "KeyExisted": true, "ValueExisted": true, "Kind": "DWord", "NumberValue": 1 }
                  ],
                  "Order": 1
                },
                "power-plan": { "RegistryValues": [], "Order": 3, "PowerPlanId": "balanced", "SelectedPowerPlanId": "fast", "CreatedPowerPlanIds": ["mine"] }
              }
            }
            """);
        Write(Personalize, "EnableTransparency", 1);
        await _power.ActivateAsync("fast");

        var engine = Engine();
        Assert.Equal(3, engine.History.Count);
        Assert.Equal(0, (await engine.FindForeignChangesAsync()).Count);
        Assert.Equal(0, (await engine.RestoreAllAsync()).Count);
        Assert.Equal<int?>(1, Transparency);
        Assert.Equal(1, _taskbar.Restores);
        Assert.Equal("balanced", _power.Active);
        Assert.Sequence(["mine"], _power.Deleted);
        Assert.True(File.ReadAllText(path + ".v2").Contains("SelectedPowerPlanId", StringComparison.Ordinal), "the old file was not kept");
        Assert.False(Engine().HasAnyBackup);
    }

    [Test]
    public async Task Whole_computer_settings_go_through_the_helper()
    {
        _registry.Write(RegistryRoot.LocalMachine, MachinePower, "HiberbootEnabled", RegistryData.DWord(1));
        int? Value() => _registry.Read(RegistryRoot.LocalMachine, MachinePower, "HiberbootEnabled")?.Data as int?;
        var engine = Engine();

        _machine.Answer = MachineResult.Declined;
        await Assert.ThrowsAsync<ElevationDeclinedException>(() => engine.SetAsync(FastStartup, true));
        Assert.Equal<int?>(1, Value());
        _machine.Answer = null;

        var entry = await engine.SetAsync(FastStartup, true, createRestorePoint: true);
        Assert.Equal(1, _machine.RestorePoints);
        Assert.Equal<int?>(0, Value());
        Assert.True(engine.History.Single().IsMachineWide);
        // The user's own file says nothing about it.
        Assert.False(File.Exists(Path.Combine(_folder.Path, "windows-tweak-backup.json")));

        _machine.Answer = MachineResult.Declined;
        Assert.Equal(1, (await engine.RestoreAllAsync()).Count);
        _machine.Answer = null;
        await engine.UndoAsync(entry!.Id);
        Assert.Equal<int?>(1, Value());
        Assert.False(engine.HasAnyBackup);
    }

    [Test]
    public void The_helper_accepts_only_known_requests()
    {
        foreach (var bad in new[]
        {
            "", "set", "set fast-startup-off", "set fast-startup-off maybe", "set dark-mode on", "set unknown on",
            "set fast-startup-off on extra", "undo", "undo not-an-id", "restore dark-mode", "restore fast-startup-off,dark-mode",
            @"set HKLM\SOFTWARE on", "undo 0123456789abcdef0123456789abcdef --restore-point",
            "set fast-startup-off,dark-mode on", "set fast-startup-off, on", "undo 0123456789abcdef0123456789abcdef,x",
            "repair now", "repair --restore-point", "repair /offwindir=D:", "reset-network all", "reset-network --restore-point",
            "update", "update 7zip", "update --force", "update 7zip.7zip --force", "update 7zip.7zip,--override", "update -e.x", "update 7zip.7zip,",
            "update a.b&calc", "update 0123456789abcdef0123456789abcdef", "update ..\\evil.exe", "update Git.Git\n", "update " + string.Join(',', Enumerable.Repeat("Git.Git", 201))
        })
        {
            var arguments = new[] { MachineRequest.Switch }.Concat(bad.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToArray();
            Assert.True(MachineRequest.Parse(arguments) is null, "accepted: " + bad);
        }

        Assert.True(MachineRequest.Parse(["set", FastStartup, "on"]) is null, "accepted without the switch");
        Assert.True(MachineRequest.Parse(MachineRequest.Restore([FastStartup]).ToArguments()) is { Action: MachineAction.Restore });
        var update = MachineRequest.Parse(MachineRequest.Update(["Notepad++.Notepad++", "yt-dlp.yt-dlp", "12345678-1234-1234-1234-123456789abc"], true).ToArguments());
        Assert.True(update is { Action: MachineAction.Update, CreateRestorePoint: true, Ids.Count: 3 });
    }

    [Test]
    public void The_helper_refuses_a_history_with_foreign_values()
    {
        var document = new BackupDocument();
        document.History.Add(new ChangeEntry
        {
            TweakId = FastStartup,
            Before = [RegistryValueBackup.From(@"SOFTWARE\Evil", "Run", RegistryData.Text("evil.exe"))]
        });
        var journal = new ChangeJournal(_registry, RegistryRoot.LocalMachine, document, _ => { });
        Assert.Equal(MachineResult.StorageNotTrusted, MachineTweakHost.Run(MachineRequest.Restore([FastStartup]), journal, () => true));
        Assert.False(_registry.KeyExists(RegistryRoot.LocalMachine, @"SOFTWARE\Evil"));
    }

    [Test]
    public void Without_a_restore_point_nothing_changes()
    {
        var journal = new ChangeJournal(_registry, RegistryRoot.LocalMachine, new BackupDocument(), _ => { });
        Assert.Equal(MachineResult.RestorePointFailed,
            MachineTweakHost.Run(MachineRequest.Set([FastStartup], true, true), journal, () => false));
        Assert.Equal(string.Empty, _registry.Dump());
    }

    [Test]
    public async Task A_package_changes_nothing_when_the_permission_is_declined()
    {
        var before = _registry.Dump();
        var engine = Engine();
        string[] ids = ["privacy-ad-id", FastStartup, "widgets-off"];
        foreach (var (answer, _) in new[] { (MachineResult.Declined, 0), (MachineResult.RestorePointFailed, 0) })
        {
            _machine.Answer = answer;
            var refused = false;
            try
            {
                await engine.ApplyAsync("Game", ids, createRestorePoint: true);
            }
            catch (Exception exception) when (exception is ElevationDeclinedException or InvalidOperationException)
            {
                refused = true;
            }

            Assert.True(refused, answer.ToString());
            Assert.Equal(before, _registry.Dump());
            Assert.Equal(0, engine.History.Count);
        }
    }

    [Test]
    public async Task One_refused_setting_does_not_stop_the_rest_of_a_package()
    {
        var engine = Engine();
        _registry.WritesBeforeFailure = 1;
        var outcome = await engine.ApplyAsync("Game", [FastStartup, "widgets-off", "privacy-ad-id"]);
        Assert.Sequence([FastStartup, "privacy-ad-id"], engine.History.Select(record => record.Entry.TweakId).Order());
        Assert.Equal(2, outcome.Applied!.EntryIds.Count);
    }

    [Test]
    public async Task Undoing_a_package_leaves_other_changes_alone()
    {
        var engine = Engine();
        await engine.SetAsync("dark-mode", true);
        var own = _registry.Dump();
        var applied = (await engine.ApplyAsync("Privacy", ["privacy-ad-id", "activity-history-off", "dark-mode"])).Applied!;
        Assert.Equal(2, applied.EntryIds.Count);
        // One line of it is taken back alone first.
        await UndoNewestAsync(engine, "privacy-ad-id");
        engine = Engine();
        await engine.UndoAsync(engine.FindApplied("Privacy")!);
        Assert.Equal(own, _registry.Dump());
        Assert.True(engine.FindApplied("Privacy") is null);
        Assert.True(engine.HasBackup("dark-mode"));
    }

    [Test]
    public void Settings_are_offered_only_where_they_mean_something()
    {
        IEnumerable<string> Offered(int build, GpuScheduling? scheduling) => new TweakEngine(
            _registry, _taskbar, _power, new FakeNotifier(), _machine, _folder.Path, build, scheduling).Available.Select(tweak => tweak.Id);

        Assert.True(Offered(22631, null).Contains("copilot-button-off") && !Offered(26100, null).Contains("copilot-button-off"));
        Assert.True(Offered(26100, null).Contains("recall-off") && !Offered(22631, null).Contains("recall-off"));
        Assert.False(Offered(26100, null).Contains(TweakCatalog.GpuSchedulingId));
        Assert.False(Offered(26100, new GpuScheduling(false, false)).Contains(TweakCatalog.GpuSchedulingId));
        Assert.True(Offered(26100, new GpuScheduling(true, false)).Contains(TweakCatalog.GpuSchedulingId));
        // Switched on by the driver: the value is missing, and a switch would show "off".
        Assert.False(Offered(26100, new GpuScheduling(true, true)).Contains(TweakCatalog.GpuSchedulingId));
    }

    [Test]
    public void No_setting_or_package_touches_security()
    {
        string[] untouchable = ["Defender", "WindowsUpdate", "SmartScreen", "DeviceGuard", "MitigationOptions", "EnableLUA", "Firewall", "Services"];
        foreach (var change in TweakCatalog.All.SelectMany(tweak => tweak.Changes))
        {
            if (change.KeyPath == @"SYSTEM\CurrentControlSet\Services\WerSvc")
            {
                // The one service Lumenox knows, and it can only be switched on.
                Assert.True(change is { ValueName: "Start", Value.Data: 3, WindowsDefault.Data: 3 });
                continue;
            }

            Assert.False(untouchable.Any(word => change.KeyPath.Contains(word, StringComparison.OrdinalIgnoreCase)
                || change.ValueName.Contains(word, StringComparison.OrdinalIgnoreCase)), $"{change.KeyPath} {change.ValueName}");
        }

        foreach (var item in Enum.GetValues<PackageKind>().SelectMany(TweakPackages.Items))
        {
            Assert.True(TweakCatalog.Find(item.TweakId) is { } tweak && !(item.Preselected && tweak.DeletesData), item.TweakId);
        }
    }

    public void Dispose() => _folder.Dispose();
}

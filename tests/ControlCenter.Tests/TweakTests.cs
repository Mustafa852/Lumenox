using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Tests;

internal sealed class TweakTests : IDisposable
{
    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";

    private readonly TempFolder _folder = new();
    private readonly FakeRegistry _registry = new();
    private readonly FakeTaskbar _taskbar = new();
    private readonly FakePower _power = new();
    private readonly FakeNotifier _notifier = new();

    private readonly FakeMachine _machine;

    public TweakTests() => _machine = new FakeMachine(_registry);

    private TweakEngine Engine(int build = 22631) => new(_registry, _taskbar, _power, _notifier, _machine, _folder.Path, build);

    private static TweakDefinition Tweak(string id) => TweakCatalog.All.Single(tweak => tweak.Id == id);

    [Test]
    public void Tweak_ids_are_unique_and_paths_name_no_root()
    {
        Assert.Equal(TweakCatalog.All.Count, TweakCatalog.All.Select(tweak => tweak.Id).Distinct().Count());
        Assert.True(TweakCatalog.All.All(tweak => tweak.Changes.All(change =>
            !change.KeyPath.StartsWith("HKEY", StringComparison.OrdinalIgnoreCase))));
    }

    [Test]
    public async Task Switching_off_puts_the_original_values_back()
    {
        _registry.Write(RegistryRoot.CurrentUser, Advanced, "HideFileExt", RegistryData.DWord(1));
        var engine = Engine();
        await engine.SetAsync("explorer-visibility", true);
        Assert.True(engine.IsActive(Tweak("explorer-visibility")));
        Assert.Equal<int?>(0, _registry.Number(Advanced, "HideFileExt"));
        Assert.Equal<int?>(1, _registry.Number(Advanced, "Hidden"));

        await engine.SetAsync("explorer-visibility", false);
        Assert.Equal<int?>(1, _registry.Number(Advanced, "HideFileExt"));
        // "Hidden" did not exist before, so it must not exist now.
        Assert.Equal<int?>(null, _registry.Number(Advanced, "Hidden"));
        Assert.False(engine.HasAnyBackup);
    }

    [Test]
    public async Task A_key_created_by_a_tweak_is_removed_again()
    {
        var engine = Engine();
        await engine.SetAsync(TweakCatalog.ContextMenuId, true);
        Assert.True(_registry.KeyExists(RegistryRoot.CurrentUser, ClassicMenu));
        await engine.SetAsync(TweakCatalog.ContextMenuId, false);
        Assert.False(_registry.KeyExists(RegistryRoot.CurrentUser, ClassicMenu));
    }

    [Test]
    public async Task Switching_off_something_already_on_writes_the_windows_default_and_stays_reversible()
    {
        _registry.Write(RegistryRoot.CurrentUser, Personalize, "EnableTransparency", RegistryData.DWord(0));
        var engine = Engine();
        Assert.True(engine.IsActive(Tweak("transparency-off")));

        await engine.SetAsync("transparency-off", false);
        Assert.Equal<int?>(1, _registry.Number(Personalize, "EnableTransparency"));

        await engine.RestoreAllAsync();
        Assert.Equal<int?>(0, _registry.Number(Personalize, "EnableTransparency"));
    }

    [Test]
    public async Task Restore_all_undoes_the_newest_change_first()
    {
        _registry.Write(RegistryRoot.CurrentUser, Personalize, "EnableTransparency", RegistryData.DWord(1));
        var engine = Engine();
        await engine.SetAsync("transparency-off", true);
        await engine.SetAsync(TweakCatalog.AcrylicId, true);

        await engine.RestoreAllAsync();
        Assert.Equal<int?>(1, _registry.Number(Personalize, "EnableTransparency"));
        Assert.False(engine.HasAnyBackup);
    }

    [Test]
    public async Task Game_mode_counts_as_on_when_windows_has_not_written_it()
    {
        var engine = Engine();
        var gameMode = Tweak(TweakCatalog.GameModeId);
        Assert.True(engine.IsActive(gameMode));
        await engine.SetAsync(gameMode.Id, false);
        Assert.False(engine.IsActive(gameMode));
    }

    [Test]
    public async Task Backups_survive_a_restart_and_the_first_backup_wins()
    {
        _registry.Write(RegistryRoot.CurrentUser, Advanced, "TaskbarAl", RegistryData.DWord(1));
        await Engine().SetAsync("taskbar-align-left", true);

        var restarted = Engine();
        Assert.True(restarted.HasBackup("taskbar-align-left"));
        await restarted.SetAsync("taskbar-align-left", true);
        var failures = await restarted.RestoreAllAsync();
        Assert.Equal(0, failures.Count);
        Assert.Equal<int?>(1, _registry.Number(Advanced, "TaskbarAl"));
    }

    [Test]
    public void A_damaged_backup_is_set_aside_not_overwritten()
    {
        var path = _folder.File("windows-tweak-backup.json", "{ not json");
        var engine = Engine();
        Assert.False(engine.HasAnyBackup);
        Assert.False(File.Exists(path));
        Assert.Equal(1, Directory.GetFiles(_folder.Path, "*.corrupt-*").Length);
    }

    [Test]
    public async Task Power_plan_changes_restore_the_previous_plan_and_remove_created_ones()
    {
        var engine = Engine();
        await engine.ActivatePowerPlanAsync(WellKnownPowerPlan.UltimatePerformance);
        await engine.ActivatePowerPlanAsync("fast");
        await engine.RestoreAllAsync();
        Assert.Equal("balanced", _power.Active);
        Assert.Sequence(["created"], _power.Deleted);
    }

    [Test]
    public async Task Taskbar_effect_is_backed_up_and_restored()
    {
        var engine = Engine();
        await engine.SetAsync(TweakCatalog.AcrylicId, true);
        Assert.True(_taskbar.IsActive);
        await engine.SetAsync(TweakCatalog.AcrylicId, false);
        Assert.False(_taskbar.IsActive);
        Assert.Equal(1, _taskbar.Restores);

        _taskbar.IsSupported = false;
        await Assert.ThrowsAsync<NotSupportedException>(() => engine.SetAsync(TweakCatalog.AcrylicId, true));
    }

    [Test]
    public async Task Mouse_settings_are_applied_immediately()
    {
        await Engine().SetAsync("mouse-precision-off", true);
        Assert.Equal<(int, int, int)?>((0, 0, 0), _notifier.Mouse);
    }

    [Test]
    public void Newer_windows_features_are_hidden_on_older_builds()
    {
        var windows10 = Engine(19045).Available.Select(tweak => tweak.Id).ToArray();
        Assert.False(windows10.Contains("taskbar-align-left"));
        Assert.True(windows10.Contains("dark-mode"));
        // Recall needs 24H2, nothing is known about the graphics card here, and crash records are not switched off.
        Assert.Sequence(["recall-off", TweakCatalog.GpuSchedulingId, TweakCatalog.CrashRecordsId],
            TweakCatalog.All.Except(Engine().Available).Select(tweak => tweak.Id));
    }

    public void Dispose() => _folder.Dispose();
}

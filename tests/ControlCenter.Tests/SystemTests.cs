using ControlCenter.Core;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Tests;

internal sealed class SystemTests : IDisposable
{
    private const string Run = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private readonly TempFolder _folder = new();

    [Test]
    public void Startup_entries_are_disabled_without_being_deleted()
    {
        var registry = new FakeRegistry();
        registry.Write(RegistryRoot.CurrentUser, Run, "Chat", RegistryData.Text("chat.exe"));
        _folder.File("startup/Notes.lnk");
        _folder.File("startup/desktop.ini");
        var manager = new StartupManager(registry, Path.Combine(_folder.Path, "startup"), string.Empty);

        var entries = manager.List();
        Assert.Sequence(["Chat", "Notes.lnk"], entries.Select(entry => entry.Name));
        Assert.True(entries.All(entry => entry.Enabled));

        manager.SetEnabled(entries[0], false);
        var after = manager.List();
        Assert.False(after[0].Enabled);
        Assert.Equal("chat.exe", after[0].Command);

        manager.SetEnabled(after[0], true);
        Assert.True(manager.List()[0].Enabled);
    }

    [Test]
    public void Autostart_can_be_switched_on_and_off()
    {
        var registry = new FakeRegistry();
        var autostart = new AutostartSetting(registry, @"C:\Apps\Lumenox.exe");
        Assert.False(autostart.IsEnabled);
        autostart.Set(true);
        Assert.True(autostart.IsEnabled);
        Assert.Equal("\"C:\\Apps\\Lumenox.exe\" --minimized",
            (string)registry.Read(RegistryRoot.CurrentUser, Run, "Lumenox")!.Data);
        autostart.Set(false);
        Assert.False(autostart.IsEnabled);
    }

    [Test]
    public async Task Cleaner_deletes_only_what_was_selected()
    {
        var old = TimeSpan.FromHours(3);
        var stale = _folder.File("temp/stale.tmp", "1234", old);
        var fresh = _folder.File("temp/fresh.tmp");
        var cache = _folder.File("local/Google/Chrome/User Data/Default/Cache/data_0", "abc");
        var cookies = _folder.File("local/Google/Chrome/User Data/Default/Network/Cookies", "keep me");
        var thumbs = _folder.File("local/Microsoft/Windows/Explorer/thumbcache_256.db", "t");
        var other = _folder.File("local/Microsoft/Windows/Explorer/iconcache.db", "i");
        var recycle = new FakeRecycleBin();
        var service = new CleanupService(new CleanupFolders(
            Path.Combine(_folder.Path, "temp"), Path.Combine(_folder.Path, "windows"),
            Path.Combine(_folder.Path, "local"), Path.Combine(_folder.Path, "programdata")), recycle);

        var scans = await service.ScanAsync();
        CleanupCategoryScan Scan(CleanupCategoryKind kind) => scans.Single(scan => scan.Kind == kind);
        Assert.Equal(1L, Scan(CleanupCategoryKind.UserTemporaryFiles).FileCount);
        Assert.Equal(4L, Scan(CleanupCategoryKind.UserTemporaryFiles).SizeBytes);
        Assert.Equal(1L, Scan(CleanupCategoryKind.BrowserCache).FileCount);
        Assert.Equal(1L, Scan(CleanupCategoryKind.ThumbnailCache).FileCount);

        var result = await service.CleanAsync(
            [Scan(CleanupCategoryKind.UserTemporaryFiles), Scan(CleanupCategoryKind.BrowserCache)]);
        Assert.Equal(2L, result.DeletedFiles);
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(cache));
        Assert.True(File.Exists(fresh));
        Assert.True(File.Exists(cookies));
        Assert.True(File.Exists(thumbs));
        Assert.True(File.Exists(other));
        Assert.False(recycle.Emptied);
    }

    [Test]
    public async Task Cleaner_names_whose_files_they_are_and_reports_what_stayed()
    {
        var old = TimeSpan.FromHours(3);
        _folder.File("temp/Setup/a.bin", "123456", old);
        var locked = _folder.File("temp/Setup/b.bin", "12", old);
        var loose = _folder.File("temp/loose.tmp", "123", old);
        _folder.File("local/CrashDumps/Game.exe.12.dmp", "1", old);
        _folder.File("local/CrashDumps/Game.exe.13.dmp", "1", old);
        var service = new CleanupService(new CleanupFolders(
            Path.Combine(_folder.Path, "temp"), _folder.Path + "/w", Path.Combine(_folder.Path, "local"), _folder.Path + "/p"), new FakeRecycleBin());

        var dumps = (await service.ScanAsync(CleanupCategoryKind.CrashDumpsAndLogs)).Parts.Single();
        Assert.Equal("Game.exe", dumps.Name);
        Assert.Equal(2L, dumps.FileCount);

        var scan = await service.ScanAsync(CleanupCategoryKind.UserTemporaryFiles);
        // The largest first; files that lie in no folder are shown together.
        Assert.Sequence(["Setup", "."], scan.Parts.Select(part => part.Id));
        Assert.Equal("Cleaner.Part.Loose", scan.Parts[1].LabelKey);

        // The user unticked the loose files, and a program holds one of the others.
        CleanupResult result;
        using (File.Open(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await service.CleanAsync([scan with { Parts = [scan.Parts[0]] }]);
        }

        Assert.Equal(6L, result.ReclaimedBytes);
        Assert.Equal((Path.GetFullPath(locked), CleanupSkip.InUse), result.Parts.Single().Skipped.Single());
        Assert.True(File.Exists(locked) && File.Exists(loose));
    }

    [Test]
    public void The_card_that_leads_to_the_internet_comes_first()
    {
        AdapterInfo Card(string name, string address) => new(name, name, name, 0, address, "10.0.0.1", [], false);
        var cards = new[] { Card("Virtual", "25.1.2.3"), Card("Cable", "192.168.1.5"), Card("Other", "172.16.0.2") };
        Assert.Sequence(["Cable", "Virtual", "Other"], NetworkMonitor.MainFirst(cards, "192.168.1.5").Select(card => card.Name));
        Assert.Sequence(["Virtual", "Cable", "Other"], NetworkMonitor.MainFirst(cards, null).Select(card => card.Name));
    }

    [Test]
    public void Parts_get_the_name_their_owner_uses()
    {
        foreach (var (full, name) in new[]
        {
            ("AMD Ryzen 5 5500 6-Core Processor", "Ryzen 5 5500"), ("NVIDIA GeForce RTX 3050", "RTX 3050"),
            ("Intel(R) Core(TM) i7-9700K CPU @ 3.60GHz", "Core i7-9700K"), ("13th Gen Intel(R) Core(TM) i5-13400F", "Core i5-13400F"), ("AMD", "AMD")
        })
        {
            Assert.Equal(name, PartNames.Short(full));
        }
    }

    [Test]
    public async Task Cleaner_does_not_follow_links_out_of_its_folders()
    {
        var precious = _folder.File("documents/thesis.docx", "work", TimeSpan.FromDays(1));
        Directory.CreateDirectory(Path.Combine(_folder.Path, "temp"));
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_folder.Path, "temp", "link"), Path.Combine(_folder.Path, "documents"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return; // Windows allows links only to administrators or in developer mode.
        }
        var service = new CleanupService(new CleanupFolders(
            Path.Combine(_folder.Path, "temp"), _folder.Path + "/w", _folder.Path + "/l", _folder.Path + "/p"), new FakeRecycleBin());

        var scans = await service.ScanAsync();
        await service.CleanAsync(scans.Where(scan => scan.Kind == CleanupCategoryKind.UserTemporaryFiles).ToArray());
        Assert.True(File.Exists(precious));
    }

    [Test]
    public void Health_score_explains_every_lost_point()
    {
        Assert.Equal(100, HealthAnalyzer.Analyze(new HealthInput()).Score);

        var report = HealthAnalyzer.Analyze(new HealthInput(
            MemoryPercent: 93, SystemDriveFreePercent: 5, CpuTemperature: 92, GpuTemperature: 60,
            DisplaysBelowMaximumRefresh: 1, EnabledStartupEntries: 20, Uptime: TimeSpan.FromDays(30), GameModeOff: true));
        Assert.Equal(Math.Max(0, 100 - report.Findings.Sum(finding => finding.Penalty)), report.Score);
        Assert.Equal("Health.Rating.Attention", report.RatingKey);
        Assert.Equal("Health.DiskCritical", report.Findings[0].MessageKey);
    }

    [Test]
    public void Manual_fan_speed_has_a_floor_and_a_temperature_limit()
    {
        Assert.Equal(30, FanSafety.Clamp(5, 0, 100));
        Assert.Equal(80, FanSafety.Clamp(95, 20, 80));
        Assert.Equal(30, FanSafety.Clamp(50, 0, 10));
        Assert.True(FanSafety.MustReturnToAutomatic(null, 86));
        Assert.False(FanSafety.MustReturnToAutomatic(70, null));
    }

    [Test]
    public void Monitor_capability_strings_are_parsed()
    {
        const string capabilities = "(prot(monitor)type(lcd)vcp(02 10 12 14(05 08 0B) 60(0F 11 12) 62)mccs_ver(2.1))";
        Assert.Sequence([0x0F, 0x11, 0x12], Mccs.ParseAllowedValues(capabilities, Mccs.InputSource));
        Assert.Sequence([0x05, 0x08, 0x0B], Mccs.ParseAllowedValues(capabilities, Mccs.ColorPreset));
        Assert.Sequence(Array.Empty<int>(), Mccs.ParseAllowedValues(capabilities, Mccs.Volume));
        Assert.Sequence(Array.Empty<int>(), Mccs.ParseAllowedValues("garbage", Mccs.InputSource));
    }

    [Test]
    public void Settings_survive_damage_and_reject_unknown_values()
    {
        var store = new SettingsStore(_folder.Path);
        Assert.Equal(UpdateModes.Automatic, store.Current.UpdateMode);
        store.Current.Theme = "dark";
        store.Current.CustomDisplayPreset.Add(new DisplayPreset("m1", 40, null));
        Assert.True(store.Save());
        var reloaded = new SettingsStore(_folder.Path);
        Assert.Equal("dark", reloaded.Current.Theme);
        Assert.Equal(40, reloaded.Current.CustomDisplayPreset.Single().Brightness);

        _folder.File("settings.json", """{ "Theme": "neon", "Language": "de", "UpdateMode": "x" }""");
        var odd = new SettingsStore(_folder.Path);
        Assert.Equal("system", odd.Current.Theme);
        Assert.Equal("tr", odd.Current.Language);
        Assert.Equal(UpdateModes.Automatic, odd.Current.UpdateMode);

        _folder.File("settings.json", "not json");
        Assert.Equal("system", new SettingsStore(_folder.Path).Current.Theme);
    }

    [Test]
    public void Sizes_and_uptime_are_readable()
    {
        Assert.Equal("0 B", Formatting.Bytes(-5));
        Assert.True(Formatting.Bytes(5L << 30).EndsWith(" GB", StringComparison.Ordinal));
        Assert.Equal("1g 2sa 3dk", Formatting.Uptime(new TimeSpan(1, 2, 3, 0), "g", "sa", "dk"));
    }

    public void Dispose() => _folder.Dispose();
}

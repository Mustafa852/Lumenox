using ControlCenter.Core.Games;

namespace ControlCenter.Tests;

internal sealed class CrashTests
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero);
    private const string Folder = @"D:\SteamLibrary\steamapps\common\Ships";
    private static readonly InstalledGame Ships = new("Ships", Folder, "77");

    private static CrashRecord Crash(string? module, uint? code = 0xC0000005, string? path = Folder + @"\Ships.exe") => new(Now, "Ships.exe", path, module, null, code);

    private static CrashCause Cause(CrashRecord crash, params SystemEvent[] events) => CrashReport.Judge(crash, events).Cause;

    [Test]
    public void The_file_and_the_code_point_to_the_cause()
    {
        Assert.Equal(CrashCause.Graphics, Cause(Crash("nvwgf2umx.dll")));
        Assert.Equal(CrashCause.Graphics, Cause(Crash("amdxx64.dll")));
        Assert.Equal(CrashCause.Graphics, Cause(Crash("KERNELBASE.dll", 0x887A0006)));
        Assert.Equal(CrashCause.Overlay, Cause(Crash("RTSSHooks64.dll")));
        Assert.Equal(CrashCause.Runtime, Cause(Crash("MSVCP140.dll")));
        Assert.Equal(CrashCause.Runtime, Cause(Crash("ntdll.dll", 0xC0000135)));
        Assert.Equal(CrashCause.OutOfMemory, Cause(Crash("KERNELBASE.dll", 0xE0000008)));
        Assert.Equal(CrashCause.Hardware, Cause(Crash("Ships.exe", 0xC000001D)));
        Assert.Equal(CrashCause.Disk, Cause(Crash("Ships.exe", 0xC0000006)));
        Assert.Equal(CrashCause.AntiCheat, Cause(Crash("EasyAntiCheat_EOS.dll")));
        Assert.Equal(CrashCause.Game, Cause(Crash("Ships.exe")));
        Assert.Equal(CrashCause.Unknown, Cause(Crash("unknown")));
        Assert.Equal(CrashCause.Frozen, Cause(Crash(null, null) with { Froze = true }));
    }

    [Test]
    public void What_windows_saw_at_the_same_moment_counts_more_than_the_file()
    {
        Assert.Equal(CrashCause.Graphics, Cause(Crash("Ships.exe"), new SystemEvent(Now.AddSeconds(-20), SystemEventKind.GraphicsReset)));
        Assert.Equal(CrashCause.Game, Cause(Crash("Ships.exe"), new SystemEvent(Now.AddHours(-1), SystemEventKind.GraphicsReset)));
        Assert.Equal(CrashCause.OutOfMemory, Cause(Crash("Ships.exe"), new SystemEvent(Now.AddMinutes(-5), SystemEventKind.MemoryShortage)));
    }

    [Test]
    public void The_report_of_an_unreal_game_is_read_without_personal_data()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <FGenericCrashContext><RuntimeProperties>
              <CrashType>GPUCrash</CrashType><ErrorMessage>Unreal Engine is exiting due to
              D3D device being lost.</ErrorMessage><UserName>somebody</UserName><MachineId>ABC</MachineId>
              <ExecutableName>Ships-Win64-Shipping</ExecutableName><MemoryStats.bIsOOM>0</MemoryStats.bIsOOM>
              <PCallStack>Ships-Win64-Shipping 0x00007ff6 + 12ab
              KERNEL32 0x0 + 1</PCallStack>
            </RuntimeProperties></FGenericCrashContext>
            """;
        var crash = UnrealReport.Parse(xml, Now, "Ships")!;
        Assert.Equal("Unreal Engine is exiting due to D3D device being lost.", crash.Report);
        Assert.Equal("Ships-Win64-Shipping.exe", crash.Program);
        Assert.Equal("Ships-Win64-Shipping", crash.Module);
        Assert.Equal(CrashCause.Graphics, Cause(crash));
        Assert.False(crash.ToString().Contains("somebody") || crash.ToString().Contains("ABC"));

        Assert.Equal(CrashCause.OutOfMemory, Cause(UnrealReport.Parse(xml.Replace("GPUCrash", "OutOfMemory").Replace("D3D device being lost", "x"), Now, "Ships")!));
        // Not a crash, damaged, and a file that tries to load others.
        Assert.True(UnrealReport.Parse(xml.Replace("GPUCrash", "Ensure"), Now, "Ships") is null);
        Assert.True(UnrealReport.Parse("<FGenericCrashContext><Crash", Now, "Ships") is null);
        Assert.True(UnrealReport.Parse("<!DOCTYPE a [<!ENTITY b SYSTEM \"file:///c:/x\">]><a>&b;</a>", Now, "Ships") is null);
    }

    [Test]
    public void Programs_that_are_no_games_are_left_out()
    {
        var summary = CrashReport.Build(new CrashRecords(
        [
            new(Now, "service.exe", @"C:\Program Files (x86)\ASUS\service.exe", "service.exe", null, 0xC0000005),
            new(Now, "EpicGamesLauncher.exe", @"C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe", "ntdll.dll", null, 0xC0000005),
            new(Now, "Mine.exe", @"D:\build\Mine.exe", "UnityPlayer.dll", null, 0x80000003),
            // The same program, this time in the driver.
            new(Now.AddDays(-1), "Mine.exe", @"D:\build\Mine.exe", "D3D12Core.dll", null, 0xC0000005)
        ], [], []));
        Assert.Sequence(["Mine"], summary.Games.Select(game => game.Name));
        Assert.Equal(2, summary.Games[0].Count);
        Assert.True(summary.IsComplete);
    }

    [Test]
    public void One_crash_written_down_twice_counts_once()
    {
        var path = Folder + @"\Ships\Binaries\Win64\Ships-Win64-Shipping.exe";
        var summary = CrashReport.Build(new CrashRecords(
        [
            new(Now, "Ships-Win64-Shipping.exe", path, "nvwgf2umx.dll", null, 0xC0000005),
            new(Now.AddSeconds(8), "Ships-Win64-Shipping.exe", null) { Project = "Ships", Report = "Out of video memory trying to allocate" }
        ], [], [Ships]));
        var game = summary.Games.Single();
        Assert.Equal(1, game.Count);
        Assert.Equal(CrashCause.GraphicsMemory, game.Cause);
        Assert.Sequence([CrashFixKind.ShaderCache, CrashFixKind.VerifyFiles, CrashFixKind.GameSettings], game.Fixes.Select(fix => fix.Kind));
        Assert.Equal("77", game.Fixes[1].Target);
    }

    [Test]
    public void A_removed_game_gets_no_fixes_and_comes_last()
    {
        var summary = CrashReport.Build(new CrashRecords(
        [
            new(Now, "Gone.exe", @"D:\SteamLibrary\steamapps\common\Gone\Gone.exe", "Gone.exe", null, 0xC0000005) { IsGone = true },
            Crash("Ships.exe") with { At = Now.AddDays(-5) }
        ], [], [Ships]));
        Assert.Sequence(["Ships", "Gone"], summary.Games.Select(game => game.Name));
        Assert.Equal(0, summary.Games[1].Fixes.Count);
        Assert.Equal("Crash.Advice.Gone", summary.Games[1].Advice.Single().Key);
    }

    [Test]
    public void A_page_file_set_by_hand_is_mentioned_only_where_memory_ran_out()
    {
        CrashSummary Build(CrashRecord crash) => CrashReport.Build(new CrashRecords([crash], [], [Ships]) { WindowsManagesPageFile = false });
        Assert.True(Build(Crash("KERNELBASE.dll", 0xC0000017)).Games[0].Advice.Any(phrase => phrase.Key == "Crash.Advice.PageFile"));
        Assert.False(Build(Crash("Ships.exe")).Games[0].Advice.Any(phrase => phrase.Key == "Crash.Advice.PageFile"));
    }

    [Test]
    public void Steam_files_are_read_and_odd_ones_refused()
    {
        const string libraries = """
            "libraryfolders" { "0" { "path"  "C:\\\\Program Files (x86)\\\\Steam" "apps" { "730" "1" } } "1" { "path"  "D:\\\\Games" } }
            """;
        Assert.Sequence([@"C:\Program Files (x86)\Steam", @"D:\Games"], SteamFiles.Libraries(libraries.Replace(@"\\\\", @"\\")));
        const string manifest = """
            "AppState" { "appid"  "77" "name"  "Ships" "installdir"  "Ships" "InstalledDepots" { "78" { "manifest" "1" } } }
            """;
        Assert.Equal(new InstalledGame("Ships", Path.Combine(@"D:\Games", "steamapps", "common", "Ships"), "77"), SteamFiles.Game(manifest, @"D:\Games"));
        Assert.True(SteamFiles.Game(manifest.Replace("\"77\"", "\"77 /x\""), @"D:\Games") is null);
        Assert.True(SteamFiles.Game(manifest.Replace("\"installdir\"  \"Ships\"", "\"installdir\"  \"..\""), @"D:\Games") is null);
    }

    [Test]
    public void Settings_are_put_aside_only_inside_the_games_folder()
    {
        using var folder = new TempFolder();
        folder.File("Ships/Saved/Config/a.ini");
        folder.File("outside/Saved/Config/a.ini");
        var local = new GameSettingsFolder(Path.Combine(folder.Path, "Ships", ".."));
        Assert.True(local.CanReset("Ships"));
        foreach (var name in new[] { "", "..", ".", @"..\outside", "../outside", "a/b", @"C:\x" })
        {
            Assert.False(local.CanReset(name), name);
        }

        local.Reset("Ships");
        Assert.Sequence(["Ships"], local.Projects());
        Assert.False(local.CanReset("Ships"));
        local.Restore("Ships");
        Assert.True(File.Exists(Path.Combine(folder.Path, "Ships/Saved/Config/a.ini")));
        Assert.Equal(0, local.Projects().Count);
    }

    [Test]
    public void Leaving_a_game_counts_only_shortly_before_a_real_crash()
    {
        using var folder = new TempFolder();
        int? Seconds(double after, bool froze = false)
        {
            var log = new SwitchLog(Path.Combine(folder.Path, Guid.NewGuid() + ".json"));
            log.Left("Ships.exe", Now.AddSeconds(-after));
            return log.Mark(new CrashRecords([Crash("Ships.exe") with { Froze = froze }], [], [])).Crashes!.Single().SecondsAfterSwitch;
        }

        Assert.Equal<int?>(3, Seconds(3));
        Assert.Equal<int?>(1, Seconds(0.6));
        // The crash itself takes the window away; that is not the user leaving.
        Assert.Equal<int?>(null, Seconds(0.1));
        Assert.Equal<int?>(null, Seconds(-2));
        Assert.Equal<int?>(null, Seconds(60));
        Assert.Equal<int?>(null, Seconds(3, froze: true));
    }

    [Test]
    public void Switching_does_not_hide_a_reason_that_was_written_down()
    {
        CrashSummary Build(CrashRecord crash) => CrashReport.Build(new CrashRecords([crash with { SecondsAfterSwitch = 2 }], [], []));
        Assert.Equal(CrashCause.AltTab, Build(Crash("Ships.exe")).Games.Single().Cause);
        Assert.Equal(CrashCause.Overlay, Build(Crash("DiscordHook64.dll")).Games.Single().Cause);
        var graphics = Build(Crash("nvwgf2umx.dll")).Games.Single();
        Assert.Equal(CrashCause.Graphics, graphics.Cause);
        Assert.True(graphics.Evidence.Any(phrase => phrase.Key == "Crash.Evidence.Switch"));
    }

    [Test]
    public async Task The_screen_mode_is_changed_without_touching_anything_else()
    {
        using var folder = new TempFolder();
        var registry = new FakeRegistry();
        GameScreen Screen() => new(registry, folder.Path, Path.Combine(folder.Path, "changes.json"));
        var path = Path.Combine(folder.Path, "Ships", "Saved", "Config", "Windows", "GameUserSettings.ini");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        // Odd bytes, two sections and both kinds of line ends, as real games write them.
        foreach (var encoding in new System.Text.Encoding[] { System.Text.Encoding.Latin1, System.Text.Encoding.Unicode })
        {
            var text = (encoding == System.Text.Encoding.Unicode ? "\uFEFF" : "") + "[A]\nFullscreenMode=0\r\nName=\u00e7\u00ff\n[B]\nFullscreenMode=1\npreferredfullscreenmode = 0\n;FullscreenMode=0";
            File.WriteAllBytes(path, encoding.GetBytes(text));
            Assert.Equal<ScreenMode?>(ScreenMode.Exclusive, Screen().ModeOf("Ships"));
            Screen().Change(CrashFixKind.Borderless, "Ships", "Ships");
            Assert.Equal(text.Replace("[A]\nFullscreenMode=0", "[A]\nFullscreenMode=1").Replace("preferredfullscreenmode = 0", "preferredfullscreenmode =1"),
                encoding.GetString(File.ReadAllBytes(path)));
            Assert.Equal<ScreenMode?>(ScreenMode.Borderless, Screen().ModeOf("Ships"));
            Screen().Undo(Screen().Changes.Single());
            Assert.Equal<ScreenMode?>(ScreenMode.Exclusive, Screen().ModeOf("Ships"));
            Assert.Equal(0, Screen().Changes.Count);
        }

        foreach (var bad in new[] { "..", @"..\Ships", "Ships.", "", "Other" })
        {
            Assert.Equal<ScreenMode?>(null, Screen().ModeOf(bad));
        }

        // A file that cannot be written leaves no note behind.
        File.SetAttributes(path, FileAttributes.ReadOnly);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Task.Run(() => Screen().Change(CrashFixKind.Borderless, "Ships", "Ships")));
        File.SetAttributes(path, FileAttributes.Normal);
        Assert.Equal(0, Screen().Changes.Count);
        Assert.Equal(1, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
    }

    [Test]
    public void A_layer_that_something_else_changed_keeps_the_new_part()
    {
        using var folder = new TempFolder();
        var registry = new FakeRegistry();
        var screen = new GameScreen(registry, folder.Path, Path.Combine(folder.Path, "changes.json"));
        const string layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
        const string program = @"C:\G\g.exe";
        string? Value() => registry.Read(ControlCenter.Core.Abstractions.RegistryRoot.CurrentUser, layers, program)?.Data as string;
        void Set(string value) => registry.Write(ControlCenter.Core.Abstractions.RegistryRoot.CurrentUser, layers, program, ControlCenter.Core.Abstractions.RegistryData.Text(value));

        Set("~ DISABLEDXMAXIMIZEDWINDOWEDMODE");
        screen.Change(CrashFixKind.FullscreenLayer, "G", program);
        Assert.Equal(null, Value());
        Set("~ HIGHDPIAWARE");
        screen.Undo(screen.Changes.Single());
        Assert.Equal("~ HIGHDPIAWARE DISABLEDXMAXIMIZEDWINDOWEDMODE", Value());
    }
}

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
}

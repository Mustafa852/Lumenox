using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;

namespace ControlCenter.Tests;

internal sealed class GraphicsTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly InstalledGame Ships = new("Ships", @"D:\SteamLibrary\steamapps\common\Ships", "77");
    private static readonly InstalledGame Racer = new("Racer", @"D:\SteamLibrary\steamapps\common\Racer", "88");
    private readonly TempFolder _folder = new();

    public void Dispose() => _folder.Dispose();

    private static SystemEvent Error(double daysAgo, SystemEventKind kind = SystemEventKind.GraphicsReset, int? degrees = null) =>
        new(Now.AddDays(-daysAgo), kind) { GpuTemperature = degrees };

    private static CrashRecord Closed(InstalledGame game, double daysAgo) =>
        new(Now.AddDays(-daysAgo).AddSeconds(5), game.Name + ".exe", $@"{game.Folder}\{game.Name}.exe", game.Name + ".exe", null, 0xC0000005);

    private static ComputerFacts Facts(double installedDaysAgo = 60, int driverAge = 30) => new()
    {
        Graphics =
        [
            new GraphicsCard("Intel(R) UHD Graphics", "31.0", new DateOnly(2020, 1, 1), 0),
            new GraphicsCard("NVIDIA GeForce RTX 4060", "32.0", DateOnly.FromDateTime(Now.AddDays(-driverAge).Date), 0) { InstalledAt = Now.AddDays(-installedDaysAgo) }
        ]
    };

    private static GraphicsFindings Check(IReadOnlyList<SystemEvent>? events, ComputerFacts? facts = null, params CrashRecord[] crashes) =>
        GraphicsCheck.Build(new CrashRecords(crashes, events, [Ships, Racer]) { EventsFrom = Now.AddDays(-90) }, facts ?? Facts(), [], Now);

    [Test]
    public void Many_lines_about_one_crash_count_once()
    {
        var found = Check([Error(2), Error(2.0001), Error(1.9999), Error(9)], null, Closed(Ships, 2));
        Assert.Equal(2, found.Crashes.Count);
        Assert.True(found.Crashes[0] > found.Crashes[1]);
        Assert.Equal(1, found.CountSince(Now.AddDays(-5)));
        Assert.True(found.Evidence.Any(phrase => phrase.Key == "Graphics.Evidence.Games" && phrase.Arguments[0] is "Ships"));
    }

    [Test]
    public void A_driver_is_suspected_only_when_it_was_quiet_long_enough_before()
    {
        var started = Check([Error(1), Error(3)], Facts(installedDaysAgo: 10));
        Assert.Equal(GraphicsSuspect.NewDriver, started.Suspect);
        Assert.Equal(GraphicsStep.DriverBack, started.Steps[0]);
        Assert.False(started.Steps.Contains(GraphicsStep.Driver));

        Assert.Equal(GraphicsSuspect.Unclear, Check([Error(1), Error(3), Error(20)], Facts(installedDaysAgo: 10)).Suspect);
        // It ran well for weeks with this driver.
        Assert.Equal(GraphicsSuspect.Unclear, Check([Error(1), Error(3)], Facts(installedDaysAgo: 40)).Suspect);
        // The log begins shortly before the driver came, so nobody knows how it was before.
        var records = new CrashRecords([], [Error(1), Error(3)], []) { EventsFrom = Now.AddDays(-12) };
        Assert.Equal(GraphicsSuspect.Unclear, GraphicsCheck.Build(records, Facts(installedDaysAgo: 10), [], Now).Suspect);
    }

    [Test]
    public void Heat_and_hardware_errors_come_before_the_driver()
    {
        var hot = Check([Error(1, degrees: 91), Error(3, degrees: 89), Error(5)], Facts(installedDaysAgo: 10));
        Assert.Equal(GraphicsSuspect.Heat, hot.Suspect);
        Assert.Equal(GraphicsStep.Heat, hot.Steps[0]);
        Assert.Equal(hot.Steps.Count, hot.Steps.Distinct().Count());
        Assert.Equal(GraphicsSuspect.NewDriver, Check([Error(1, degrees: 70), Error(3, degrees: 89)], Facts(installedDaysAgo: 10)).Suspect);

        var power = Check([Error(1), Error(3), Error(0.999, SystemEventKind.SuddenRestart)], Facts(installedDaysAgo: 10));
        Assert.Equal(GraphicsSuspect.Hardware, power.Suspect);
        Assert.Equal(GraphicsStep.Power, power.Steps[0]);
    }

    [Test]
    public void One_game_is_named_only_when_every_error_happened_in_it()
    {
        SystemEvent[] errors = [Error(1), Error(3), Error(5)];
        var one = Check(errors, null, Closed(Ships, 1), Closed(Ships, 3), Closed(Ships, 5));
        Assert.Equal(GraphicsSuspect.OneGame, one.Suspect);
        Assert.Equal("77", one.Game!.SteamId);
        Assert.Equal(GraphicsStep.GameFiles, one.Steps[0]);
        Assert.Equal(GraphicsSuspect.Unclear, Check(errors, null, Closed(Ships, 1), Closed(Ships, 3)).Suspect);
        Assert.Equal(GraphicsSuspect.ManyGames, Check(errors, null, Closed(Ships, 1), Closed(Racer, 3)).Suspect);
        Assert.Equal(GraphicsSuspect.OldDriver, Check(errors, Facts(driverAge: 300), Closed(Ships, 1), Closed(Racer, 3)).Suspect);
    }

    [Test]
    public void Nothing_written_down_is_not_called_fine()
    {
        Assert.Equal(GraphicsSuspect.NoRecord, Check([]).Suspect);
        Assert.Equal(GraphicsSuspect.NotReadable, Check(null).Suspect);
        // The computer goes off without a word: power is looked at first.
        Assert.Equal(GraphicsStep.Power, Check([Error(2, SystemEventKind.SuddenRestart)]).Steps[0]);
        Assert.Equal(SystemEventKind.GraphicsStop, SystemEvent.AfterRestart(0x116));
        Assert.Equal(SystemEventKind.SuddenRestart, SystemEvent.AfterRestart(0));
        Assert.Equal(1, Check([Error(2, SystemEventKind.GraphicsStop)]).Crashes.Count);
    }

    [Test]
    public void Only_the_temperature_right_before_a_crash_is_saved()
    {
        var path = Path.Combine(_folder.Path, "heat.json");
        var log = new HeatLog(path);
        var records = new CrashRecords([Closed(Ships, 0)], [Error(0), Error(4)], []);
        Assert.True(log.Mark(records).Events!.All(item => item.GpuTemperature is null));
        Assert.False(File.Exists(path));

        log.Add(95, Now.AddMinutes(-5));
        log.Add(81.6, Now.AddSeconds(-40));
        log.Add(79, Now.AddSeconds(-10));
        log.Add(99, Now.AddSeconds(20));
        var marked = log.Mark(records);
        Assert.Equal(82, marked.Events![0].GpuTemperature);
        Assert.Equal(82, marked.Crashes![0].GpuTemperature);
        Assert.True(marked.Events[1].GpuTemperature is null);
        Assert.Equal(82, new HeatLog(path).Mark(records).Events![0].GpuTemperature);

        File.WriteAllText(path, "{ damaged");
        Assert.True(new HeatLog(path).Mark(records).Events![0].GpuTemperature is null);
    }
}

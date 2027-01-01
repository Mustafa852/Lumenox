using System.Text;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Models;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Tests;

internal sealed class GameTests
{
    private static readonly GpuScheduling On = new(true, true);

    private static DisplayDescriptor Screen(double? rate, double? maximum) =>
        new("id", "Screen", true, false, null, null, 1920, 1080, rate, null, null) { MaximumRefreshRateHz = maximum };

    private static BottleneckState State(ComputerFacts facts, BottleneckKind kind, params DisplayDescriptor[] displays) =>
        BottleneckScan.Run(facts, displays.Length == 0 ? [Screen(144, 144)] : displays, On).First(item => item.Kind == kind).State;

    [Test]
    public void A_good_computer_has_no_bottleneck()
    {
        var found = BottleneckScan.Run(FakeComputer.Desktop, [Screen(143.97, 144)], On);
        Assert.True(found.All(item => item.State == BottleneckState.Fine),
            string.Join(", ", found.Where(item => item.State != BottleneckState.Fine).Select(item => item.Kind)));
        Assert.Equal(Enum.GetValues<BottleneckKind>().Length, found.Count);
    }

    [Test]
    public void Every_bottleneck_is_found_and_says_what_to_do()
    {
        var facts = FakeComputer.Desktop with
        {
            Memory = [new MemoryModule(8L << 30, "DDR4", "F4-3600C18-8GTZR", 3600, 2133)],
            Processor = new ProcessorFacts("Test", 6, 12, 4),
            Disks =
            [
                new DiskFacts("Fast", DiskKind.SolidState, DiskHealth.Healthy, 1),
                new DiskFacts("Spinning", DiskKind.HardDisk, DiskHealth.Healthy, 1) { HoldsWindows = true }
            ],
            SystemVolume = new VolumeFacts("C:", 10L << 30, 500L << 30)
        };
        var found = BottleneckScan.Run(facts, [Screen(60, 144), Screen(60, 60)], new GpuScheduling(true, false));
        var bad = found.Where(item => item.State == BottleneckState.Found).ToArray();
        Assert.Equal(6, bad.Length);
        Assert.True(bad.All(item => item.Advice is not null));
        Assert.Equal(BottleneckState.Optional, found.Single(item => item.Kind == BottleneckKind.GpuScheduling).State);
        // What needs the user comes first.
        Assert.Sequence(found.Select(item => item.State).Order(), found.Select(item => item.State));
    }

    [Test]
    public void What_could_not_be_read_is_never_called_fine()
    {
        var found = BottleneckScan.Run(new ComputerFacts(), [], null);
        Assert.True(found.All(item => item.State == BottleneckState.Unknown));
        // A data disk that spins says nothing about the one Windows is on.
        var facts = FakeComputer.Desktop with { Disks = [new DiskFacts("Spinning", DiskKind.HardDisk, DiskHealth.Healthy, 1)] };
        Assert.Equal(BottleneckState.Unknown, State(facts, BottleneckKind.WindowsDisk));
        Assert.Equal(BottleneckState.Unknown, State(facts, BottleneckKind.RefreshRate, Screen(60, null)));
    }

    [Test]
    public void The_mouse_rate_ignores_pauses()
    {
        // One second of movement, one second of rest, one second of movement.
        static IEnumerable<double> Moving(double from, double hertz) => Enumerable.Range(0, (int)hertz).Select(i => from + i / hertz);
        foreach (var hertz in new[] { 125d, 500, 1000, 8000 })
        {
            var rate = PollingRate.From(Moving(0, hertz).Concat(Moving(2, hertz)).ToArray());
            Assert.True(rate is { } value && Math.Abs(value - hertz) <= hertz * 0.05, $"{hertz} Hz was read as {rate}");
        }

        Assert.True(PollingRate.From([]) is null);
        Assert.True(PollingRate.From([0, 0.5, 1.2, 3]) is null, "a few nudges are not a measurement");
    }

    [Test]
    public void Ping_and_loss_are_summarised()
    {
        var summary = PingSummary.From([new("h", true, 10), new("h", false, 0), new("h", true, 20), new("h", true, 10)]);
        Assert.Equal(25d, summary.LossPercent);
        Assert.True(Math.Abs(summary.AverageMilliseconds!.Value - 13.33) < 0.01);
        Assert.Equal<double?>(10, summary.JitterMilliseconds);
        var silent = PingSummary.From([new("h", false, 0)]);
        Assert.True(silent is { LossPercent: 100, AverageMilliseconds: null });
    }

    [Test]
    public void Small_differences_are_not_sold_as_gains()
    {
        var start = new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero);
        Measurement Take(double ping, double? mouse, double seconds, DateTimeOffset at) =>
            new(at, new PingSummary(30, 30, ping, 3), mouse, new StartupTimes(12, seconds, at));
        MeasureVerdict Verdict(MeasurementPair pair, MeasureKind kind) => pair.Compare().Single(line => line.Kind == kind).Verdict;

        var noise = new MeasurementPair { Before = Take(20, 1000, 17, start), After = Take(18, 960, 16, start.AddHours(1)) };
        Assert.True(noise.Compare().All(line => line.Verdict == MeasureVerdict.Same));

        var real = new MeasurementPair { Before = Take(40, 125, 30, start), After = Take(20, 1000, 15, start.AddHours(1)) };
        Assert.Equal(MeasureVerdict.Better, Verdict(real, MeasureKind.Ping));
        Assert.Equal(MeasureVerdict.Better, Verdict(real, MeasureKind.MouseRate));
        Assert.Equal(MeasureVerdict.Better, Verdict(real, MeasureKind.WindowsStart));

        var sameStart = new MeasurementPair { Before = Take(40, null, 30, start), After = Take(60, 1000, 30, start) };
        Assert.Equal(MeasureVerdict.Worse, Verdict(sameStart, MeasureKind.Ping));
        Assert.Equal(MeasureVerdict.Incomplete, Verdict(sameStart, MeasureKind.MouseRate));
        Assert.Equal(MeasureVerdict.NotRestarted, Verdict(sameStart, MeasureKind.WindowsStart));
    }

    [Test]
    public void Repair_progress_is_read_in_any_language_and_encoding()
    {
        foreach (var (encoding, pieces, expected) in new (Encoding, string[], int?)[]
        {
            (Encoding.ASCII, ["Version: 10.0.26100.1\r\n\r\n[==     4.9%     ]", "\r[=====  38.0%   ]"], 38),
            (Encoding.ASCII, ["[==  20.0%  ] \r[== 10", "0.0%  ]"], 100),
            (Encoding.Unicode, ["Verification 7% complete.\r", "Verification 12% complete.\r"], 12),
            (Encoding.Unicode, ["Doğrulama %45 tamamlandı.\r"], 45),
            (Encoding.Unicode, ["Beginning system scan. This process will take some time."], null)
        })
        {
            var progress = new RepairProgress();
            int? last = null;
            foreach (var piece in pieces)
            {
                last = progress.Read(encoding.GetBytes(piece)) ?? last;
            }

            Assert.Equal(expected, last);
        }
    }

    [Test]
    public void The_file_checker_log_counts_only_this_run()
    {
        const string old = "2026-12-31 08:00:00, Info                  CSI    00000001 [SR] Cannot repair member file [l:9]'old.dll' of X";
        string Line(string text) => $"2027-01-01 10:00:05, Info                  CSI    00000002 [SR] {text}";
        var since = new DateTime(2027, 1, 1, 10, 0, 0);
        Assert.Equal(SystemFileResult.Unknown, SystemFileLog.Read([old, "damaged line"], since));
        Assert.Equal(SystemFileResult.Healthy, SystemFileLog.Read([old, Line("Verifying 100 components"), Line("Verify complete")], since));
        Assert.Equal(SystemFileResult.Repaired,
            SystemFileLog.Read([Line("Repairing corrupted file [l:9]'a.dll' from store"), Line("Verify complete")], since));
        Assert.Equal(SystemFileResult.Unrepaired,
            SystemFileLog.Read([Line("Repairing corrupted file [l:9]'a.dll'"), Line("Cannot repair member file [l:9]'b.dll'"), Line("Verify complete")], since));
    }

    [Test]
    public void Windows_and_driver_parts_are_never_suggested_for_closing()
    {
        foreach (var name in new[] { "explorer", "dwm", "MsMpEng", "Lumenox", "nvcontainer", "RtkAudUService64" })
        {
            Assert.False(ProtectedProcesses.MaySuggest(name), name);
        }

        Assert.True(ProtectedProcesses.MaySuggest("Discord"));
    }
}

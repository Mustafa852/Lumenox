using System.Globalization;
using ControlCenter.Core.Models;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Core.Computer;

public enum BottleneckKind
{
    MemorySpeed,
    MemoryModules,
    RefreshRate,
    WindowsDisk,
    CoreLimit,
    DiskSpace,
    GpuScheduling
}

/// <summary>Ordered by how much the user should care.</summary>
public enum BottleneckState
{
    Found,
    Optional,

    /// <summary>Windows gave no answer. Never shown as fine.</summary>
    Unknown,
    Fine
}

/// <param name="Advice">What to do about it, in steps the user can follow. Null when there is nothing to do.</param>
public sealed record Bottleneck(BottleneckKind Kind, BottleneckState State, Phrase Text, Phrase? Advice = null, PartLink? Link = null);

/// <summary>Looks for the few things that really hold games back. It promises no frame rate.</summary>
public static class BottleneckScan
{
    public static IReadOnlyList<Bottleneck> Run(
        ComputerFacts facts, IReadOnlyList<DisplayDescriptor> displays, GpuScheduling? scheduling)
    {
        var found = new List<Bottleneck> { MemorySpeed(facts), MemoryModules(facts) };
        found.AddRange(RefreshRates(displays));
        found.Add(WindowsDisk(facts));
        found.Add(CoreLimit(facts));
        found.Add(DiskSpace(facts));
        found.Add(Scheduling(scheduling));
        return found.OrderBy(item => item.State).ToArray();
    }

    private static Bottleneck Unknown(BottleneckKind kind) => new(kind, BottleneckState.Unknown, new Phrase("Game.Unknown"));

    private static Bottleneck MemorySpeed(ComputerFacts facts)
    {
        const BottleneckKind kind = BottleneckKind.MemorySpeed;
        if (ComputerReport.MemorySpeed(facts) is not { Running: > 0 } speed)
        {
            return Unknown(kind);
        }

        return speed.IsSlow
            ? new(kind, BottleneckState.Found, new Phrase("Game.MemorySpeed.Found", speed.Rated, speed.Running), new Phrase("Game.MemorySpeed.Advice"),
                new PartLink("Game.Link.Computer", "page:Computer"))
            : new(kind, BottleneckState.Fine, new Phrase("Game.MemorySpeed.Fine", speed.Running));
    }

    private static Bottleneck MemoryModules(ComputerFacts facts)
    {
        const BottleneckKind kind = BottleneckKind.MemoryModules;
        return facts.Memory switch
        {
            null or { Count: 0 } => Unknown(kind),
            [var only] => new(kind, BottleneckState.Found, new Phrase("Game.MemoryModules.Found", Formatting.Bytes(only.Bytes)),
                new Phrase(facts.IsLaptop ? "Game.MemoryModules.LaptopAdvice" : "Game.MemoryModules.Advice")),
            var modules => new(kind, BottleneckState.Fine, new Phrase("Game.MemoryModules.Fine", modules.Count))
        };
    }

    private static IEnumerable<Bottleneck> RefreshRates(IReadOnlyList<DisplayDescriptor> displays)
    {
        const BottleneckKind kind = BottleneckKind.RefreshRate;
        static string Hertz(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture);

        var known = displays.Where(display => display is { IsConnected: true, RefreshRateHz: > 0, MaximumRefreshRateHz: > 0 }).ToArray();
        if (known.Length == 0)
        {
            return [Unknown(kind)];
        }

        // 59.94 and 60 are the same setting.
        var slow = known.Where(display => display.RefreshRateHz < display.MaximumRefreshRateHz - 1).ToArray();
        return slow.Length > 0
            ? slow.Select(display => new Bottleneck(kind, BottleneckState.Found,
                new Phrase("Game.RefreshRate.Found", display.FriendlyName, Hertz(display.RefreshRateHz!.Value), Hertz(display.MaximumRefreshRateHz!.Value)),
                new Phrase("Game.RefreshRate.Advice"), new PartLink("Game.Link.Monitors", "page:Monitors")))
            : [new Bottleneck(kind, BottleneckState.Fine, new Phrase("Game.RefreshRate.Fine",
                string.Join(" · ", known.Select(display => $"{display.FriendlyName} {Hertz(display.RefreshRateHz!.Value)} Hz"))))];
    }

    private static Bottleneck WindowsDisk(ComputerFacts facts)
    {
        const BottleneckKind kind = BottleneckKind.WindowsDisk;
        return facts.Disks?.FirstOrDefault(disk => disk.HoldsWindows) switch
        {
            { Kind: DiskKind.HardDisk } disk => new(kind, BottleneckState.Found, new Phrase("Game.WindowsDisk.Found", disk.Name),
                new Phrase("Game.WindowsDisk.Advice")),
            { Kind: DiskKind.SolidState } disk => new(kind, BottleneckState.Fine, new Phrase("Game.WindowsDisk.Fine", disk.Name)),
            _ => Unknown(kind)
        };
    }

    private static Bottleneck CoreLimit(ComputerFacts facts)
    {
        const BottleneckKind kind = BottleneckKind.CoreLimit;
        return facts.Processor switch
        {
            null or { Threads: <= 0 } => Unknown(kind),
            { } processor when processor.UsableThreads < processor.Threads => new(kind, BottleneckState.Found,
                new Phrase("Game.CoreLimit.Found", processor.UsableThreads, processor.Threads), new Phrase("Game.CoreLimit.Advice"),
                new PartLink("Game.Link.SystemConfiguration", "msconfig.exe")),
            { } processor => new(kind, BottleneckState.Fine, new Phrase("Game.CoreLimit.Fine", processor.Threads))
        };
    }

    private static Bottleneck DiskSpace(ComputerFacts facts)
    {
        const BottleneckKind kind = BottleneckKind.DiskSpace;
        if (facts.SystemVolume is not { TotalBytes: > 0 } volume)
        {
            return Unknown(kind);
        }

        var percent = Math.Round(volume.FreePercent);
        return volume.FreePercent < ComputerReport.LowSpacePercent
            ? new(kind, BottleneckState.Found, new Phrase("Game.DiskSpace.Found", volume.Name, Formatting.Bytes(volume.FreeBytes), percent),
                new Phrase("Game.DiskSpace.Advice"), new PartLink("Computer.Link.Cleaner", "page:Cleaner"))
            : new(kind, BottleneckState.Fine, new Phrase("Game.DiskSpace.Fine", volume.Name, Formatting.Bytes(volume.FreeBytes), percent));
    }

    private static Bottleneck Scheduling(GpuScheduling? scheduling)
    {
        const BottleneckKind kind = BottleneckKind.GpuScheduling;
        return scheduling switch
        {
            null => Unknown(kind),
            { IsSupported: false } => new(kind, BottleneckState.Fine, new Phrase("Game.GpuScheduling.Unsupported")),
            { IsEnabled: true } => new(kind, BottleneckState.Fine, new Phrase("Game.GpuScheduling.Fine")),
            _ => new(kind, BottleneckState.Optional, new Phrase("Game.GpuScheduling.Off"), new Phrase("Game.GpuScheduling.Advice"),
                new PartLink("Game.Link.Tweaks", "page:Tweaks"))
        };
    }
}

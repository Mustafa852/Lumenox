using System.Text.RegularExpressions;
using ControlCenter.Core.Computer;

namespace ControlCenter.Core.Tweaks;

public enum TweakFit
{
    Recommended,

    /// <summary>It works here, but the reason says why it may not matter.</summary>
    Optional,
    NotRecommended
}

public sealed record Advice(TweakFit Fit, Phrase Reason);

/// <summary>Judges settings by the parts of this computer. Says nothing when a part could not be read or makes no difference.</summary>
public static partial class TweakAdvice
{
    private const long Low = 9L << 30;

    public static Advice? For(string tweakId, ComputerFacts facts)
    {
        var memory = facts.Memory?.Sum(module => module.Bytes) is > 0 and var bytes ? bytes : (long?)null;
        var windowsDisk = facts.Disks?.FirstOrDefault(disk => disk.HoldsWindows)?.Kind;
        switch (tweakId)
        {
            case TweakCatalog.GpuSchedulingId:
                var nvidia = facts.Graphics?.Select(card => card.Name).FirstOrDefault(HardwareNames.IsNvidia);
                return nvidia is null ? null
                    : FrameGeneration().IsMatch(nvidia) ? new(TweakFit.Recommended, new Phrase("Advice.Scheduling.Needed", nvidia))
                    : new(TweakFit.Optional, new Phrase("Advice.Scheduling.Optional", nvidia));

            case "power-throttling-off":
                return facts.IsLaptop
                    ? new(TweakFit.NotRecommended, new Phrase("Advice.Power.Laptop"))
                    : new(TweakFit.Optional, new Phrase("Advice.Power.Desktop"));

            case "background-apps-off" or "widgets-off":
                return memory is not { } size ? null
                    : size < Low ? new(TweakFit.Recommended, new Phrase("Advice.Memory.Low", Formatting.Bytes(size)))
                    : new(TweakFit.Optional, new Phrase("Advice.Memory.Enough", Formatting.Bytes(size)));

            case "game-dvr-off":
                return memory < Low ? new(TweakFit.Recommended, new Phrase("Advice.Memory.Low", Formatting.Bytes(memory.Value)))
                    : facts.Processor is { Cores: > 0 and <= 4 } processor
                        ? new(TweakFit.Recommended, new Phrase("Advice.Capture.Cores", processor.Cores))
                    : null;

            case "fast-startup-off":
                return windowsDisk switch
                {
                    DiskKind.HardDisk => new(TweakFit.NotRecommended, new Phrase("Advice.Startup.HardDisk")),
                    DiskKind.SolidState => new(TweakFit.Optional, new Phrase("Advice.Startup.SolidState")),
                    _ => null
                };

            default:
                return null;
        }
    }

    /// <summary>DLSS frame generation needs an RTX 40 or newer.</summary>
    [GeneratedRegex(@"RTX\s*[4-9]0[5-9]0", RegexOptions.IgnoreCase)]
    private static partial Regex FrameGeneration();
}

using ControlCenter.Core.SystemTools;

namespace ControlCenter.Core.Computer;

/// <summary>Ordered by what should be looked at first: data at risk, then broken parts, then what holds the computer back.</summary>
public enum FindingKind
{
    DiskHealth,
    Devices,
    DiskSpace,
    CoreLimit,
    MemorySpeed,
    RefreshRate,
    WindowsDisk,
    Security,
    MemoryModules,
    Startup
}

/// <param name="Link">The Lumenox page that says more about it.</param>
public sealed record Finding(FindingKind Kind, Phrase Title, IReadOnlyList<Phrase> Lines, Phrase? Advice, PartLink Link);

/// <param name="Unread">How many checks got no answer. They are never counted as fine.</param>
public sealed record FirstLookResult(IReadOnlyList<Finding> Findings, int Unread);

/// <summary>What a new user should hear about their computer first. Reads nothing itself and asks nothing online.</summary>
public static class FirstLook
{
    public const int Shown = 3;

    private static readonly PartLink ComputerPage = new("Game.Link.Computer", "page:Computer");

    /// <param name="facts">Null when reading the computer failed.</param>
    /// <param name="bottlenecks">The result of <see cref="BottleneckScan"/>.</param>
    /// <param name="startupPrograms">Null when they could not be listed.</param>
    public static FirstLookResult Build(ComputerFacts? facts, IReadOnlyList<Bottleneck> bottlenecks, int? startupPrograms)
    {
        var findings = new List<Finding>();
        if (facts?.Disks?.Where(disk => disk.Health is DiskHealth.Warning or DiskHealth.Failing).ToArray() is { Length: > 0 } failing)
        {
            findings.Add(new Finding(FindingKind.DiskHealth, new Phrase("Welcome.DiskHealth"),
                failing.Select(disk => new Phrase("Computer.Plain", disk.Name)).ToArray(), new Phrase("Computer.DiskFailing"), ComputerPage));
        }

        if (facts?.Problems is { } problems && ComputerReport.Broken(problems) is { Count: > 0 } broken)
        {
            findings.Add(new Finding(FindingKind.Devices, new Phrase("Computer.DeviceCount", broken.Count),
                broken.Select(ComputerReport.Describe).ToArray(), null, ComputerPage));
        }

        // Two slow screens are one subject.
        findings.AddRange(bottlenecks.Where(item => item.State == BottleneckState.Found).GroupBy(item => item.Kind).Select(group =>
            new Finding(KindOf(group.Key), new Phrase($"Game.{group.Key}.Title"), group.Select(item => item.Text).ToArray(),
                group.First().Advice, group.First().Link is { } link && link.Address.StartsWith("page:", StringComparison.Ordinal)
                    ? link : new PartLink("Welcome.Link.Game", "page:Game"))));

        if (facts?.Security is { } security && ComputerReport.SwitchedOff(security) is { Count: > 0 } off)
        {
            findings.Add(new Finding(FindingKind.Security, new Phrase("Computer.Part.Security"), off, new Phrase("Computer.SecurityNote"), ComputerPage));
        }

        // The same limits as the health score, so the two never disagree.
        var startup = HealthAnalyzer.Analyze(new HealthInput(EnabledStartupEntries: startupPrograms ?? 0)).Findings;
        findings.AddRange(startup.Select(finding => new Finding(FindingKind.Startup, new Phrase("Nav.Startup"),
            [new Phrase(finding.MessageKey, finding.Arguments)], new Phrase("Welcome.StartupAdvice"), new PartLink("Welcome.Link.Startup", "page:Startup"))));

        bool[] unread =
        [
            facts?.Problems is null,
            facts?.Security is not { SecureBoot: not null, Tpm: not null, MemoryIntegrity: not null },
            facts?.Disks is not { Count: > 0 } disks || disks.Any(disk => disk.Health == DiskHealth.Unknown),
            startupPrograms is null
        ];
        return new FirstLookResult(findings.OrderBy(finding => finding.Kind).ToArray(),
            unread.Count(missing => missing) + bottlenecks.Count(item => item.State == BottleneckState.Unknown));
    }

    private static FindingKind KindOf(BottleneckKind kind) => kind switch
    {
        BottleneckKind.DiskSpace => FindingKind.DiskSpace,
        BottleneckKind.CoreLimit => FindingKind.CoreLimit,
        BottleneckKind.MemorySpeed => FindingKind.MemorySpeed,
        BottleneckKind.RefreshRate => FindingKind.RefreshRate,
        BottleneckKind.WindowsDisk => FindingKind.WindowsDisk,
        BottleneckKind.MemoryModules => FindingKind.MemoryModules,
        // GPU scheduling is only ever a suggestion, never a finding.
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null)
    };
}

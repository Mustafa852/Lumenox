using System.Runtime.InteropServices;
using ControlCenter.Core.Models;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Core.Abstractions;

public interface IPowerPlanService
{
    Task<IReadOnlyList<PowerPlan>> ListAsync(CancellationToken cancellationToken = default);

    Task ActivateAsync(string planId, CancellationToken cancellationToken = default);

    /// <summary>Activates a well-known plan, creating it from the Windows template when it is missing.</summary>
    Task<PowerPlanActivation> ActivateWellKnownAsync(WellKnownPowerPlan plan, CancellationToken cancellationToken = default);

    Task DeleteAsync(string planId, CancellationToken cancellationToken = default);
}

public sealed record PowerPlan(string Id, string Name, bool IsActive);

public sealed record PowerPlanActivation(string PreviousPlanId, string ActivePlanId, string? CreatedPlanId);

public enum WellKnownPowerPlan
{
    Balanced,
    HighPerformance,
    UltimatePerformance
}

public interface ITaskbarEffectService
{
    bool IsSupported { get; }

    bool IsActive { get; }

    /// <summary>Reads the current taskbar composition so it can be restored later.</summary>
    TaskbarSnapshot Capture();

    void Apply();

    void Restore(TaskbarSnapshot snapshot);

    /// <summary>Keeps a previously applied effect alive, for example after Explorer restarts.</summary>
    void Resume();
}

/// <summary>Tells the shell that settings or pointer behaviour changed.</summary>
public interface IShellNotifier
{
    void SettingsChanged();

    void ApplyMouseSettings(int speed, int threshold1, int threshold2);
}

public interface IShellService
{
    bool IsAdministrator { get; }

    void Open(string target);

    /// <summary>Opens the folder of a file with the file marked.</summary>
    void ShowInFolder(string path);

    /// <summary>Restarts Lumenox elevated. Returns false when the user declines the UAC prompt.</summary>
    bool RestartAsAdministrator();

    void RequestExit();

    /// <exception cref="ExternalException">Another program holds the clipboard.</exception>
    void CopyText(string text);

    bool SaveTextFile(string suggestedName, string content);

    Task FlushDnsAsync(CancellationToken cancellationToken = default);
}

public interface IMemoryService
{
    Task<MemoryReliefResult> RelieveAsync(CancellationToken cancellationToken = default);
}

public sealed record MemoryReliefResult(long AvailableMemoryIncrease, int TrimmedProcesses, bool StandbyListPurged);

public interface IRecycleBin
{
    (long ItemCount, long SizeBytes) Query();

    bool Empty();
}

public interface IProcessService
{
    Task<IReadOnlyList<ProcessGroup>> SampleAsync(CancellationToken cancellationToken = default);

    /// <summary>Ends the given processes and returns how many actually ended.</summary>
    Task<int> EndAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default);

    /// <summary>Asks the programs to close, so they can ask about unsaved work. Returns how many have a window to close.</summary>
    Task<int> CloseAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default);

    /// <summary>Lets other programs go first, or takes that back. Lasts until the program is closed.</summary>
    Task<int> SlowDownAsync(IReadOnlyList<int> processIds, bool slow, CancellationToken cancellationToken = default);
}

/// <param name="InSession">Whether any of the processes belongs to the signed-in user; only those can be ended.</param>
public sealed record ProcessGroup(string Name, IReadOnlyList<int> ProcessIds, long MemoryBytes, double CpuPercent,
    bool InSession = true)
{
    /// <summary>The file it was started from, when Windows tells.</summary>
    public string? Path { get; init; }

    /// <summary>What its maker calls it.</summary>
    public string? Title { get; init; }

    public string? Maker { get; init; }

    public ProcessKind Kind { get; init; } = ProcessKind.App;

    public double GpuPercent { get; init; }

    /// <summary>Everything it reads and writes: files for the most part, but also the network.</summary>
    public double TransferPerSecond { get; init; }

    /// <summary>The user gave it less processor time here.</summary>
    public bool IsSlowed { get; init; }
}

public enum ProcessKind
{
    /// <summary>Has a window the user can see.</summary>
    App,
    Background,
    Windows
}

public interface ISensorControlService
{
    IReadOnlyList<FanChannel> GetFanChannels();

    void SetFanSpeed(string channelId, int percent);

    void ResetFan(string channelId);

    void ResetAllFans();

    /// <summary>True when the kernel driver LibreHardwareMonitor needs for low-level sensors is present.</summary>
    bool IsSensorDriverInstalled { get; }
}

public sealed record FanChannel(string Id, string Name, string HardwareName, double? CurrentPercent, int MinimumPercent, int MaximumPercent, bool IsManual);

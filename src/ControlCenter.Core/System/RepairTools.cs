namespace ControlCenter.Core.SystemTools;

public enum RepairGroup
{
    Windows,
    Devices,
    Disk,
    Games
}

/// <summary>One thing that can be repaired. What it does is written in the code of the service, never passed on from here.</summary>
/// <param name="RequiresAdministrator">Done by the elevated helper, so Windows asks first.</param>
public sealed record RepairTool(string Id, RepairGroup Group, string Icon, bool RequiresAdministrator)
{
    /// <summary>Left out of the simple view.</summary>
    public bool IsExpert { get; init; }
}

public static class RepairTools
{
    public const string SystemFiles = "system-files";
    public const string Network = "network";
    public const string WindowsUpdate = "windows-update";
    public const string Store = "store";
    public const string Search = "search";
    public const string Taskbar = "taskbar";
    public const string Icons = "icons";
    public const string Clock = "clock";
    public const string Audio = "audio";
    public const string Bluetooth = "bluetooth";
    public const string PrintQueue = "print-queue";
    public const string Display = "display";
    public const string DiskScan = "disk-scan";
    public const string MemoryTest = "memory-test";
    public const string Runtime = "runtime";
    public const string Xbox = "xbox";

    public static IReadOnlyList<RepairTool> All { get; } =
    [
        new(SystemFiles, RepairGroup.Windows, "Wrench24", true),
        new(WindowsUpdate, RepairGroup.Windows, "ArrowSync24", true),
        new(Taskbar, RepairGroup.Windows, "Desktop24", false),
        new(Icons, RepairGroup.Windows, "Image24", false),
        new(Search, RepairGroup.Windows, "Search24", true),
        new(Store, RepairGroup.Windows, "StoreMicrosoft24", false),
        new(Clock, RepairGroup.Windows, "Clock24", true),
        new(Network, RepairGroup.Windows, "Router24", true) { IsExpert = true },
        new(Audio, RepairGroup.Devices, "Speaker224", true),
        new(Bluetooth, RepairGroup.Devices, "Bluetooth24", true),
        new(PrintQueue, RepairGroup.Devices, "Print24", true),
        new(Display, RepairGroup.Devices, "Desktop24", false),
        new(DiskScan, RepairGroup.Disk, "HardDrive24", true),
        new(MemoryTest, RepairGroup.Disk, "Ram20", false) { IsExpert = true },
        new(Runtime, RepairGroup.Games, "PuzzlePiece24", true),
        new(Xbox, RepairGroup.Games, "XboxController24", true)
    ];

    /// <summary>What the elevated helper does when it is given the id. The others have a request of their own or need no permission.</summary>
    public static bool IsHelperTool(string id) => id is WindowsUpdate or Search or Clock or Audio or Bluetooth or PrintQueue or DiskScan or Xbox;
}

/// <summary>Written by the elevated helper while it looks over the drive, read by the window.</summary>
/// <param name="Code">What chkdsk answered: 0 means that it found nothing.</param>
public sealed record DiskScanStatus(int ProcessId, DateTimeOffset StartedAt, int Percent, DateTimeOffset? FinishedAt = null, int? Code = null);

/// <summary>What is looked at. Nothing is changed by any of it.</summary>
public enum SystemCheck
{
    Internet,
    Clock,
    Audio,
    PrintQueue,
    HardwareErrors,
    GraphicsResets,
    Devices,
    Services,
    MemoryExhausted,
    DiskHealth,
    DiskErrors,
    DiskSpace
}

public enum FindingState
{
    /// <summary>It could not be found out. Never shown as fine.</summary>
    Unknown,
    Fine,
    Problem
}

/// <param name="Detail">A name or a number that belongs to it, such as the device with the trouble.</param>
public sealed record CheckFinding(SystemCheck Check, FindingState State, string Detail = "");

public interface ISystemChecker
{
    Task<CheckFinding> RunAsync(SystemCheck check, CancellationToken cancellationToken = default);
}

public static class SystemChecks
{
    /// <summary>How far back Windows' own log is read.</summary>
    public const int Days = 30;

    /// <summary>Less free space than this on the Windows drive makes updates fail and everything slow.</summary>
    public const double LeastFreePercent = 10;

    /// <summary>The tool that helps with a finding, or null when there is none for it here.</summary>
    public static string? ToolFor(SystemCheck check) => check switch
    {
        SystemCheck.Clock => RepairTools.Clock,
        SystemCheck.Audio => RepairTools.Audio,
        SystemCheck.PrintQueue => RepairTools.PrintQueue,
        SystemCheck.DiskErrors => RepairTools.DiskScan,
        SystemCheck.HardwareErrors => RepairTools.MemoryTest,
        SystemCheck.Services => RepairTools.WindowsUpdate,
        _ => null
    };

    /// <summary>The page that helps, for what no tool can do.</summary>
    public static string? PageFor(SystemCheck check) => check switch
    {
        SystemCheck.Internet => "Network",
        SystemCheck.DiskSpace => "Cleaner",
        SystemCheck.Devices or SystemCheck.DiskHealth or SystemCheck.GraphicsResets => "Computer",
        SystemCheck.MemoryExhausted => "Processes",
        _ => null
    };
}

namespace ControlCenter.Core.SystemTools;

/// <summary>A program the signed-in user has running, outside Windows itself.</summary>
/// <param name="Name">The process name.</param>
/// <param name="Title">What the program calls itself.</param>
/// <param name="HasWindow">Without a window it cannot be asked to close, only ended.</param>
public sealed record OpenProgram(string Name, string Title, string Path, IReadOnlyList<int> ProcessIds, long MemoryBytes, bool HasWindow);

public enum CloseOutcome
{
    Closed,

    /// <summary>The window is gone but the program stays in the notification area.</summary>
    InBackground,

    /// <summary>The window is still there, usually because the program asks whether to save.</summary>
    StillOpen,

    /// <summary>Windows did not allow it.</summary>
    Refused
}

public interface IProgramService
{
    Task<IReadOnlyList<OpenProgram>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>Asks programs with a window to close, as their X button does, and ends the others.</summary>
    Task<IReadOnlyDictionary<OpenProgram, CloseOutcome>> CloseAsync(
        IReadOnlyList<OpenProgram> programs, CancellationToken cancellationToken = default);
}

public static class ProtectedProcesses
{
    /// <summary>Ending these takes Windows, sign-in or security down with them.</summary>
    private static readonly HashSet<string> System = new(StringComparer.OrdinalIgnoreCase)
    {
        "System", "Idle", "Registry", "Secure System", "Memory Compression", "smss", "csrss", "wininit", "winlogon",
        "services", "lsass", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "ctfmon", "MsMpEng", "NisSrv",
        "SecurityHealthService", "SecurityHealthSystray", "Lumenox"
    };

    /// <summary>Mostly helpers of sound, graphics and input drivers. Closing them saves little and breaks hotkeys, overlays or sound.</summary>
    private static readonly HashSet<string> Drivers = new(StringComparer.OrdinalIgnoreCase)
    {
        "nvcontainer", "NVDisplay.Container", "nvsphelper64", "NVIDIA Overlay", "RadeonSoftware", "AMDRSServ", "AMDRSSrcExt", "cncmd", "atieclxx",
        "igfxEM", "igfxEMN", "IntelGraphicsSoftware", "RtkAudUService64", "RtkNGUI64", "RAVCpl64", "WavesSvc64", "NahimicSvc64",
        "SynTPEnh", "ETDCtrl", "lghub_agent", "Razer Synapse Service Process",
        // Draws the inside of other programs, which would go blank.
        "msedgewebview2"
    };

    public static bool Contains(string name) => System.Contains(name);

    /// <summary>Whether a program may be suggested for closing before a game.</summary>
    public static bool MaySuggest(string name) => !System.Contains(name) && !Drivers.Contains(name);
}

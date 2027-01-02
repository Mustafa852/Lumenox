using ControlCenter.Core.Feedback;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Settings;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;
using ControlCenter.Core.Updates;

namespace ControlCenter.Presentation;

/// <summary>Theme and window state live in the desktop project.</summary>
public interface IAppearanceHost
{
    void Apply(string theme, string accent);

    /// <summary>What is on screen now, also when the theme follows Windows.</summary>
    bool IsDark { get; }

    /// <summary>One of <see cref="Core.Settings.AnimationModes"/>.</summary>
    void SetAnimations(string mode);

    /// <summary>Animations are switched off in Windows.</summary>
    bool IsWindowsStill { get; }

    /// <summary>Windows is in high contrast, where its own colours count and ours do not.</summary>
    bool IsHighContrast { get; }

    bool IsWindowHidden { get; }
}

/// <summary>Everything the pages need. The desktop project builds it once at start-up.</summary>
public sealed class AppServices
{
    public required Localizer Text { get; init; }
    public required SettingsStore Settings { get; init; }
    public required IHardwareMonitorService Hardware { get; init; }
    public required ISensorControlService Fans { get; init; }
    public required IDisplayControlService Displays { get; init; }
    public required IProcessService Processes { get; init; }
    public required IMemoryService Memory { get; init; }
    public required IPowerPlanService Power { get; init; }
    public required IShellService Shell { get; init; }
    public required IAppearanceHost Appearance { get; init; }
    public required TweakEngine Tweaks { get; init; }
    public required StartupManager Startup { get; init; }
    public required AutostartSetting Autostart { get; init; }
    public required CleanupService Cleanup { get; init; }
    public required NetworkMonitor Network { get; init; }
    public required INetworkProbe Probe { get; init; }
    public required SystemInformation System { get; init; }
    public required UpdateManager Updates { get; init; }
    public required IUsageServer Usage { get; init; }
    public required IFeedbackServer Feedback { get; init; }
    public required IComputerInspector Computer { get; init; }
    public required OnlineChecker Online { get; init; }
    public required IProgramService Programs { get; init; }
    public required Measurer Measurer { get; init; }
    public required IRepairService Repair { get; init; }
    public required ISystemChecker Checker { get; init; }
    public required ISoftwareInstaller Installer { get; init; }
    public required ICrashReader Crashes { get; init; }
    public required GameSettingsFolder GameSettings { get; init; }
    public required GameScreen GameScreen { get; init; }
    public required SwitchLog Switches { get; init; }
    public required HeatLog Heat { get; init; }

    /// <summary>Null when Windows does not say. It only changes with a restart, so it is read once.</summary>
    public GpuScheduling? Scheduling { get; init; }
    public required string DataDirectory { get; init; }
}

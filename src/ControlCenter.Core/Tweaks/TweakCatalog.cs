using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.Tweaks;

/// <summary>
/// Every customization Lumenox offers. Values belong to the current user unless the definition says
/// <see cref="TweakDefinition.RequiresAdministrator"/>; the elevated helper accepts nothing else.
/// </summary>
public static class TweakCatalog
{
    public const string AcrylicId = "taskbar-acrylic";
    public const string SearchId = "taskbar-search";
    public const string ContextMenuId = "classic-context-menu";
    public const string ExplorerId = "explorer-visibility";
    public const string GameModeId = "game-mode";
    public const string PowerPlanId = "power-plan";
    public const string GpuSchedulingId = "gpu-scheduling";
    public const string CrashRecordsId = "crash-records-on";

    private const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string Search = @"Software\Microsoft\Windows\CurrentVersion\Search";
    private const string Content = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string GameBar = @"Software\Microsoft\GameBar";
    private const string ClassicMenu = @"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32";
    private const string Mouse = @"Control Panel\Mouse";
    private const string Policies = @"SOFTWARE\Policies\Microsoft\Windows\";
    private const int Windows11 = 22000;
    private const int Windows11Version24H2 = 26100;

    public static IReadOnlyList<TweakDefinition> All { get; } =
    [
        new("dark-mode", TweakCategory.Appearance, "WeatherMoon24",
        [
            Number(Personalize, "AppsUseLightTheme", 0, 1),
            Number(Personalize, "SystemUsesLightTheme", 0, 1)
        ]),
        new("transparency-off", TweakCategory.Appearance, "SquareHint24",
        [
            Number(Personalize, "EnableTransparency", 0, 1)
        ]),
        new(AcrylicId, TweakCategory.Taskbar, "Color24",
        [
            // Changed by the taskbar effect itself; listed so they are backed up with it.
            Number(Personalize, "EnableTransparency", 1, 1),
            Number(Personalize, "ColorPrevalence", 0, 0)
        ]) { Kind = TweakKind.TaskbarEffect, MinimumBuild = 18362 },
        new(SearchId, TweakCategory.Taskbar, "Search24",
        [
            new(Search, "SearchboxTaskbarMode", RegistryData.DWord(0), RegistryData.DWord(2))
        ]),
        new("taskbar-align-left", TweakCategory.Taskbar, "AlignLeft24",
        [
            Number(Advanced, "TaskbarAl", 0, 1)
        ]) { MinimumBuild = Windows11 },
        new("taskbar-hide-taskview", TweakCategory.Taskbar, "Square24",
        [
            Number(Advanced, "ShowTaskViewButton", 0, 1)
        ]),
        new("taskbar-seconds", TweakCategory.Taskbar, "Clock24",
        [
            new(Advanced, "ShowSecondsInSystemClock", RegistryData.DWord(1), null)
        ]),
        new("taskbar-end-task", TweakCategory.Taskbar, "Dismiss24",
        [
            new(Advanced + @"\TaskbarDeveloperSettings", "TaskbarEndTask", RegistryData.DWord(1), null)
        ]) { MinimumBuild = 22631 },
        new("widgets-off", TweakCategory.Taskbar, "Board24",
        [
            // The value the Settings app uses is locked by Windows; this is the documented policy.
            new(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", RegistryData.DWord(0), null)
        ]) { RequiresAdministrator = true, NeedsSignOut = true, MinimumBuild = Windows11 },
        new("copilot-button-off", TweakCategory.Taskbar, "Bot24",
        [
            Number(Advanced, "ShowCopilotButton", 0, 1)
            // From 24H2 on Copilot is an ordinary app without this button.
        ]) { MinimumBuild = 22621, MaximumBuild = Windows11Version24H2 - 1 },
        new(ContextMenuId, TweakCategory.Explorer, "AppsListDetail24",
        [
            new(ClassicMenu, string.Empty, RegistryData.Text(string.Empty), null)
        ]) { MinimumBuild = Windows11, NeedsSignOut = true },
        new(ExplorerId, TweakCategory.Explorer, "Folder24",
        [
            Number(Advanced, "HideFileExt", 0, 1),
            Number(Advanced, "Hidden", 1, 2)
        ]),
        new("explorer-this-pc", TweakCategory.Explorer, "Desktop24",
        [
            new(Advanced, "LaunchTo", RegistryData.DWord(1), null)
        ]),
        new("explorer-compact", TweakCategory.Explorer, "TextBulletList24",
        [
            Number(Advanced, "UseCompactMode", 1, 0)
        ]) { MinimumBuild = Windows11 },
        new("snap-flyout-off", TweakCategory.Explorer, "Grid24",
        [
            Number(Advanced, "EnableSnapAssistFlyout", 0, 1)
        ]) { IsExpert = true, MinimumBuild = Windows11 },
        new("privacy-ad-id", TweakCategory.Privacy, "ShieldCheckmark24",
        [
            Number(@"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0, 1)
        ]) { NotifiesShell = false },
        new("privacy-suggestions", TweakCategory.Privacy, "Lightbulb24",
        [
            Number(Content, "SubscribedContent-338388Enabled", 0, 1),
            Number(Content, "SubscribedContent-338389Enabled", 0, 1),
            Number(Content, "SystemPaneSuggestionsEnabled", 0, 1),
            Number(Content, "SilentInstalledAppsEnabled", 0, 1)
        ]),
        new("privacy-tailored", TweakCategory.Privacy, "Person24",
        [
            Number(@"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0, 1)
        ]) { NotifiesShell = false },
        new("privacy-web-search", TweakCategory.Privacy, "Globe24",
        [
            new(Search, "BingSearchEnabled", RegistryData.DWord(0), null)
        ]) { NeedsSignOut = true },
        new("telemetry-minimum", TweakCategory.Privacy, "DataTrending24",
        [
            // 0 is honoured only by Enterprise and Education; there it is already less than this.
            new(Policies + "DataCollection", "AllowTelemetry", RegistryData.DWord(1), null) { Stricter = RegistryData.DWord(0) }
        ]) { RequiresAdministrator = true, NotifiesShell = false },
        new("activity-history-off", TweakCategory.Privacy, "ClipboardTextLtr24",
        [
            new(Policies + "System", "PublishUserActivities", RegistryData.DWord(0), null),
            new(Policies + "System", "UploadUserActivities", RegistryData.DWord(0), null)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false },
        new("recall-off", TweakCategory.Privacy, "CameraOff24",
        [
            new(Policies + "WindowsAI", "DisableAIDataAnalysis", RegistryData.DWord(1), null)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false, MinimumBuild = Windows11Version24H2, Risk = TweakRisk.Medium, DeletesData = true },
        new(GameModeId, TweakCategory.Gaming, "Games24",
        [
            // Game Mode is on by default, so a missing value means it is already active.
            new(GameBar, "AllowAutoGameMode", RegistryData.DWord(1), null, AbsentMeansActive: true),
            new(GameBar, "AutoGameModeEnabled", RegistryData.DWord(1), null, AbsentMeansActive: true)
        ]) { NotifiesShell = false },
        new("game-dvr-off", TweakCategory.Gaming, "Video24",
        [
            Number(@"System\GameConfigStore", "GameDVR_Enabled", 0, 1),
            Number(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0, 1)
        ]) { NotifiesShell = false },
        new(GpuSchedulingId, TweakCategory.Gaming, "DeveloperBoard24",
        [
            Number(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2, 1)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false, NeedsRestart = true, MinimumBuild = 19041, Risk = TweakRisk.Medium },
        new("power-throttling-off", TweakCategory.Gaming, "TopSpeed24",
        [
            new(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", RegistryData.DWord(1), null)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false, NeedsRestart = true, MinimumBuild = 16299, Risk = TweakRisk.Medium },
        new("mouse-precision-off", TweakCategory.Input, "CursorClick24",
        [
            Text(Mouse, "MouseSpeed", "0", "1"),
            Text(Mouse, "MouseThreshold1", "0", "6"),
            Text(Mouse, "MouseThreshold2", "0", "10")
        ]) { UpdatesMouse = true, NotifiesShell = false },
        new("sticky-keys-prompt-off", TweakCategory.Input, "Keyboard24",
        [
            Text(@"Control Panel\Accessibility\StickyKeys", "Flags", "506", "510")
        ]) { NeedsSignOut = true, NotifiesShell = false },
        new("fast-menus", TweakCategory.Input, "Flash24",
        [
            Text(@"Control Panel\Desktop", "MenuShowDelay", "50", "400")
        ]) { NeedsSignOut = true, NotifiesShell = false },
        new("fast-startup-off", TweakCategory.System, "Power24",
        [
            Number(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0, 1)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false },
        // The service that writes crashes down. Some "optimizers" switch it off; 3 starts it only when something crashes.
        new(CrashRecordsId, TweakCategory.System, "Bug24",
        [
            Number(@"SYSTEM\CurrentControlSet\Services\WerSvc", "Start", 3, 3)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false, NeedsRestart = true },
        new("background-apps-off", TweakCategory.System, "AppsList24",
        [
            new(Policies + "AppPrivacy", "LetAppsRunInBackground", RegistryData.DWord(2), null)
        ]) { IsExpert = true, RequiresAdministrator = true, NotifiesShell = false, NeedsSignOut = true, MinimumBuild = 16299, Risk = TweakRisk.Medium }
    ];

    public static TweakDefinition? Find(string id) =>
        All.FirstOrDefault(tweak => tweak.Id.Equals(id, StringComparison.OrdinalIgnoreCase));

    private static RegistryChange Number(string key, string name, int value, int windowsDefault) =>
        new(key, name, RegistryData.DWord(value), RegistryData.DWord(windowsDefault));

    private static RegistryChange Text(string key, string name, string value, string windowsDefault) =>
        new(key, name, RegistryData.Text(value), RegistryData.Text(windowsDefault));
}

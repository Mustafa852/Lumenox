namespace ControlCenter.Core.SystemTools;

/// <summary>Says in a few plain words what common programs are for. Others are not guessed at.</summary>
public static class KnownPrograms
{
    private static readonly Dictionary<string, string> Kinds = Build(new()
    {
        ["Browser"] = ["chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore"],
        ["WebParts"] = ["msedgewebview2", "CefSharp.BrowserSubprocess"],
        ["Chat"] = ["Discord", "DiscordCanary", "WhatsApp", "WhatsApp.Root", "Telegram", "ms-teams", "Teams", "Slack", "Zoom", "Skype", "ts3client_win64", "Signal"],
        ["Store"] = ["steam", "steamwebhelper", "EpicGamesLauncher", "EpicWebHelper", "upc", "UbisoftConnect", "EADesktop", "EABackgroundService", "Battle.net", "GalaxyClient", "RiotClientServices", "RiotClientUx", "XboxPcApp", "Playnite.DesktopApp", "RobloxPlayerLauncher"],
        ["Music"] = ["Spotify", "AppleMusic", "iTunes", "vlc", "Music.UI", "Deezer", "foobar2000"],
        ["Sync"] = ["OneDrive", "GoogleDriveFS", "Dropbox", "iCloudServices", "iCloudDrive", "MEGAsync"],
        ["Recorder"] = ["obs64", "obs32", "Streamlabs OBS", "Medal", "Overwolf", "ShareX", "GameBar", "GameBarFTServer"],
        ["Developer"] = ["devenv", "Code", "rider64", "idea64", "pycharm64", "studio64", "ServiceHub.Host.dotnet.x64", "MSBuild", "VBCSCompiler", "dotnet", "node", "python", "docker", "com.docker.backend", "vmmem", "vmmemWSL", "GitHubDesktop", "Cursor", "claude"],
        ["Engine"] = ["Unity", "Unity Hub", "UnrealEditor", "godot", "blender"],
        ["Driver"] = ["nvcontainer", "NVDisplay.Container", "NVIDIA Overlay", "nvsphelper64", "NVIDIA App", "RadeonSoftware", "AMDRSServ", "atieclxx", "igfxEM", "RtkAudUService64", "NahimicSvc64", "NahimicService", "WavesSvc64"],
        ["Devices"] = ["lghub", "lghub_agent", "lghub_updater", "Razer Synapse 3", "RazerCentralService", "iCUE", "SteelSeriesGG", "ArmouryCrate", "LightingService", "MSI.CentralServer", "SignalRgb"],
        ["Shell"] = ["explorer", "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "TextInputHost", "ShellHost", "Widgets", "WidgetService", "sihost", "taskhostw", "ctfmon", "RuntimeBroker", "ApplicationFrameHost", "SystemSettings", "LockApp", "PhoneExperienceHost", "CrossDeviceService"],
        ["Security"] = ["MsMpEng", "NisSrv", "MpDefenderCoreService", "SecurityHealthService", "SecurityHealthSystray", "smartscreen"],
        ["Service"] = ["svchost", "services", "WmiPrvSE", "dllhost", "conhost", "spoolsv", "dasHost", "unsecapp", "WUDFHost", "backgroundTaskHost", "OfficeClickToRun"],
        ["Core"] = ["csrss", "wininit", "winlogon", "lsass", "smss", "fontdrvhost", "LsaIso", "Registry", "Secure System"],
        ["Drawing"] = ["dwm"],
        ["Sound"] = ["audiodg"],
        ["Search"] = ["SearchIndexer", "SearchProtocolHost", "SearchFilterHost"],
        ["Update"] = ["TiWorker", "TrustedInstaller", "MoUsoCoreWorker", "UsoClient", "wuauclt", "CompatTelRunner"],
        ["Compressed"] = ["Memory Compression"],
        ["Remote"] = ["AnyDesk", "TeamViewer", "TeamViewer_Service", "RustDesk", "parsecd"],
        ["Office"] = ["WINWORD", "EXCEL", "POWERPNT", "OUTLOOK", "olk", "ONENOTE", "soffice.bin", "Acrobat"],
        ["Self"] = ["Lumenox"]
    });

    /// <summary>Every kind there is a sentence for.</summary>
    public static IEnumerable<string> AllKinds => Kinds.Values.Distinct();

    /// <summary>What kind of program it is, or null when it is not known.</summary>
    public static string? KindOf(string processName) => Kinds.GetValueOrDefault(processName);

    private static Dictionary<string, string> Build(Dictionary<string, string[]> kinds) => kinds
        .SelectMany(kind => kind.Value.Select(name => (name, kind.Key)))
        .ToDictionary(pair => pair.name, pair => pair.Key, StringComparer.OrdinalIgnoreCase);
}

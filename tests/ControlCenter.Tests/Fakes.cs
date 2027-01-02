using System.Runtime.InteropServices;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.Models;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;
using ControlCenter.Core.Updates;

namespace ControlCenter.Tests;

internal sealed class FakeRegistry : IRegistryStore
{
    private readonly Dictionary<string, Dictionary<string, RegistryData>> _keys = new(StringComparer.OrdinalIgnoreCase);

    private static string Path(RegistryRoot root, string key) => root + "\\" + key;

    public bool KeyExists(RegistryRoot root, string keyPath) => _keys.ContainsKey(Path(root, keyPath));

    public RegistryData? Read(RegistryRoot root, string keyPath, string valueName) =>
        _keys.TryGetValue(Path(root, keyPath), out var values) && values.TryGetValue(valueName, out var data) ? data : null;

    public IReadOnlyList<string> ValueNames(RegistryRoot root, string keyPath) =>
        _keys.TryGetValue(Path(root, keyPath), out var values) ? values.Keys.ToArray() : [];

    /// <summary>Lets this many writes through and then fails, like a value Windows protects.</summary>
    public int? WritesBeforeFailure { get; set; }

    /// <summary>A key Windows lets nobody write to, not even to delete a value that is not there.</summary>
    public string? ProtectedKey { get; set; }

    /// <summary>Everything in it, to compare two moments.</summary>
    public string Dump() => string.Join('\n', _keys.OrderBy(key => key.Key, StringComparer.Ordinal).Select(key =>
        $"{key.Key}: {string.Join(", ", key.Value.OrderBy(value => value.Key, StringComparer.Ordinal).Select(value => $"{value.Key}={value.Value.Data}"))}"));

    private void Guard(string keyPath)
    {
        if (keyPath == ProtectedKey)
        {
            throw new UnauthorizedAccessException("protected key");
        }
    }

    public void Write(RegistryRoot root, string keyPath, string valueName, RegistryData data)
    {
        Guard(keyPath);
        if (WritesBeforeFailure is { } left)
        {
            if (left == 0)
            {
                WritesBeforeFailure = null;
                throw new UnauthorizedAccessException("protected value");
            }

            WritesBeforeFailure = left - 1;
        }

        if (!_keys.TryGetValue(Path(root, keyPath), out var values))
        {
            _keys[Path(root, keyPath)] = values = new Dictionary<string, RegistryData>(StringComparer.OrdinalIgnoreCase);
        }

        values[valueName] = data;
    }

    public void DeleteValue(RegistryRoot root, string keyPath, string valueName)
    {
        Guard(keyPath);
        if (_keys.TryGetValue(Path(root, keyPath), out var values))
        {
            values.Remove(valueName);
        }
    }

    public void DeleteKeyTree(RegistryRoot root, string keyPath) => _keys.Remove(Path(root, keyPath));

    public int? Number(string keyPath, string valueName) =>
        Read(RegistryRoot.CurrentUser, keyPath, valueName)?.Data as int?;
}

/// <summary>Runs the helper's own code without the permission prompt. Requests pass through their text form.</summary>
internal sealed class FakeMachine(FakeRegistry registry) : IMachineTweaks
{
    private string _stored = "{}";

    public MachineResult? Answer { get; set; }
    public int RestorePoints { get; private set; }

    /// <summary>What Windows was told to use, in order.</summary>
    public List<(bool IsIPv6, string Servers)> Dns { get; } = [];

    /// <summary>How often Windows would have asked for permission.</summary>
    public int Prompts { get; private set; }

    public BackupDocument Read() => JsonSerializer.Deserialize<BackupDocument>(_stored)!;

    public Task<MachineResult> RunAsync(MachineRequest request, CancellationToken cancellationToken = default)
    {
        Prompts++;
        if (Answer is { } answer)
        {
            return Task.FromResult(answer);
        }

        var journal = new ChangeJournal(registry, RegistryRoot.LocalMachine, Read(), document => _stored = JsonSerializer.Serialize(document));
        try
        {
            return Task.FromResult(MachineTweakHost.Run(MachineRequest.Parse(request.ToArguments())!, journal, () =>
            {
                RestorePoints++;
                return true;
            }, (_, isIPv6, servers) => Dns.Add((isIPv6, servers))));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
        {
            // All the window ever sees of it is the exit code.
            return Task.FromResult(exception is UnauthorizedAccessException ? MachineResult.Blocked : MachineResult.Failed);
        }
    }
}

internal sealed class FakeTaskbar : ITaskbarEffectService
{
    public bool IsSupported { get; set; } = true;
    public bool IsActive { get; private set; }
    public int Restores { get; private set; }

    public TaskbarSnapshot Capture() => new(
        new Dictionary<string, AccentPolicyBackup> { ["Shell_TrayWnd"] = new(0, 0, 0, 0) },
        new Dictionary<string, int>());

    public void Apply() => IsActive = true;

    public void Restore(TaskbarSnapshot snapshot)
    {
        IsActive = false;
        Restores++;
    }

    public void Resume() => IsActive = true;
}

internal sealed class FakePower : IPowerPlanService
{
    public string Active { get; private set; } = "balanced";
    public List<string> Deleted { get; } = new();

    public Task<IReadOnlyList<PowerPlan>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<PowerPlan>>(
        [
            new PowerPlan("balanced", "Balanced", Active == "balanced"),
            new PowerPlan("fast", "High performance", Active == "fast"),
            new PowerPlan("third", "Made by another program", Active == "third")
        ]);

    public Task ActivateAsync(string planId, CancellationToken cancellationToken = default)
    {
        Active = planId;
        return Task.CompletedTask;
    }

    public Task<PowerPlanActivation> ActivateWellKnownAsync(WellKnownPowerPlan plan, CancellationToken cancellationToken = default)
    {
        var previous = Active;
        Active = "created";
        return Task.FromResult(new PowerPlanActivation(previous, "created", "created"));
    }

    public Task DeleteAsync(string planId, CancellationToken cancellationToken = default)
    {
        Deleted.Add(planId);
        return Task.CompletedTask;
    }
}

internal sealed class FakeNotifier : IShellNotifier
{
    public int Settings { get; private set; }
    public (int, int, int)? Mouse { get; private set; }

    public void SettingsChanged() => Settings++;

    public void ApplyMouseSettings(int speed, int threshold1, int threshold2) => Mouse = (speed, threshold1, threshold2);
}

internal sealed class FakeRecycleBin : IRecycleBin
{
    public bool Emptied { get; private set; }

    public (long ItemCount, long SizeBytes) Query() => Emptied ? (0, 0) : (2, 500);

    public bool Empty() => Emptied = true;
}

/// <summary>Answers the GitHub API and asset downloads from memory.</summary>
internal sealed class FakeGitHub : HttpMessageHandler
{
    private const string Download = "https://github.com/Mustafa852/Lumenox/releases/download/";

    public string Tag { get; set; } = "v2.1.0";
    public byte[] Package { get; set; } = Encoding.UTF8.GetBytes("package-bytes");
    public string? Checksum { get; set; }
    public bool Offline { get; set; }
    public HttpStatusCode ApiStatus { get; set; } = HttpStatusCode.OK;
    public string? ExtraAssetUrl { get; set; }
    public bool HasNoAssets { get; set; }
    public int PackageDownloads { get; private set; }

    public GitHubReleaseClient Client() => new(new HttpClient(this), "Mustafa852", "Lumenox");

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Offline)
        {
            throw new HttpRequestException("offline");
        }

        var url = request.RequestUri!.ToString();
        if (url.StartsWith("https://api.github.com/", StringComparison.Ordinal))
        {
            var assets = new[] { ReleaseAssets.Installer, ReleaseAssets.Portable, ReleaseAssets.Checksums }
                .Select(name => new Dictionary<string, string> { ["name"] = name, ["browser_download_url"] = Download + Tag + "/" + name })
                .ToList();
            if (HasNoAssets)
            {
                assets.Clear();
            }

            if (ExtraAssetUrl is not null)
            {
                assets.Add(new Dictionary<string, string> { ["name"] = "evil.exe", ["browser_download_url"] = ExtraAssetUrl });
            }

            var json = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["tag_name"] = Tag,
                ["body"] = "## Notes\n- **Faster**",
                ["html_url"] = "https://github.com/Mustafa852/Lumenox/releases/tag/" + Tag,
                ["assets"] = assets
            });
            return Reply(ApiStatus, new StringContent(json));
        }

        if (url.EndsWith(ReleaseAssets.Checksums, StringComparison.Ordinal))
        {
            var hash = Checksum ?? Convert.ToHexString(SHA256.HashData(Package)).ToLowerInvariant();
            return Reply(HttpStatusCode.OK,
                new StringContent($"{hash}  {ReleaseAssets.Installer}\n{hash}  {ReleaseAssets.Portable}\n"));
        }

        PackageDownloads++;
        return Reply(HttpStatusCode.OK, new ByteArrayContent(Package));
    }

    private static Task<HttpResponseMessage> Reply(HttpStatusCode status, HttpContent content) =>
        Task.FromResult(new HttpResponseMessage(status) { Content = content });
}

internal sealed class FakeHardware : IHardwareMonitorService
{
    public double CpuTemperature { get; set; } = 55;

    public Task<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new HardwareSnapshot(DateTimeOffset.UtcNow,
        [
            new SensorReading("Test CPU", "CPU Package", "Temperature", CpuTemperature, "°C") { HardwareType = "Cpu" },
            new SensorReading("Test CPU", "CPU Total", "Load", 20, "%") { HardwareType = "Cpu" },
            new SensorReading("Test GPU", "GPU Core", "Load", 35, "%") { HardwareType = "GpuNvidia" }
        ])
        {
            ProcessorName = "Test CPU",
            GpuName = "Test GPU",
            CpuUsagePercent = 20,
            MemoryUsedBytes = 8L << 30,
            MemoryTotalBytes = 16L << 30,
            Drives = [new DriveUsage("C:\\", 400L << 30, 500L << 30)]
        });
}

internal sealed class FakeFans : ISensorControlService
{
    public List<(string Id, int Percent)> Commands { get; } = new();
    public int Resets { get; private set; }

    public IReadOnlyList<FanChannel> GetFanChannels() => [new FanChannel("fan1", "Fan #1", "Board", 20, 0, 100, false)];

    public void SetFanSpeed(string channelId, int percent) => Commands.Add((channelId, percent));

    public void ResetFan(string channelId) => Resets++;

    public void ResetAllFans() => Resets++;

    public bool IsSensorDriverInstalled => false;
}

internal sealed class FakeDisplays : IDisplayControlService
{
    public List<(string Id, int Value)> Brightness { get; } = new();
    public Exception? Failure { get; set; }
    public double RefreshRate { get; set; } = 60;

    public Task<IReadOnlyList<DisplayDescriptor>> DiscoverAsync(CancellationToken cancellationToken = default) =>
        Failure is { } failure ? Task.FromException<IReadOnlyList<DisplayDescriptor>>(failure) : Task.FromResult<IReadOnlyList<DisplayDescriptor>>(
        [
            Display("one", "Left"),
            Display("two", "Right")
        ]);

    private DisplayDescriptor Display(string id, string name) =>
        new(id, name, true, true, 50, 40, 2560, 1440, RefreshRate, true, false)
        {
            ConnectionType = "DisplayPort",
            SupportsBrightness = true,
            MinimumBrightness = 0,
            MaximumBrightness = 100,
            SupportsContrast = true,
            MinimumContrast = 0,
            MaximumContrast = 100,
            MaximumRefreshRateHz = 144,
            SupportedRefreshRatesHz = [60, 144],
            Features =
            [
                new MonitorFeature(0x60, 0x0F, 0, [0x0F, 0x11]),
                new MonitorFeature(0x14, 0x05, 0, [0x01, 0x05]),
                new MonitorFeature(0x62, 30, 100, [])
            ]
        };

    public Task SetBrightnessAsync(string deviceId, int value, CancellationToken cancellationToken = default)
    {
        Brightness.Add((deviceId, value));
        return Task.CompletedTask;
    }

    public Task SetFeatureAsync(string deviceId, byte featureCode, int value, CancellationToken cancellationToken = default) => Task.CompletedTask;

    public List<(int Value, bool Permanent)> RefreshRates { get; } = new();
    public List<bool> Hdr { get; } = new();

    public Task SetRefreshRateAsync(string deviceId, int value, bool permanent, CancellationToken cancellationToken = default)
    {
        RefreshRates.Add((value, permanent));
        return Task.CompletedTask;
    }

    public Task SetHdrEnabledAsync(string deviceId, bool enabled, CancellationToken cancellationToken = default)
    {
        Hdr.Add(enabled);
        return Task.CompletedTask;
    }
}

internal sealed class FakeProcesses : IProcessService
{
    public List<ProcessGroup> Groups { get; } =
    [
        new("browser", [10, 11], 900L << 20, 3),
        new("editor", [12], 300L << 20, 12),
        new("explorer", [13], 100L << 20, 0),
        new("backup-service", [14], 50L << 20, 0, InSession: false)
    ];

    public Task<IReadOnlyList<ProcessGroup>> SampleAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ProcessGroup>>(Groups.ToArray());

    public Task<int> EndAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(processIds.Count);

    public Task<int> CloseAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default) =>
        Task.FromResult(processIds.Count);

    public Task<int> SlowDownAsync(IReadOnlyList<int> processIds, bool slow, CancellationToken cancellationToken = default)
    {
        for (var i = 0; i < Groups.Count; i++)
        {
            if (Groups[i].ProcessIds.Intersect(processIds).Any())
            {
                Groups[i] = Groups[i] with { IsSlowed = slow };
            }
        }

        return Task.FromResult(processIds.Count);
    }
}

internal sealed class FakeProbe : INetworkProbe
{
    public const string Card = "{11111111-2222-3333-4444-555555555555}";
    public const string Modem = "192.168.1.1";
    public const string Internet = "1.1.1.1";
    private int _count;

    /// <summary>Every fifth packet to these places is lost.</summary>
    public HashSet<string> LostAt { get; } = [];

    public IReadOnlyList<AdapterInfo> Adapters() =>
        [new(Card, "Ethernet", "Test card", 1_000_000_000, "192.168.1.20", Modem, [Modem])];

    public IReadOnlyDictionary<int, int> Connections() => new Dictionary<int, int>();

    public WifiInfo? ReadWifi() => null;

    public Task<double?> PingAsync(string host, int station = 0, CancellationToken cancellationToken = default) =>
        Task.FromResult<double?>(station == 0 && LostAt.Contains(host) && ++_count % 5 == 0 ? null : 12);

    public Task<int?> FindProviderAsync(string towards, CancellationToken cancellationToken = default) => Task.FromResult<int?>(2);

    public Task<bool> IsReachableAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task<double?> MeasureDnsAsync(System.Net.IPAddress server, CancellationToken cancellationToken = default) =>
        Task.FromResult<double?>(server.ToString() == "9.9.9.9" ? 8 : 15);

    public Task<SpeedResult> MeasureSpeedAsync(IProgress<SpeedProgress>? progress, CancellationToken cancellationToken = default) =>
        Task.FromResult(new SpeedResult(1e8, 2e7, LinkQuality.From([20, 22]), 1 << 20));
}

internal sealed class FakeMemory : IMemoryService
{
    public int Calls { get; private set; }

    public Task<MemoryReliefResult> RelieveAsync(CancellationToken cancellationToken = default)
    {
        Calls++;
        return Task.FromResult(new MemoryReliefResult(256L << 20, 7, false));
    }
}

internal sealed class FakeUsageServer : ControlCenter.Core.Feedback.IUsageServer
{
    public bool Exists { get; set; } = true;

    public bool Fails { get; set; }

    public List<string> Sent { get; } = new();

    public Task SendAsync(string report, CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new HttpRequestException();
        }

        Sent.Add(report);
        return Task.CompletedTask;
    }
}

internal sealed class FakeShell : IShellService
{
    public bool IsAdministrator { get; set; } = true;
    public bool ExitRequested { get; private set; }
    public string? SavedText { get; private set; }

    public List<string> Opened { get; } = new();

    public void Open(string target) => Opened.Add(target);

    public void ShowInFolder(string path) => Opened.Add("folder:" + path);

    public bool RestartAsAdministrator() => false;

    public void RequestExit() => ExitRequested = true;

    public string? Copied { get; private set; }

    public bool ClipboardBusy { get; set; }

    public void CopyText(string text) => Copied = ClipboardBusy ? throw new ExternalException() : text;

    public bool SaveTextFile(string suggestedName, string content)
    {
        SavedText = content;
        return true;
    }

    public Task FlushDnsAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
}

internal sealed class FakePrograms : IProgramService
{
    public List<OpenProgram> Programs { get; } =
    [
        new("chat", "Chat", @"C:\Apps\chat.exe", [20, 21], 600L << 20, true),
        new("player", "Player", @"C:\Apps\player.exe", [22], 200L << 20, true),
        new("sync", "Sync", @"C:\Apps\sync.exe", [23], 90L << 20, false),
        new("tiny", "Tiny", @"C:\Apps\tiny.exe", [24], 2L << 20, false)
    ];

    public Dictionary<string, CloseOutcome> Outcomes { get; } = new();
    public List<string> Closed { get; } = new();

    public Task<IReadOnlyList<OpenProgram>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<OpenProgram>>(Programs.ToArray());

    public Task<IReadOnlyDictionary<OpenProgram, CloseOutcome>> CloseAsync(
        IReadOnlyList<OpenProgram> programs, CancellationToken cancellationToken = default)
    {
        Closed.AddRange(programs.Select(program => program.Name));
        return Task.FromResult<IReadOnlyDictionary<OpenProgram, CloseOutcome>>(
            programs.ToDictionary(program => program, program => Outcomes.GetValueOrDefault(program.Name)));
    }
}

internal sealed class FakeMeters : IMouseMeter, IStartupClock
{
    public double? Mouse { get; set; } = 1000;
    public StartupTimes Startup { get; set; } = new(13, 16.5, new DateTimeOffset(2027, 1, 1, 9, 0, 0, TimeSpan.Zero));
    public long Ping { get; set; } = 10;

    public Task<double?> MeasureAsync(TimeSpan duration, CancellationToken cancellationToken = default) => Task.FromResult(Mouse);

    public Task<StartupTimes> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Startup);

    public Task<PingResult> PingAsync(string host) => Task.FromResult(new PingResult(host, true, Ping));
}

internal sealed class FakeChecker : ISystemChecker
{
    public Dictionary<SystemCheck, CheckFinding> Findings { get; } = [];

    public Task<CheckFinding> RunAsync(SystemCheck check, CancellationToken cancellationToken = default) =>
        Task.FromResult(Findings.GetValueOrDefault(check) ?? new CheckFinding(check, FindingState.Fine));
}

internal sealed class FakeRepair : IRepairService
{
    public RepairStatus? Status { get; set; }
    public bool Running { get; set; }
    public MachineResult Answer { get; set; } = MachineResult.Done;
    public int Repairs { get; private set; }
    public int Resets { get; private set; }

    public RepairStatus? Read() => Status;

    public bool IsRunning(RepairStatus status) => Running;

    public Task<MachineResult> RepairAsync(CancellationToken cancellationToken = default)
    {
        Repairs++;
        return Task.FromResult(Answer);
    }

    public Task<MachineResult> ResetNetworkAsync(CancellationToken cancellationToken = default)
    {
        Resets++;
        return Task.FromResult(Answer);
    }

    public List<string> Tools { get; } = [];

    public DiskScanStatus? Scan { get; set; }

    public Task<MachineResult> RunAsync(string toolId, CancellationToken cancellationToken = default)
    {
        Tools.Add(toolId);
        return Task.FromResult(Answer);
    }

    public DiskScanStatus? ReadDiskScan() => Scan;

    public IReadOnlyList<AdapterNote> ReadNetwork() =>
        [new AdapterNote("Ethernet", ["192.168.1.50 / 255.255.255.0"], ["192.168.1.1"], ["9.9.9.9"], true, true)];
}

internal sealed class FakeCrashes : ICrashReader
{
    public CrashRecords Records { get; set; } = new([], [], []);

    public Task<CrashRecords> ReadAsync(TimeSpan period, CancellationToken cancellationToken = default) => Task.FromResult(Records);
}

internal sealed class FakeInstaller : ISoftwareInstaller
{
    public HashSet<string> Open { get; } = new();
    public Dictionary<string, UpdateOutcome> Outcomes { get; } = new();
    public MachineResult Answer { get; set; } = MachineResult.Done;
    public List<string> AsUser { get; } = new();
    public List<string> AsAdministrator { get; } = new();
    public bool? RestorePoint { get; private set; }
    public bool Stopped { get; private set; }

    /// <summary>Runs before each install by the user, for example to press stop.</summary>
    public Action? Before { get; set; }

    /// <summary>How many the helper gets through before it is stopped.</summary>
    public int HelperLimit { get; set; } = int.MaxValue;

    public UpdateProgress? Progress { get; set; }

    private UpdateResult ResultOf(string id) => new(Outcomes.GetValueOrDefault(id, UpdateOutcome.Done));

    public Task<IReadOnlySet<string>> FindOpenAsync(IReadOnlyList<UpdateChoice> choices, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlySet<string>>(Open);

    public Task<UpdateResult> InstallAsUserAsync(string id, Action<UpdateResult> report)
    {
        Before?.Invoke();
        AsUser.Add(id);
        return Task.FromResult(ResultOf(id));
    }

    public Task<MachineResult> InstallAsAdministratorAsync(IReadOnlyList<string> ids, bool createRestorePoint)
    {
        Before?.Invoke();
        RestorePoint = createRestorePoint;
        AsAdministrator.AddRange(ids);
        if (Answer == MachineResult.Done)
        {
            Progress = new UpdateProgress { StartedAt = DateTimeOffset.Now, Results = ids.Take(HelperLimit).ToDictionary(id => id, ResultOf) };
        }

        return Task.FromResult(Answer);
    }

    public UpdateProgress? ReadAdministratorProgress() => Progress;

    public void StopAdministrator() => Stopped = true;
}

/// <summary>A desktop with an older NVIDIA driver, and every online source in one place.</summary>
internal sealed class FakeComputer : IComputerInspector, INvidiaDrivers, IAmdChipsetDrivers, IAmdGraphicsDrivers, IWindowsUpdateDrivers, IProgramUpdates
{
    private int _asked;

    public int Asked => _asked;
    public bool Offline { get; set; }

    public static ComputerFacts Desktop { get; } = new()
    {
        WindowsBuild = 26100,
        Maker = "Micro-Star International Co., Ltd.",
        Board = new BoardFacts("Micro-Star International Co., Ltd.", "B550M PRO-VDH (MS-7C95)"),
        Bios = new BiosFacts("2.P2", new DateOnly(2026, 8, 25)),
        Processor = new ProcessorFacts("AMD Ryzen 5 5500", 6, 12, 12),
        Memory = [new MemoryModule(8L << 30, "DDR4", "F4-3600C18-8GTZR", 3600, 3600), new MemoryModule(8L << 30, "DDR4", "F4-3600C18-8GTZR", 3600, 3600)],
        Graphics = [new GraphicsCard("NVIDIA GeForce RTX 3050", "32.0.16.1010", new DateOnly(2026, 3, 1), 0)],
        Disks = [new DiskFacts("Test SSD", DiskKind.SolidState, DiskHealth.Healthy, 500L << 30) { HoldsWindows = true }],
        SystemVolume = new VolumeFacts("C:", 200L << 30, 500L << 30),
        Drivers = [new DeviceDriver("Realtek PCIe GbE", "1168.31", new DateOnly(2026, 3, 6))],
        Problems = [],
        Security = new SecurityFacts(true, true, true),
        ChipsetPackage = "8.03.25.247"
    };

    /// <summary>Null makes reading fail.</summary>
    public ComputerFacts? Facts { get; set; } = Desktop;

    public Task<ComputerFacts> ReadAsync(CancellationToken cancellationToken = default) => Facts is { } facts
        ? Task.FromResult(facts)
        : Task.FromException<ComputerFacts>(new InvalidOperationException("WMI is broken"));

    private Task<T> Answer<T>(T value)
    {
        Interlocked.Increment(ref _asked);
        return Offline ? Task.FromException<T>(new HttpRequestException("no network")) : Task.FromResult(value);
    }

    public Task<LatestDriver> FindAsync(string card, bool isLaptop, int windowsBuild, CancellationToken cancellationToken = default) =>
        Answer(new LatestDriver("621.47", new DateOnly(2026, 12, 1), "https://www.nvidia.com/en-us/drivers/details/1/"));

    public Task<LatestDriver> FindAsync(string socket, string chipset, int windowsBuild, CancellationToken cancellationToken = default) =>
        Answer(new LatestDriver("8.11.26.148", new DateOnly(2026, 12, 3), AmdChipsetClient.PageFor(socket, chipset)));

    public Task<LatestDriver> FindAsync(string page, int windowsBuild, CancellationToken cancellationToken = default) =>
        Answer(new LatestDriver("26.12.1", new DateOnly(2026, 12, 16), page));

    public Task<IReadOnlyList<OfferedDriver>> SearchAsync(CancellationToken cancellationToken = default) =>
        Answer<IReadOnlyList<OfferedDriver>>(Offers.ToArray());

    public Task<IReadOnlyList<ProgramUpdate>> ListAsync(CancellationToken cancellationToken = default) =>
        Answer<IReadOnlyList<ProgramUpdate>>(Programs.ToArray());

    public List<OfferedDriver> Offers { get; } = new();

    public List<ProgramUpdate> Programs { get; } = [new ProgramUpdate("7-Zip", "7zip.7zip", "26.06", "26.07")];
}

internal sealed class FakeFeedbackServer : ControlCenter.Core.Feedback.IFeedbackServer
{
    public bool Exists => true;

    public bool Fails { get; set; }

    public ControlCenter.Core.Feedback.FeedbackAnswer Answer { get; set; }

    public List<ControlCenter.Core.Feedback.FeedbackMessage> Sent { get; } = new();

    public Task<ControlCenter.Core.Feedback.FeedbackAnswer> SendAsync(ControlCenter.Core.Feedback.FeedbackMessage message, CancellationToken cancellationToken = default)
    {
        if (Fails)
        {
            throw new HttpRequestException();
        }

        Sent.Add(message);
        return Task.FromResult(Answer);
    }
}

using System.Management;
using System.Runtime.InteropServices;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;

namespace ControlCenter.Infrastructure;

/// <summary>Reads the parts of this computer through WMI. Every part is read on its own, so one failure leaves one gap.</summary>
public sealed class WindowsComputerInspector(IRegistryStore registry, int build) : IComputerInspector
{
    private const string Storage = @"root\Microsoft\Windows\Storage";
    private const string DeviceGuard = @"root\Microsoft\Windows\DeviceGuard";
    private const string Uninstall = @"Microsoft\Windows\CurrentVersion\Uninstall\AMD_Chipset_IODrivers";
    private const int MemoryIntegrityService = 2;
    private static readonly string[] PhysicalBuses = [@"PCI\", @"USB\", @"HDAUDIO\"];

    public async Task<ComputerFacts> ReadAsync(CancellationToken cancellationToken = default)
    {
        var system = Part(() => Query("SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem",
            item => new SystemFacts(Text(item, "Manufacturer"), Text(item, "Model"), Number(item, "PCSystemType") == 2)).First());
        var board = Part(() => Query("SELECT Manufacturer, Product FROM Win32_BaseBoard",
            item => Text(item, "Product") is { } model ? new BoardFacts(Text(item, "Manufacturer") ?? string.Empty, model) : null).First());
        var bios = Part(() => Query("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS",
            item => Text(item, "SMBIOSBIOSVersion") is { } version ? new BiosFacts(version, Date(item, "ReleaseDate")) : null).First());
        var processor = Part(ReadProcessor);
        var memory = Part(() => Query(
            "SELECT Capacity, SMBIOSMemoryType, PartNumber, Speed, ConfiguredClockSpeed FROM Win32_PhysicalMemory",
            item => new MemoryModule(Number(item, "Capacity"), Generation(Number(item, "SMBIOSMemoryType")), Text(item, "PartNumber"),
                (int)Number(item, "Speed"), (int)Number(item, "ConfiguredClockSpeed"))));
        var graphics = Part(() => Query(
            "SELECT Name, DriverVersion, DriverDate, PNPDeviceID, ConfigManagerErrorCode FROM Win32_VideoController",
            // Remote desktop and virtual screens are not cards.
            item => Text(item, "PNPDeviceID")?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true && Text(item, "Name") is { } name
                ? new GraphicsCard(name, Text(item, "DriverVersion") ?? "—", Date(item, "DriverDate"), (int)Number(item, "ConfigManagerErrorCode"))
                {
                    InstalledAt = DeviceDates.DriverInstalled(Text(item, "PNPDeviceID")!)
                }
                : null));
        var windowsDisk = Part(() => Query($"SELECT DiskNumber FROM MSFT_Partition WHERE DriveLetter = '{Environment.SystemDirectory[0]}'",
            item => Number(item, "DiskNumber").ToString(System.Globalization.CultureInfo.InvariantCulture), Storage).FirstOrDefault());
        var disks = Part(() => Query("SELECT DeviceId, FriendlyName, MediaType, HealthStatus, Size FROM MSFT_PhysicalDisk",
            item => (Id: Text(item, "DeviceId"), Facts: new DiskFacts(Text(item, "FriendlyName") ?? "—",
                Number(item, "MediaType") switch { 3 => DiskKind.HardDisk, 4 => DiskKind.SolidState, _ => DiskKind.Unknown },
                item["HealthStatus"] is null ? DiskHealth.Unknown : Number(item, "HealthStatus") switch
                {
                    0 => DiskHealth.Healthy,
                    1 => DiskHealth.Warning,
                    2 => DiskHealth.Failing,
                    _ => DiskHealth.Unknown
                },
                Number(item, "Size"))), Storage));
        var volume = Part(() =>
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            return new VolumeFacts(drive.Name.TrimEnd('\\'), drive.AvailableFreeSpace, drive.TotalSize);
        });
        var drivers = Part(ReadDrivers);
        var problems = Part(() => Query("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0",
            item => new DeviceProblem(Text(item, "Name"), (int)Number(item, "ConfigManagerErrorCode"))));
        var tpm = Part(() => Query(@"SELECT DeviceID FROM Win32_PnPEntity WHERE DeviceID LIKE 'ACPI\\MSFT0101%' OR DeviceID LIKE 'ACPI\\PNP0C31%'",
            item => Text(item, "DeviceID")));
        var guard = Part(() => Query("SELECT SecurityServicesRunning FROM Win32_DeviceGuard",
            item => item["SecurityServicesRunning"] as uint[], DeviceGuard).First());
        var chipset = Part(() => Registry($@"SOFTWARE\{Uninstall}", "DisplayVersion") as string
            ?? Registry($@"SOFTWARE\WOW6432Node\{Uninstall}", "DisplayVersion") as string);

        await Task.WhenAll(system, board, bios, processor, memory, graphics, windowsDisk, disks, volume, drivers, problems, tpm, guard, chipset)
            .WaitAsync(cancellationToken);

        var windowsDiskId = await windowsDisk;
        var secureBoot = Registry(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled") as int?;
        return new ComputerFacts
        {
            WindowsBuild = build,
            IsLaptop = (await system)?.IsLaptop == true,
            Maker = (await system)?.Maker,
            Model = (await system)?.Model,
            Board = await board,
            Bios = await bios,
            Processor = await processor,
            Memory = await memory,
            Graphics = await graphics,
            Disks = (await disks)?.Select(disk => disk.Facts with { HoldsWindows = disk.Id is not null && disk.Id == windowsDiskId }).ToArray(),
            SystemVolume = await volume,
            Drivers = await drivers,
            Problems = await problems,
            Security = new SecurityFacts(
                secureBoot is null ? null : secureBoot == 1,
                (await tpm)?.Any(),
                (await guard)?.Contains((uint)MemoryIntegrityService)),
            ChipsetPackage = await chipset
        };
    }

    private sealed record SystemFacts(string? Maker, string? Model, bool IsLaptop);

    private static ProcessorFacts ReadProcessor()
    {
        var sockets = Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, ThreadCount FROM Win32_Processor", item =>
            (Name: Text(item, "Name") ?? "—", Cores: (int)Number(item, "NumberOfCores"),
                Usable: (int)Number(item, "NumberOfLogicalProcessors"), Threads: (int)Number(item, "ThreadCount")));
        var usable = sockets.Sum(socket => socket.Usable);
        return new ProcessorFacts(string.Join(' ', sockets[0].Name.Split(' ', StringSplitOptions.RemoveEmptyEntries)),
            sockets.Sum(socket => socket.Cores), Math.Max(usable, sockets.Sum(socket => socket.Threads)), usable);
    }

    private static IReadOnlyList<DeviceDriver> ReadDrivers() => Query(
            "SELECT DeviceID, DeviceName, DriverVersion, DriverDate FROM Win32_PnPSignedDriver "
            + "WHERE DeviceClass = 'NET' OR DeviceClass = 'MEDIA' OR DeviceClass = 'BLUETOOTH'",
            item => Text(item, "DeviceID") is { } id && PhysicalBuses.Any(bus => id.StartsWith(bus, StringComparison.OrdinalIgnoreCase))
                && Text(item, "DeviceName") is { } name && Text(item, "DriverVersion") is { } version
                ? new DeviceDriver(name, version, Date(item, "DriverDate"))
                : null)
        .Distinct().OrderBy(driver => driver.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

    private object? Registry(string key, string name)
    {
        try
        {
            return registry.Read(RegistryRoot.LocalMachine, key, name)?.Data;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static Task<T?> Part<T>(Func<T?> read) where T : class => Task.Run(() =>
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is ManagementException or COMException or UnauthorizedAccessException
            or IOException or InvalidOperationException or InvalidCastException or FormatException or OverflowException
            or ArgumentException)
        {
            return null;
        }
    });

    private static List<T> Query<T>(string query, Func<ManagementBaseObject, T?> read, string scope = @"root\cimv2")
    {
        var results = new List<T>();
        using var searcher = new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(query),
            new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(20), ReturnImmediately = true });
        using var found = searcher.Get();
        foreach (var item in found)
        {
            using (item)
            {
                if (read(item) is { } value)
                {
                    results.Add(value);
                }
            }
        }

        return results;
    }

    /// <summary>Boards often carry placeholders such as "To be filled by O.E.M.".</summary>
    private static string? Text(ManagementBaseObject item, string name) =>
        item[name] is string text && !string.IsNullOrWhiteSpace(text)
        && !text.Contains("O.E.M", StringComparison.OrdinalIgnoreCase)
        && !text.Trim().Equals("Default string", StringComparison.OrdinalIgnoreCase)
            ? text.Trim()
            : null;

    private static long Number(ManagementBaseObject item, string name) => item[name] is { } value ? Convert.ToInt64(value) : 0;

    /// <summary>Only the day counts. Converting to local time could move it to the day before.</summary>
    private static DateOnly? Date(ManagementBaseObject item, string name) =>
        item[name] is string { Length: >= 8 } text
        && DateOnly.TryParseExact(text[..8], "yyyyMMdd", null, System.Globalization.DateTimeStyles.None, out var date)
            ? date
            : null;

    private static string? Generation(long smbiosType) => smbiosType switch
    {
        24 => "DDR3",
        26 => "DDR4",
        30 => "LPDDR4",
        34 => "DDR5",
        35 => "LPDDR5",
        _ => null
    };
}

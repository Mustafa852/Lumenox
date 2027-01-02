namespace ControlCenter.Core.Computer;

/// <summary>What Windows says about this computer. A null part could not be read and is never guessed.</summary>
public sealed record ComputerFacts
{
    public int WindowsBuild { get; init; }
    public bool IsLaptop { get; init; }
    public string? Maker { get; init; }
    public string? Model { get; init; }
    public BoardFacts? Board { get; init; }
    public BiosFacts? Bios { get; init; }
    public ProcessorFacts? Processor { get; init; }
    public IReadOnlyList<MemoryModule>? Memory { get; init; }
    public IReadOnlyList<GraphicsCard>? Graphics { get; init; }
    public IReadOnlyList<DiskFacts>? Disks { get; init; }
    public VolumeFacts? SystemVolume { get; init; }
    public IReadOnlyList<DeviceDriver>? Drivers { get; init; }
    public IReadOnlyList<DeviceProblem>? Problems { get; init; }
    public SecurityFacts? Security { get; init; }

    /// <summary>Version of the installed AMD chipset package.</summary>
    public string? ChipsetPackage { get; init; }
}

public sealed record BoardFacts(string Maker, string Model);

public sealed record BiosFacts(string Version, DateOnly? Date);

/// <param name="UsableThreads">What Windows uses; lower than <paramref name="Threads"/> when a limit is set.</param>
public sealed record ProcessorFacts(string Name, int Cores, int Threads, int UsableThreads);

/// <param name="Speed">The highest speed the module reports, in MT/s. Zero when unknown.</param>
public sealed record MemoryModule(long Bytes, string? Generation, string? PartNumber, int Speed, int RunningSpeed);

public sealed record GraphicsCard(string Name, string DriverVersion, DateOnly? DriverDate, int ErrorCode)
{
    /// <summary>When this driver was put on this computer, which is later than the date of the driver.</summary>
    public DateTimeOffset? InstalledAt { get; init; }

    /// <summary>Memory of its own, or the part of the computer's memory set aside for it.</summary>
    public long? MemoryBytes { get; init; }

    /// <summary>The version AMD gives its software, such as 26.12.1. Null when the driver came with Windows.</summary>
    public string? MakerVersion { get; init; }

    /// <summary>What Windows calls the device, such as "PCI\VEN_1002&amp;DEV_15BF…".</summary>
    public string? DeviceId { get; init; }
}

public enum DiskKind
{
    Unknown,
    HardDisk,
    SolidState
}

public enum DiskHealth
{
    Unknown,
    Healthy,
    Warning,
    Failing
}

public sealed record DiskFacts(string Name, DiskKind Kind, DiskHealth Health, long Bytes)
{
    /// <summary>False on every disk when Windows did not say, for example with storage spaces.</summary>
    public bool HoldsWindows { get; init; }
}

public sealed record VolumeFacts(string Name, long FreeBytes, long TotalBytes)
{
    public double FreePercent => TotalBytes <= 0 ? 100 : FreeBytes * 100d / TotalBytes;
}

public sealed record DeviceDriver(string Name, string Version, DateOnly? Date);

/// <param name="Code">The number Device Manager shows, for example 43.</param>
public sealed record DeviceProblem(string? Name, int Code);

public sealed record SecurityFacts(bool? SecureBoot, bool? Tpm, bool? MemoryIntegrity);

public interface IComputerInspector
{
    /// <summary>Reads everything without administrator rights. Takes a few seconds.</summary>
    Task<ComputerFacts> ReadAsync(CancellationToken cancellationToken = default);
}

namespace ControlCenter.Core.Computer;

/// <param name="Page">The maker's own page, where the user downloads it.</param>
public sealed record LatestDriver(string Version, DateOnly? Date, string Page);

/// <summary>A driver Windows Update has ready for this computer.</summary>
/// <param name="Id">Null in answers saved by an older version.</param>
public sealed record OfferedDriver(string Title, string DeviceClass, string? Id = null)
{
    /// <summary>The date of the driver itself. Null in answers saved by an older version.</summary>
    public DateOnly? Date { get; init; }

    /// <summary>The device it is for, as the beginning of the name Windows gives it.</summary>
    public string? HardwareId { get; init; }

    /// <summary>A computer can have cards of two makers, and a driver for one says nothing about the other.</summary>
    public bool IsForCard(GraphicsCard card) => IsFor("Display")
        && (HardwareId is not null && card.DeviceId is not null
            ? card.DeviceId.StartsWith(HardwareId, StringComparison.OrdinalIgnoreCase)
            : HardwareNames.IsNvidia(Title) == HardwareNames.IsNvidia(card.Name) && HardwareNames.IsIntel(Title) == HardwareNames.IsIntel(card.Name));

    /// <summary>Windows Update also lists drivers that are older than the one the maker's own installer put here.</summary>
    public bool IsOlderThan(GraphicsCard card) => IsForCard(card) && Date is { } offered && card.DriverDate is { } installed && offered <= installed;

    /// <summary>A broken firmware update can leave a computer that no longer starts, so that is left to Windows and the maker.</summary>
    public bool CanInstall => Id is not null && !IsFor("Firmware");

    public bool IsFor(string deviceClass) => DeviceClass.Equals(deviceClass, StringComparison.OrdinalIgnoreCase);
}

public sealed record ProgramUpdate(string Name, string Id, string Installed, string Available)
{
    /// <summary>Installed for everyone, so updating needs an administrator. Null when winget did not say.</summary>
    public bool? MachineWide { get; init; }
}

/// <summary>What the sources answered. A missing answer means the source could not be asked, not "up to date".</summary>
public sealed class OnlineAnswers
{
    public DateTimeOffset? CheckedAt { get; set; }

    /// <summary>False when a source failed; then the next start tries again instead of waiting a day.</summary>
    public bool IsComplete { get; set; }

    /// <summary>By the name Windows gives the card.</summary>
    public Dictionary<string, LatestDriver> Nvidia { get; set; } = new();

    /// <summary>AMD's graphics drivers, by the name Windows gives the card.</summary>
    public Dictionary<string, LatestDriver> AmdGraphics { get; set; } = new();

    /// <summary>By chipset, for example "B550".</summary>
    public Dictionary<string, LatestDriver> AmdChipsets { get; set; } = new();

    public List<OfferedDriver>? WindowsUpdate { get; set; }

    public List<ProgramUpdate>? Programs { get; set; }
}

public interface INvidiaDrivers
{
    Task<LatestDriver> FindAsync(string card, bool isLaptop, int windowsBuild, CancellationToken cancellationToken = default);
}

public interface IAmdChipsetDrivers
{
    Task<LatestDriver> FindAsync(string socket, string chipset, int windowsBuild, CancellationToken cancellationToken = default);
}

public interface IAmdGraphicsDrivers
{
    /// <param name="page">From <see cref="HardwareNames.AmdDriverPage"/>.</param>
    Task<LatestDriver> FindAsync(string page, int windowsBuild, CancellationToken cancellationToken = default);
}

public interface IWindowsUpdateDrivers
{
    Task<IReadOnlyList<OfferedDriver>> SearchAsync(CancellationToken cancellationToken = default);
}

public interface IProgramUpdates
{
    Task<IReadOnlyList<ProgramUpdate>> ListAsync(CancellationToken cancellationToken = default);
}

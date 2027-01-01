namespace ControlCenter.Core.Computer;

/// <param name="Page">The maker's own page, where the user downloads it.</param>
public sealed record LatestDriver(string Version, DateOnly? Date, string Page);

/// <summary>A driver Windows Update has ready for this computer.</summary>
/// <param name="Id">Null in answers saved by an older version.</param>
public sealed record OfferedDriver(string Title, string DeviceClass, string? Id = null)
{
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

public interface IWindowsUpdateDrivers
{
    Task<IReadOnlyList<OfferedDriver>> SearchAsync(CancellationToken cancellationToken = default);
}

public interface IProgramUpdates
{
    Task<IReadOnlyList<ProgramUpdate>> ListAsync(CancellationToken cancellationToken = default);
}

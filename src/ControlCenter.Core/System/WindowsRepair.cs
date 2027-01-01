using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Core.SystemTools;

public enum RepairStep
{
    /// <summary>DISM repairs the store Windows takes healthy files from.</summary>
    ComponentStore,

    /// <summary>SFC replaces damaged system files from that store.</summary>
    SystemFiles
}

public enum SystemFileResult
{
    /// <summary>The log did not say. Never shown as healthy.</summary>
    Unknown,
    Healthy,
    Repaired,
    Unrepaired
}

/// <summary>Written by the elevated helper while it works, read by the window.</summary>
public sealed record RepairStatus
{
    public int ProcessId { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public RepairStep Step { get; init; }
    public int Percent { get; init; }

    /// <summary>DISM's exit code: 0 is success, 3010 success after a restart.</summary>
    public int? ComponentStoreCode { get; init; }

    public SystemFileResult SystemFiles { get; init; }

    public bool ComponentStoreHealthy => ComponentStoreCode is 0 or 3010;
}

public interface IRepairService
{
    /// <summary>The last repair, or null when there was none.</summary>
    RepairStatus? Read();

    /// <summary>Whether the helper that wrote the status is still at work, also after Lumenox was closed and opened again.</summary>
    bool IsRunning(RepairStatus status);

    /// <summary>Returns when the repair is over, which can take half an hour.</summary>
    Task<MachineResult> RepairAsync(CancellationToken cancellationToken = default);

    Task<MachineResult> ResetNetworkAsync(CancellationToken cancellationToken = default);

    /// <summary>One of <see cref="RepairTools"/> that has no method of its own here.</summary>
    Task<MachineResult> RunAsync(string toolId, CancellationToken cancellationToken = default);

    /// <summary>The last look over the drive, or null.</summary>
    DiskScanStatus? ReadDiskScan();

    /// <summary>What a reset would throw away, so it can be written down first.</summary>
    IReadOnlyList<AdapterNote> ReadNetwork();
}

public sealed record AdapterNote(string Name, IReadOnlyList<string> Addresses, IReadOnlyList<string> Gateways,
    IReadOnlyList<string> DnsServers, bool HasManualAddress, bool HasManualServers)
{
    /// <summary>Entered by hand: after a reset nobody fills it in again.</summary>
    public bool IsManual => HasManualAddress || HasManualServers;
}

/// <summary>Finds the progress in what DISM and SFC print, whatever their language and encoding.</summary>
public sealed partial class RepairProgress
{
    private readonly StringBuilder _tail = new();

    /// <summary>Returns the newest percentage, or null when this piece contains none.</summary>
    public int? Read(ReadOnlySpan<byte> output)
    {
        foreach (var value in output)
        {
            // SFC writes UTF-16; without the zero bytes its digits look like everyone else's.
            if (value != 0)
            {
                _tail.Append((char)value);
            }
        }

        if (_tail.Length > 400)
        {
            _tail.Remove(0, _tail.Length - 400);
        }

        // The newest number may still be cut in half, so it counts only once something follows it.
        return Percentage().Matches(_tail.ToString()).LastOrDefault() is { } match
            && int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var percent) && percent <= 100
                ? percent
                : null;
    }

    [GeneratedRegex(@"(?<!\d)(?<n>\d{1,3})([.,]\d+)?\s?%|%\s?(?<n>\d{1,3})(?=\D)")]
    private static partial Regex Percentage();
}

/// <summary>SFC prints its result in the Windows language, but its log is always English.</summary>
public static class SystemFileLog
{
    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    /// <param name="since">Local time; the log also holds earlier runs.</param>
    public static SystemFileResult Read(IEnumerable<string> lines, DateTime since)
    {
        var verified = false;
        var repaired = false;
        var unrepaired = false;
        foreach (var line in lines)
        {
            if (!line.Contains("[SR]", StringComparison.Ordinal) || line.Length < TimeFormat.Length
                || !DateTime.TryParseExact(line[..TimeFormat.Length], TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
                || time < since)
            {
                continue;
            }

            verified |= line.Contains("Verify complete", StringComparison.OrdinalIgnoreCase);
            unrepaired |= line.Contains("Cannot repair member file", StringComparison.OrdinalIgnoreCase);
            repaired |= line.Contains("Repairing corrupted file", StringComparison.OrdinalIgnoreCase)
                || line.Contains("Repaired file", StringComparison.OrdinalIgnoreCase);
        }

        return unrepaired ? SystemFileResult.Unrepaired
            : repaired ? SystemFileResult.Repaired
            : verified ? SystemFileResult.Healthy
            : SystemFileResult.Unknown;
    }
}

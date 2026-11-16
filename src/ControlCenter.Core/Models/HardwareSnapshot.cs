namespace ControlCenter.Core.Models;

/// <summary>A timestamped collection of readings. Values can be absent on unsupported devices.</summary>
public sealed record HardwareSnapshot(
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<SensorReading> Readings)
{
    public string? ProcessorName { get; init; }
    public double? CpuUsagePercent { get; init; }
    public long? MemoryUsedBytes { get; init; }
    public long? MemoryTotalBytes { get; init; }
    public string? GpuName { get; init; }
    public IReadOnlyList<DriveUsage> Drives { get; init; } = Array.Empty<DriveUsage>();
    public string? SensorStatus { get; init; }
}

public sealed record SensorReading(
    string HardwareName,
    string SensorName,
    string SensorType,
    double? Value,
    string Unit)
{
    public string HardwareType { get; init; } = string.Empty;
}

public sealed record DriveUsage(string Name, long UsedBytes, long TotalBytes);

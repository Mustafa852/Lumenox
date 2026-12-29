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

    public double? MemoryPercent =>
        MemoryUsedBytes is { } used && MemoryTotalBytes is > 0 and { } total ? used * 100d / total : null;

    public double? GpuLoad => Readings.FirstOrDefault(reading =>
        reading.SensorType == "Load" && reading.Value is not null && reading.IsGpu)?.Value;

    public double? CpuTemperature => Temperature(reading => reading.IsCpu, CpuPriority);

    public double? GpuTemperature => Temperature(reading => reading.IsGpu, _ => 0);

    private double? Temperature(Func<SensorReading, bool> source, Func<string, int> priority) => Readings
        .Where(reading => source(reading) && reading.SensorType == "Temperature" && reading.Value is > 0 and <= 150)
        .OrderByDescending(reading => priority(reading.SensorName))
        .FirstOrDefault()?.Value;

    private static int CpuPriority(string name)
    {
        if (name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) || name.Contains("Tdie", StringComparison.OrdinalIgnoreCase)) return 100;
        if (name.Contains("Package", StringComparison.OrdinalIgnoreCase)) return 80;
        if (name.Contains("Die", StringComparison.OrdinalIgnoreCase)) return 70;
        if (name.Contains("Core", StringComparison.OrdinalIgnoreCase)) return 50;
        return 10;
    }
}

public sealed record SensorReading(
    string HardwareName,
    string SensorName,
    string SensorType,
    double? Value,
    string Unit)
{
    public string HardwareType { get; init; } = string.Empty;

    public double? Minimum { get; init; }

    public double? Maximum { get; init; }

    public bool IsCpu => HardwareType.StartsWith("Cpu", StringComparison.OrdinalIgnoreCase);

    public bool IsGpu => HardwareType.StartsWith("Gpu", StringComparison.OrdinalIgnoreCase);
}

public sealed record DriveUsage(string Name, long UsedBytes, long TotalBytes)
{
    public double UsedPercent => TotalBytes <= 0 ? 0 : Math.Clamp(UsedBytes * 100d / TotalBytes, 0, 100);
}

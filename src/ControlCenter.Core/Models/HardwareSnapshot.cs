namespace ControlCenter.Core.Models;

/// <summary>A timestamped collection of readings. Values can be absent on unsupported devices.</summary>
public sealed record HardwareSnapshot(
    DateTimeOffset CapturedAtUtc,
    IReadOnlyList<SensorReading> Readings);

public sealed record SensorReading(
    string HardwareName,
    string SensorName,
    string SensorType,
    double? Value,
    string Unit);

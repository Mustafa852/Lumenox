namespace ControlCenter.Core.Models;

/// <summary>Describes a detected display and only the capabilities actually reported for it.</summary>
public sealed record DisplayDescriptor(
    string DeviceId,
    string FriendlyName,
    bool IsConnected,
    bool SupportsDdcCi,
    int? Brightness,
    int? Contrast,
    int? Width,
    int? Height,
    double? RefreshRateHz,
    bool? SupportsHdr,
    bool? HdrEnabled)
{
    public string ConnectionType { get; init; } = "Unknown";
    public int? MinimumBrightness { get; init; }
    public int? MaximumBrightness { get; init; }
    public int? MinimumContrast { get; init; }
    public int? MaximumContrast { get; init; }
    public double? MaximumRefreshRateHz { get; init; }
    public IReadOnlyList<double> SupportedRefreshRatesHz { get; init; } = Array.Empty<double>();
    public bool SupportsBrightness { get; init; }
    public bool SupportsContrast { get; init; }

    /// <summary>Optional MCCS features that the monitor answered for, keyed by VCP code.</summary>
    public IReadOnlyList<MonitorFeature> Features { get; init; } = Array.Empty<MonitorFeature>();
}

/// <summary>A readable MCCS feature. <see cref="Options"/> is empty for continuous (slider) features.</summary>
public sealed record MonitorFeature(byte Code, int Current, int Maximum, IReadOnlyList<int> Options);

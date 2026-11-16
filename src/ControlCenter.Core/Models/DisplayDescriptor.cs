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
    bool? HdrEnabled);

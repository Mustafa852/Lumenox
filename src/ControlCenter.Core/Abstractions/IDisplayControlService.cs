using ControlCenter.Core.Models;

namespace ControlCenter.Core.Abstractions;

public interface IDisplayControlService
{
    Task<IReadOnlyList<DisplayDescriptor>> DiscoverAsync(CancellationToken cancellationToken = default);

    Task SetBrightnessAsync(string deviceId, int value, CancellationToken cancellationToken = default);

    /// <summary>Writes a DDC/CI (MCCS) feature such as contrast, sharpness or input source.</summary>
    Task SetFeatureAsync(string deviceId, byte featureCode, int value, CancellationToken cancellationToken = default);

    Task SetRefreshRateAsync(string deviceId, int value, CancellationToken cancellationToken = default);

    Task SetHdrEnabledAsync(string deviceId, bool enabled, CancellationToken cancellationToken = default);
}

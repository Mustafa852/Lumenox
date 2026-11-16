using ControlCenter.Core.Models;

namespace ControlCenter.Core.Abstractions;

public interface IDisplayControlService
{
    Task<IReadOnlyList<DisplayDescriptor>> DiscoverAsync(CancellationToken cancellationToken = default);
    Task SetBrightnessAsync(string deviceId, int value, CancellationToken cancellationToken = default);
    Task SetContrastAsync(string deviceId, int value, CancellationToken cancellationToken = default);
    Task SetRefreshRateAsync(string deviceId, int value, CancellationToken cancellationToken = default);
    Task SetHdrEnabledAsync(string deviceId, bool enabled, CancellationToken cancellationToken = default);
}

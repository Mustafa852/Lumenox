using ControlCenter.Core.Models;

namespace ControlCenter.Core.Abstractions;

public interface IDisplayControlService
{
    Task<IReadOnlyList<DisplayDescriptor>> DiscoverAsync(CancellationToken cancellationToken = default);
    Task SetBrightnessAsync(string deviceId, int value, CancellationToken cancellationToken = default);
}

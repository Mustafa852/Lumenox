using ControlCenter.Core.Models;

namespace ControlCenter.Core.Abstractions;

public interface IHardwareMonitorService
{
    Task<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default);
}

using ControlCenter.Core.Models;

namespace ControlCenter.Core.Abstractions;

/// <summary>Implementations must persist a JSON backup before changing the target.</summary>
public interface ISystemChangeService
{
    Task<ChangeReceipt> ApplyAsync(SystemChange change, CancellationToken cancellationToken = default);
    Task RestoreAsync(string backupId, CancellationToken cancellationToken = default);
}

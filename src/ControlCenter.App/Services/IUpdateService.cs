namespace ControlCenter.App.Services;

public interface IUpdateService
{
    Task<AvailableUpdate?> CheckForUpdateAsync(CancellationToken cancellationToken = default);
    Task<string> DownloadAndVerifyInstallerAsync(
        AvailableUpdate update,
        CancellationToken cancellationToken = default);
}

public sealed record AvailableUpdate(
    Version Version,
    string Tag,
    string ReleasePageUrl,
    Uri InstallerDownloadUrl,
    Uri ChecksumsDownloadUrl);

using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace ControlCenter.App.Services;

/// <summary>Checks public GitHub Releases and verifies the installer checksum before launching it.</summary>
public sealed class GitHubReleaseUpdateService : IUpdateService, IDisposable
{
    private const string InstallerAssetName = "Lumenox-Setup-win-x64.exe";
    private const string ChecksumsAssetName = "SHA256SUMS.txt";
    private const string RepositoryResourceName = "ControlCenter.App.UpdateRepository.json";
    private const long MaximumInstallerSize = 500L * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly string _owner;
    private readonly string _repository;

    public GitHubReleaseUpdateService()
    {
        (_owner, _repository) = ReadRepository();

        _httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var currentProductVersion = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";
        _httpClient.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Lumenox", currentProductVersion));
        _httpClient.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _httpClient.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
    }

    public void Dispose() => _httpClient.Dispose();

    public async Task<AvailableUpdate?> CheckForUpdateAsync(CancellationToken cancellationToken = default)
    {
        if (_owner.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase) ||
            _repository.StartsWith("YOUR_", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The GitHub update repository has not been configured.");
        }

        var apiUri = new Uri($"https://api.github.com/repos/{Uri.EscapeDataString(_owner)}/{Uri.EscapeDataString(_repository)}/releases/latest");
        using var requestTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        requestTimeout.CancelAfter(TimeSpan.FromSeconds(25));

        using var response = await _httpClient.GetAsync(apiUri, HttpCompletionOption.ResponseHeadersRead, requestTimeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            throw new InvalidOperationException("The repository does not have a published GitHub Release yet.");
        }

        response.EnsureSuccessStatusCode();
        await using var responseStream = await response.Content.ReadAsStreamAsync(requestTimeout.Token);
        using var release = await JsonDocument.ParseAsync(responseStream, cancellationToken: requestTimeout.Token);

        var root = release.RootElement;
        var tag = RequiredString(root, "tag_name");
        var versionText = tag.Trim().TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var parsedReleaseVersion) || parsedReleaseVersion.Build < 0)
        {
            throw new InvalidDataException($"Release tag '{tag}' must use a numeric major.minor.patch version.");
        }

        var releaseVersion = new Version(
            parsedReleaseVersion.Major,
            parsedReleaseVersion.Minor,
            parsedReleaseVersion.Build,
            Math.Max(parsedReleaseVersion.Revision, 0));
        var assemblyVersion = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(1, 0, 0, 0);
        var currentVersion = new Version(
            assemblyVersion.Major,
            assemblyVersion.Minor,
            Math.Max(assemblyVersion.Build, 0),
            Math.Max(assemblyVersion.Revision, 0));
        if (releaseVersion <= currentVersion)
        {
            return null;
        }

        var releaseUrl = RequiredHttpsGithubUrl(root, "html_url");
        var assets = root.GetProperty("assets").EnumerateArray();
        var installerUrl = FindAssetUrl(assets, InstallerAssetName);
        var checksumsUrl = FindAssetUrl(assets, ChecksumsAssetName);

        return new AvailableUpdate(releaseVersion, tag, releaseUrl.ToString(), installerUrl, checksumsUrl);
    }

    public async Task<string> DownloadAndVerifyInstallerAsync(
        AvailableUpdate update,
        CancellationToken cancellationToken = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Lumenox", "Updates", update.Version.ToString());
        Directory.CreateDirectory(directory);

        var installerPath = Path.Combine(directory, InstallerAssetName);
        var partialPath = installerPath + ".partial";

        try
        {
            using var response = await _httpClient.GetAsync(
                update.InstallerDownloadUrl,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            response.EnsureSuccessStatusCode();

            if (response.Content.Headers.ContentLength is > MaximumInstallerSize)
            {
                throw new InvalidDataException("The installer is larger than the allowed download size.");
            }

            await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var destination = new FileStream(
                partialPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 81920,
                useAsync: true))
            {
                await source.CopyToAsync(destination, cancellationToken);
            }

            var checksumText = await _httpClient.GetStringAsync(update.ChecksumsDownloadUrl, cancellationToken);
            var expectedHash = FindExpectedHash(checksumText, InstallerAssetName);

            await using var installerStream = File.OpenRead(partialPath);
            var actualHash = Convert.ToHexString(await SHA256.HashDataAsync(installerStream, cancellationToken));
            if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(expectedHash),
                    Convert.FromHexString(actualHash)))
            {
                throw new InvalidDataException("The downloaded installer failed SHA-256 verification.");
            }

            File.Move(partialPath, installerPath, overwrite: true);
            return installerPath;
        }
        catch
        {
            if (File.Exists(partialPath))
            {
                File.Delete(partialPath);
            }

            throw;
        }
    }

    private static (string Owner, string Repository) ReadRepository()
    {
        using var stream = typeof(GitHubReleaseUpdateService).Assembly
            .GetManifestResourceStream(RepositoryResourceName)
            ?? throw new InvalidOperationException("The embedded GitHub update configuration is missing.");
        using var document = JsonDocument.Parse(stream);
        return (RequiredString(document.RootElement, "owner"), RequiredString(document.RootElement, "repository"));
    }

    private static Uri FindAssetUrl(IEnumerable<JsonElement> assets, string assetName)
    {
        foreach (var asset in assets)
        {
            if (!asset.TryGetProperty("name", out var name) ||
                !string.Equals(name.GetString(), assetName, StringComparison.Ordinal))
            {
                continue;
            }

            return RequiredHttpsGithubUrl(asset, "browser_download_url");
        }

        throw new InvalidDataException($"The GitHub Release is missing the required asset '{assetName}'.");
    }

    private static Uri RequiredHttpsGithubUrl(JsonElement element, string propertyName)
    {
        var value = RequiredString(element, propertyName);
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttps ||
            !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"The GitHub Release contains an invalid download URL for '{propertyName}'.");
        }

        return uri;
    }

    private static string RequiredString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var property) ||
            property.ValueKind != JsonValueKind.String ||
            string.IsNullOrWhiteSpace(property.GetString()))
        {
            throw new InvalidDataException($"The GitHub response is missing '{propertyName}'.");
        }

        return property.GetString()!;
    }

    private static string FindExpectedHash(string checksumText, string assetName)
    {
        foreach (var line in checksumText.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                string.Equals(parts[^1].TrimStart('*'), assetName, StringComparison.Ordinal) &&
                parts[0].Length == 64 &&
                parts[0].All(Uri.IsHexDigit))
            {
                return parts[0];
            }
        }

        throw new InvalidDataException($"The GitHub checksum file has no SHA-256 entry for '{assetName}'.");
    }
}

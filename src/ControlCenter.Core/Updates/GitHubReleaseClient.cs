using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using ControlCenter.Core.Localization;

namespace ControlCenter.Core.Updates;

public interface IReleaseClient
{
    /// <summary>Returns the newest full release, or null when the repository has none.</summary>
    Task<ReleaseInfo?> GetLatestAsync(CancellationToken cancellationToken = default);

    /// <summary>Downloads a release asset and returns its path only after the SHA-256 matches.</summary>
    Task<string> DownloadAsync(
        ReleaseInfo release,
        string assetName,
        string directory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);
}

public sealed class GitHubReleaseClient : IReleaseClient
{
    private const long MaximumPackageSize = 500L * 1024 * 1024;
    private readonly HttpClient _http;
    private readonly Uri _latestReleaseUri;

    public GitHubReleaseClient(HttpClient http, string owner, string repository)
    {
        _http = http;
        _latestReleaseUri = new Uri(
            $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/releases/latest");
    }

    public async Task<ReleaseInfo?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var request = new HttpRequestMessage(HttpMethod.Get, _latestReleaseUri);
        request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        return Parse(document.RootElement);
    }

    public async Task<string> DownloadAsync(
        ReleaseInfo release,
        string assetName,
        string directory,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!release.Assets.TryGetValue(assetName, out var assetUrl) ||
            !release.Assets.TryGetValue(ReleaseAssets.Checksums, out var checksumsUrl))
        {
            throw new InvalidDataException($"Release {release.Tag} is missing '{assetName}' or its checksum file.");
        }

        var expected = FindHash(await _http.GetStringAsync(checksumsUrl, cancellationToken), assetName);
        Directory.CreateDirectory(directory);
        var finalPath = Path.Combine(directory, assetName);
        if (File.Exists(finalPath) && await MatchesAsync(finalPath, expected, cancellationToken))
        {
            progress?.Report(1);
            return finalPath;
        }

        var partialPath = finalPath + ".partial";
        try
        {
            using (var response = await _http.GetAsync(assetUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken))
            {
                response.EnsureSuccessStatusCode();
                var length = response.Content.Headers.ContentLength;
                if (length > MaximumPackageSize)
                {
                    throw new InvalidDataException("The update package is larger than the allowed size.");
                }

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using var destination = File.Create(partialPath);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    total += read;
                    if (total > MaximumPackageSize)
                    {
                        throw new InvalidDataException("The update package is larger than the allowed size.");
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    if (length is > 0)
                    {
                        progress?.Report(Math.Min(1d, total / (double)length.Value));
                    }
                }
            }

            if (!await MatchesAsync(partialPath, expected, cancellationToken))
            {
                throw new InvalidDataException(Localizer.Instance["Error.UpdateHash"]);
            }

            File.Move(partialPath, finalPath, overwrite: true);
            return finalPath;
        }
        finally
        {
            if (File.Exists(partialPath))
            {
                File.Delete(partialPath);
            }
        }
    }

    private static ReleaseInfo Parse(JsonElement root)
    {
        var tag = Text(root, "tag_name") ?? throw new InvalidDataException("The release has no tag.");
        if (!VersionNumbers.TryParse(tag, out var version))
        {
            throw new InvalidDataException($"Release tag '{tag}' must use a numeric major.minor.patch version.");
        }

        var assets = new Dictionary<string, Uri>(StringComparer.Ordinal);
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in list.EnumerateArray())
            {
                var name = Text(asset, "name");
                if (name is not null && TryGitHubUrl(Text(asset, "browser_download_url"), out var url))
                {
                    assets[name] = url;
                }
            }
        }

        if (!TryGitHubUrl(Text(root, "html_url"), out var page))
        {
            throw new InvalidDataException("The release has no valid page address.");
        }

        return new ReleaseInfo(version, tag, Text(root, "body") ?? string.Empty, page, assets);
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool TryGitHubUrl(string? value, out Uri url)
    {
        if (Uri.TryCreate(value, UriKind.Absolute, out var parsed) &&
            parsed.Scheme == Uri.UriSchemeHttps &&
            string.Equals(parsed.Host, "github.com", StringComparison.OrdinalIgnoreCase))
        {
            url = parsed;
            return true;
        }

        url = null!;
        return false;
    }

    private static string FindHash(string checksums, string assetName)
    {
        foreach (var line in checksums.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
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

        throw new InvalidDataException($"The checksum file has no SHA-256 entry for '{assetName}'.");
    }

    private static async Task<bool> MatchesAsync(string path, string expectedHash, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var actual = await SHA256.HashDataAsync(stream, cancellationToken);
        return CryptographicOperations.FixedTimeEquals(actual, Convert.FromHexString(expectedHash));
    }
}

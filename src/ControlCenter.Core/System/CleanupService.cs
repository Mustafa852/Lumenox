using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.SystemTools;

public enum CleanupCategoryKind
{
    UserTemporaryFiles,
    WindowsTemporaryFiles,
    BrowserCache,
    ThumbnailCache,
    ShaderCache,
    CrashDumpsAndLogs,
    RecycleBin
}

public sealed record CleanupFolders(string Temp, string Windows, string LocalAppData, string ProgramData);

public sealed record CleanupCategoryScan(
    CleanupCategoryKind Kind,
    long FileCount,
    long SizeBytes,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> AllowedRoots);

public sealed record CleanupResult(long ReclaimedBytes, long DeletedFiles, long SkippedFiles);

/// <summary>Scans fixed cleanup locations and deletes only the files found in the categories the user ticked.</summary>
public sealed class CleanupService
{
    private static readonly TimeSpan TemporaryFileGracePeriod = TimeSpan.FromHours(1);
    private readonly CleanupFolders _folders;
    private readonly IRecycleBin _recycleBin;

    public CleanupService(CleanupFolders folders, IRecycleBin recycleBin)
    {
        _folders = folders;
        _recycleBin = recycleBin;
    }

    public Task<IReadOnlyList<CleanupCategoryScan>> ScanAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<CleanupCategoryScan>>(
            () => Enum.GetValues<CleanupCategoryKind>().Select(kind => Scan(kind, cancellationToken)).ToArray(),
            cancellationToken);

    public Task<CleanupCategoryScan> ScanAsync(CleanupCategoryKind kind, CancellationToken cancellationToken = default) =>
        Task.Run(() => Scan(kind, cancellationToken), cancellationToken);

    public Task<CleanupResult> CleanAsync(
        IReadOnlyList<CleanupCategoryScan> selected,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Clean(selected, cancellationToken), cancellationToken);

    private CleanupCategoryScan Scan(CleanupCategoryKind kind, CancellationToken cancellationToken)
    {
        if (kind == CleanupCategoryKind.RecycleBin)
        {
            var (items, size) = _recycleBin.Query();
            return new CleanupCategoryScan(kind, Math.Max(0, items), Math.Max(0, size), Array.Empty<string>(), Array.Empty<string>());
        }

        var roots = Roots(kind).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // Temporary files that were just written often belong to a running installer.
        var newest = kind is CleanupCategoryKind.UserTemporaryFiles or CleanupCategoryKind.WindowsTemporaryFiles
            ? DateTime.UtcNow - TemporaryFileGracePeriod
            : DateTime.MaxValue;
        var files = new List<string>();
        long total = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            // Never follow junctions or symbolic links out of the cleanup folder.
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        foreach (var root in roots)
        {
            try
            {
                foreach (var info in new DirectoryInfo(root).EnumerateFiles("*", options))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (!Matches(kind, info.Name))
                    {
                        continue;
                    }

                    try
                    {
                        if (info.LastWriteTimeUtc > newest)
                        {
                            continue;
                        }

                        total += info.Length;
                        files.Add(info.FullName);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // The file vanished or is locked; it is not a candidate.
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
            }
        }

        return new CleanupCategoryScan(kind, files.Count, total, files, roots);
    }

    private IEnumerable<string> Roots(CleanupCategoryKind kind)
    {
        var local = _folders.LocalAppData;
        switch (kind)
        {
            case CleanupCategoryKind.UserTemporaryFiles:
                return [_folders.Temp];
            case CleanupCategoryKind.WindowsTemporaryFiles:
                return [Path.Combine(_folders.Windows, "Temp")];
            case CleanupCategoryKind.ThumbnailCache:
                return [Path.Combine(local, "Microsoft", "Windows", "Explorer")];
            case CleanupCategoryKind.ShaderCache:
                return
                [
                    Path.Combine(local, "D3DSCache"),
                    Path.Combine(local, "NVIDIA", "DXCache"),
                    Path.Combine(local, "NVIDIA", "GLCache"),
                    // Where newer NVIDIA drivers keep it.
                    Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(local)) ?? local, "LocalLow", "NVIDIA", "PerDriverVersion", "DXCache"),
                    Path.Combine(local, "AMD", "DxCache"),
                    Path.Combine(local, "AMD", "DxcCache"),
                    Path.Combine(local, "AMD", "VkCache")
                ];
            case CleanupCategoryKind.CrashDumpsAndLogs:
                return
                [
                    Path.Combine(local, "CrashDumps"),
                    Path.Combine(local, "Microsoft", "Windows", "WER"),
                    Path.Combine(_folders.ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"),
                    Path.Combine(_folders.ProgramData, "Microsoft", "Windows", "WER", "ReportArchive")
                ];
            case CleanupCategoryKind.BrowserCache:
                return BrowserCacheRoots(local);
            default:
                return [];
        }
    }

    private static IEnumerable<string> BrowserCacheRoots(string local)
    {
        // Only cache folders: cookies, history and passwords live elsewhere and are never listed.
        string[] chromium =
        [
            Path.Combine(local, "Google", "Chrome", "User Data"),
            Path.Combine(local, "Microsoft", "Edge", "User Data"),
            Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")
        ];
        foreach (var userData in chromium.Where(Directory.Exists))
        {
            foreach (var profile in SafeDirectories(userData))
            {
                var name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal))
                {
                    continue;
                }

                yield return Path.Combine(profile, "Cache");
                yield return Path.Combine(profile, "Code Cache");
                yield return Path.Combine(profile, "GPUCache");
            }
        }

        foreach (var profile in SafeDirectories(Path.Combine(local, "Mozilla", "Firefox", "Profiles")))
        {
            yield return Path.Combine(profile, "cache2");
        }
    }

    private static string[] SafeDirectories(string path)
    {
        try
        {
            return Directory.Exists(path) ? Directory.GetDirectories(path) : [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool Matches(CleanupCategoryKind kind, string fileName) => kind != CleanupCategoryKind.ThumbnailCache
        || (fileName.StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase)
            && fileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase));

    private CleanupResult Clean(IReadOnlyList<CleanupCategoryScan> selected, CancellationToken cancellationToken)
    {
        long reclaimed = 0;
        long deleted = 0;
        long skipped = 0;
        foreach (var category in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (category.Kind == CleanupCategoryKind.RecycleBin)
            {
                if (_recycleBin.Empty())
                {
                    reclaimed += category.SizeBytes;
                    deleted += category.FileCount;
                }
                else
                {
                    skipped += category.FileCount;
                }

                continue;
            }

            foreach (var path in category.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsUnderAllowedRoot(path, category.AllowedRoots))
                {
                    skipped++;
                    continue;
                }

                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists)
                    {
                        continue;
                    }

                    if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    {
                        skipped++;
                        continue;
                    }

                    var length = info.Length;
                    info.Delete();
                    reclaimed += length;
                    deleted++;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    skipped++;
                }
            }
        }

        return new CleanupResult(reclaimed, deleted, skipped);
    }

    public static bool IsUnderAllowedRoot(string candidate, IReadOnlyList<string> roots)
    {
        var fullCandidate = Path.GetFullPath(candidate);
        return roots.Any(root => fullCandidate.StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
    }
}

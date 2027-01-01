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

public sealed record CleanupFile(string Path, long SizeBytes);

/// <summary>What one program or folder left behind, so it can be shown and left out on its own.</summary>
/// <param name="Folder">Where the files are; the address of the Recycle Bin for the one part without a list.</param>
public sealed record CleanupPart(string Id, string Folder, IReadOnlyList<CleanupFile> Files)
{
    /// <summary>The name of the program or folder. Null when only <see cref="LabelKey"/> can say what it is.</summary>
    public string? Name { get; init; }

    public string? LabelKey { get; init; }

    public long FileCount { get; init; } = Files.Count;

    public long SizeBytes { get; init; } = Files.Sum(file => file.SizeBytes);
}

public sealed record CleanupCategoryScan(
    CleanupCategoryKind Kind,
    IReadOnlyList<CleanupPart> Parts,
    IReadOnlyList<string> AllowedRoots)
{
    public long FileCount => Parts.Sum(part => part.FileCount);

    public long SizeBytes => Parts.Sum(part => part.SizeBytes);
}

public enum CleanupSkip
{
    InUse,
    NoPermission,
    Other
}

/// <param name="Deleted">The files that are gone. Empty for the Recycle Bin, which does not say.</param>
public sealed record CleanupPartResult(
    CleanupCategoryKind Kind,
    string PartId,
    long ReclaimedBytes,
    long DeletedFiles,
    IReadOnlyList<string> Deleted,
    IReadOnlyList<(string Path, CleanupSkip Reason)> Skipped);

/// <param name="DoneBytes">Dealt with so far, whether deleted or left alone.</param>
public sealed record CleanupProgress(CleanupCategoryKind Kind, string PartId, long DoneBytes, long ReclaimedBytes, long DeletedFiles);

public sealed record CleanupResult(IReadOnlyList<CleanupPartResult> Parts)
{
    public long ReclaimedBytes => Parts.Sum(part => part.ReclaimedBytes);

    public long DeletedFiles => Parts.Sum(part => part.DeletedFiles);

    public long SkippedFiles => Parts.Sum(part => part.Skipped.Count);
}

/// <summary>Scans fixed cleanup locations and deletes only the files found in the categories the user ticked.</summary>
public sealed class CleanupService
{
    public const string RecycleBinAddress = "shell:RecycleBinFolder";
    private static readonly TimeSpan TemporaryFileGracePeriod = TimeSpan.FromHours(1);
    private static readonly TimeSpan ProgressPace = TimeSpan.FromMilliseconds(40);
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
        IProgress<CleanupProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Clean(selected, progress, cancellationToken), cancellationToken);

    private CleanupCategoryScan Scan(CleanupCategoryKind kind, CancellationToken cancellationToken)
    {
        if (kind == CleanupCategoryKind.RecycleBin)
        {
            var (items, size) = _recycleBin.Query();
            return new CleanupCategoryScan(kind, items <= 0 ? [] :
            [
                new CleanupPart("bin", RecycleBinAddress, []) { LabelKey = "Cleaner.Part.Bin", FileCount = items, SizeBytes = Math.Max(0, size) }
            ], []);
        }

        var roots = Roots(kind).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        // Temporary files that were just written often belong to a running installer.
        var newest = kind is CleanupCategoryKind.UserTemporaryFiles or CleanupCategoryKind.WindowsTemporaryFiles
            ? DateTime.UtcNow - TemporaryFileGracePeriod
            : DateTime.MaxValue;
        var parts = new Dictionary<string, (CleanupPart Part, List<CleanupFile> Files)>(StringComparer.OrdinalIgnoreCase);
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

                        var part = Describe(kind, root, info.FullName);
                        if (!parts.TryGetValue(part.Id, out var known))
                        {
                            parts[part.Id] = known = (part, []);
                        }

                        known.Files.Add(new CleanupFile(info.FullName, info.Length));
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

        return new CleanupCategoryScan(kind, parts.Values
            .Select(entry => new CleanupPart(entry.Part.Id, entry.Part.Folder, entry.Files) { Name = entry.Part.Name, LabelKey = entry.Part.LabelKey })
            .OrderByDescending(part => part.SizeBytes).ThenBy(part => part.Id, StringComparer.OrdinalIgnoreCase).ToArray(), roots);
    }

    /// <summary>Says whose file it is, going only by where it lies.</summary>
    private static CleanupPart Describe(CleanupCategoryKind kind, string root, string path)
    {
        var inside = Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar);
        switch (kind)
        {
            case CleanupCategoryKind.UserTemporaryFiles or CleanupCategoryKind.WindowsTemporaryFiles:
                return inside.Length > 1
                    ? new CleanupPart(inside[0], Path.Combine(root, inside[0]), []) { Name = inside[0] }
                    : new CleanupPart(".", root, []) { LabelKey = "Cleaner.Part.Loose" };
            case CleanupCategoryKind.BrowserCache:
                var browser = root switch
                {
                    _ when root.Contains(@"\Google\Chrome\", StringComparison.OrdinalIgnoreCase) => "Chrome",
                    _ when root.Contains(@"\Microsoft\Edge\", StringComparison.OrdinalIgnoreCase) => "Edge",
                    _ when root.Contains(@"\BraveSoftware\", StringComparison.OrdinalIgnoreCase) => "Brave",
                    _ => "Firefox"
                };
                return new CleanupPart(browser, Path.GetDirectoryName(root) ?? root, []) { Name = browser };
            case CleanupCategoryKind.ShaderCache:
                var maker = root.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) ? "NVIDIA"
                    : root.Contains(@"\AMD\", StringComparison.OrdinalIgnoreCase) ? "AMD" : "DirectX";
                return new CleanupPart(maker, root, []) { Name = maker };
            case CleanupCategoryKind.ThumbnailCache:
                return new CleanupPart("thumbnails", root, []) { LabelKey = "Cleaner.Part.Thumbnails" };
            case CleanupCategoryKind.CrashDumpsAndLogs when root.EndsWith("CrashDumps", StringComparison.OrdinalIgnoreCase):
                // Named like "game.exe.1234.dmp".
                var end = inside[^1].IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                return end > 0
                    ? new CleanupPart(inside[^1][..(end + 4)], root, []) { Name = inside[^1][..(end + 4)] }
                    : new CleanupPart("dumps", root, []) { LabelKey = "Cleaner.Part.Dumps" };
            default:
                return new CleanupPart("reports", root, []) { LabelKey = "Cleaner.Part.Reports" };
        }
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

    private CleanupResult Clean(IReadOnlyList<CleanupCategoryScan> selected, IProgress<CleanupProgress>? progress, CancellationToken cancellationToken)
    {
        var results = new List<CleanupPartResult>();
        var (done, reclaimed, deleted) = (0L, 0L, 0L);
        var told = System.Diagnostics.Stopwatch.StartNew();
        foreach (var category in selected)
        {
            foreach (var part in category.Parts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report(new CleanupProgress(category.Kind, part.Id, done, reclaimed, deleted));
                if (category.Kind == CleanupCategoryKind.RecycleBin)
                {
                    var emptied = _recycleBin.Empty();
                    done += part.SizeBytes;
                    reclaimed += emptied ? part.SizeBytes : 0;
                    deleted += emptied ? part.FileCount : 0;
                    results.Add(emptied
                        ? new CleanupPartResult(category.Kind, part.Id, part.SizeBytes, part.FileCount, [], [])
                        : new CleanupPartResult(category.Kind, part.Id, 0, 0, [], [(part.Folder, CleanupSkip.Other)]));
                    continue;
                }

                var gone = new List<string>();
                var skipped = new List<(string, CleanupSkip)>();
                long freed = 0;
                foreach (var file in part.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var (size, reason) = Delete(file.Path, category.AllowedRoots);
                    done += file.SizeBytes;
                    if (reason is { } why)
                    {
                        skipped.Add((file.Path, why));
                    }
                    else if (size is { } length)
                    {
                        gone.Add(file.Path);
                        freed += length;
                        reclaimed += length;
                        deleted++;
                    }

                    if (told.Elapsed > ProgressPace)
                    {
                        told.Restart();
                        progress?.Report(new CleanupProgress(category.Kind, part.Id, done, reclaimed, deleted));
                    }
                }

                results.Add(new CleanupPartResult(category.Kind, part.Id, freed, gone.Count, gone, skipped));
            }
        }

        return new CleanupResult(results);
    }

    /// <returns>The size of the deleted file, or why it is still there. Neither when it was gone already.</returns>
    private static (long? Size, CleanupSkip? Reason) Delete(string path, IReadOnlyList<string> roots)
    {
        if (!IsUnderAllowedRoot(path, roots))
        {
            return (null, CleanupSkip.Other);
        }

        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return (null, null);
            }

            if ((info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            {
                return (null, CleanupSkip.Other);
            }

            var length = info.Length;
            info.Delete();
            return (length, null);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, CleanupSkip.NoPermission);
        }
        catch (IOException exception)
        {
            // Sharing and lock violations.
            return (null, (exception.HResult & 0xFFFF) is 32 or 33 ? CleanupSkip.InUse : CleanupSkip.Other);
        }
    }

    public static bool IsUnderAllowedRoot(string candidate, IReadOnlyList<string> roots)
    {
        var fullCandidate = Path.GetFullPath(candidate);
        return roots.Any(root => fullCandidate.StartsWith(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase));
    }
}

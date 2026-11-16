using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace ControlCenter.App.Services;

public enum CleanupCategoryKind
{
    UserTemporaryFiles,
    WindowsTemporaryFiles,
    ThumbnailCache,
    RecycleBin,
    CrashDumpsAndLogs
}

public sealed record CleanupCategoryScan(
    CleanupCategoryKind Kind,
    long FileCount,
    long SizeBytes,
    IReadOnlyList<string> Files,
    IReadOnlyList<string> AllowedRoots,
    bool IsRecycleBin = false);

public sealed record DiskCleanupScanResult(IReadOnlyList<CleanupCategoryScan> Categories);

public sealed record DiskCleanupResult(long ReclaimedBytes, long DeletedFiles, long SkippedFiles, bool RecycleBinCleaned);

public sealed record MemoryReliefResult(long AvailableMemoryIncrease, int TrimmedProcesses, bool StandbyListPurged);

/// <summary>Scans user-selected cleanup locations and invokes local Windows memory APIs.</summary>
public sealed class SystemMaintenanceService
{
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessQueryInformation = 0x0400;
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;
    private const uint RecycleBinNoConfirmation = 0x00000001;
    private const uint RecycleBinNoProgressUi = 0x00000002;
    private const uint RecycleBinNoSound = 0x00000004;

    private static readonly HashSet<string> ProtectedProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "MsMpEng",
        "SecurityHealthService", "Lumenox"
    };

    public Task<MemoryReliefResult> RelieveMemoryAsync(bool tryPurgeStandbyList, CancellationToken cancellationToken = default) =>
        Task.Run(() => RelieveMemory(tryPurgeStandbyList, cancellationToken), cancellationToken);

    public Task<DiskCleanupScanResult> ScanDiskCleanupAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => ScanDiskCleanup(cancellationToken), cancellationToken);

    public Task<DiskCleanupResult> CleanSelectedAsync(
        DiskCleanupScanResult scan,
        IReadOnlySet<CleanupCategoryKind> selectedCategories,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => CleanSelected(scan, selectedCategories, cancellationToken), cancellationToken);

    private static MemoryReliefResult RelieveMemory(bool tryPurgeStandbyList, CancellationToken cancellationToken)
    {
        var availableBefore = GetAvailablePhysicalMemory();
        var trimmedProcesses = 0;
        foreach (var process in Process.GetProcesses())
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (process)
            {
                string name;
                try
                {
                    if (process.Id <= 4 || process.Id == Environment.ProcessId)
                    {
                        continue;
                    }

                    name = process.ProcessName;
                    if (ProtectedProcessNames.Contains(name))
                    {
                        continue;
                    }
                }
                catch (InvalidOperationException)
                {
                    continue;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    continue;
                }

                using var handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, process.Id);
                if (handle.IsInvalid)
                {
                    continue;
                }

                var changed = EmptyWorkingSet(handle);
                changed |= SetProcessWorkingSetSizeEx(handle, nuint.MaxValue, nuint.MaxValue, 0);
                if (changed)
                {
                    trimmedProcesses++;
                }
            }
        }

        var standbyPurged = false;
        if (tryPurgeStandbyList && IsAdministrator())
        {
            var command = MemoryPurgeStandbyList;
            standbyPurged = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int)) >= 0;
        }

        cancellationToken.ThrowIfCancellationRequested();
        Thread.Sleep(180);
        var availableAfter = GetAvailablePhysicalMemory();
        var increase = availableAfter >= availableBefore
            ? checked((long)Math.Min(availableAfter - availableBefore, (ulong)long.MaxValue))
            : 0;
        return new MemoryReliefResult(increase, trimmedProcesses, standbyPurged);
    }

    private static DiskCleanupScanResult ScanDiskCleanup(CancellationToken cancellationToken)
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        var specifications = new[]
        {
            (CleanupCategoryKind.UserTemporaryFiles, new[] { Path.GetTempPath() }, (Func<string, bool>?)null, false),
            (CleanupCategoryKind.WindowsTemporaryFiles, new[] { Path.Combine(windows, "Temp") }, (Func<string, bool>?)null, false),
            (CleanupCategoryKind.ThumbnailCache, new[] { Path.Combine(localAppData, "Microsoft", "Windows", "Explorer") }, (Func<string, bool>?)((path) => Path.GetFileName(path).StartsWith("thumbcache_", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".db", StringComparison.OrdinalIgnoreCase)), false),
            (CleanupCategoryKind.RecycleBin, Array.Empty<string>(), (Func<string, bool>?)null, true),
            (CleanupCategoryKind.CrashDumpsAndLogs, new[]
            {
                Path.Combine(localAppData, "CrashDumps"),
                Path.Combine(localAppData, "Microsoft", "Windows", "WER"),
                Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportQueue"),
                Path.Combine(programData, "Microsoft", "Windows", "WER", "ReportArchive")
            }, (Func<string, bool>?)null, false)
        };

        var results = new List<CleanupCategoryScan>(specifications.Length);
        foreach (var (kind, roots, filter, isRecycleBin) in specifications)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (isRecycleBin)
            {
                var info = QueryRecycleBin();
                results.Add(new CleanupCategoryScan(kind, Math.Max(0, info.ItemCount), Math.Max(0, info.SizeBytes), Array.Empty<string>(), Array.Empty<string>(), true));
                continue;
            }

            var files = new List<string>();
            long size = 0;
            var allowedRoots = roots
                .Where(static root => !string.IsNullOrWhiteSpace(root))
                .Select(static root => root!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            foreach (var root in allowedRoots)
            {
                ScanDirectory(root, filter, files, ref size, cancellationToken);
            }

            results.Add(new CleanupCategoryScan(kind, files.Count, size, files, allowedRoots, false));
        }

        return new DiskCleanupScanResult(results);
    }

    private static void ScanDirectory(string root, Func<string, bool>? filter, List<string> files, ref long size, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(root))
        {
            return;
        }

        var pending = new Stack<string>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = pending.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(directory).ToArray();
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                FileAttributes attributes;
                try
                {
                    attributes = File.GetAttributes(entry);
                }
                catch (UnauthorizedAccessException)
                {
                    continue;
                }
                catch (IOException)
                {
                    continue;
                }
                catch (System.Security.SecurityException)
                {
                    continue;
                }

                if ((attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    pending.Push(entry);
                    continue;
                }

                if (filter is not null && !filter(entry))
                {
                    continue;
                }

                try
                {
                    var length = new FileInfo(entry).Length;
                    files.Add(entry);
                    size = checked(size + length);
                }
                catch (UnauthorizedAccessException)
                {
                    // Files that cannot be measured are not included as candidates.
                }
                catch (IOException)
                {
                    // A file may disappear or become locked while the scan is running.
                }
                catch (OverflowException)
                {
                    size = long.MaxValue;
                    files.Add(entry);
                }
            }
        }
    }

    private static DiskCleanupResult CleanSelected(
        DiskCleanupScanResult scan,
        IReadOnlySet<CleanupCategoryKind> selectedCategories,
        CancellationToken cancellationToken)
    {
        long reclaimed = 0;
        long deletedFiles = 0;
        long skippedFiles = 0;
        var recycleBinCleaned = false;

        foreach (var category in scan.Categories.Where(category => selectedCategories.Contains(category.Kind)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (category.IsRecycleBin)
            {
                var before = QueryRecycleBin();
                var result = SHEmptyRecycleBin(IntPtr.Zero, null, RecycleBinNoConfirmation | RecycleBinNoProgressUi | RecycleBinNoSound);
                if (result >= 0)
                {
                    var after = QueryRecycleBin();
                    reclaimed = checked(reclaimed + Math.Max(0, before.SizeBytes - after.SizeBytes));
                    deletedFiles = checked(deletedFiles + Math.Max(0, before.ItemCount - after.ItemCount));
                    recycleBinCleaned = true;
                }
                else
                {
                    skippedFiles = checked(skippedFiles + Math.Max(1, category.FileCount));
                }

                continue;
            }

            foreach (var path in category.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!IsUnderAllowedRoot(path, category.AllowedRoots))
                {
                    skippedFiles++;
                    continue;
                }

                try
                {
                    var attributes = File.GetAttributes(path);
                    if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    {
                        skippedFiles++;
                        continue;
                    }

                    var length = new FileInfo(path).Length;
                    File.Delete(path);
                    deletedFiles++;
                    reclaimed = checked(reclaimed + length);
                }
                catch (FileNotFoundException)
                {
                    // It was removed after the scan.
                }
                catch (DirectoryNotFoundException)
                {
                    // Its directory was removed after the scan.
                }
                catch (UnauthorizedAccessException)
                {
                    skippedFiles++;
                }
                catch (IOException)
                {
                    skippedFiles++;
                }
                catch (System.Security.SecurityException)
                {
                    skippedFiles++;
                }
            }
        }

        return new DiskCleanupResult(reclaimed, deletedFiles, skippedFiles, recycleBinCleaned);
    }

    private static bool IsUnderAllowedRoot(string candidate, IReadOnlyList<string> roots)
    {
        try
        {
            var fullCandidate = Path.GetFullPath(candidate);
            foreach (var root in roots)
            {
                if (string.IsNullOrWhiteSpace(root))
                {
                    continue;
                }

                var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    + Path.DirectorySeparatorChar;
                if (fullCandidate.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (PathTooLongException)
        {
            return false;
        }

        return false;
    }

    private static (long ItemCount, long SizeBytes) QueryRecycleBin()
    {
        var info = new RecycleBinInfo { Size = (uint)Marshal.SizeOf<RecycleBinInfo>() };
        var result = SHQueryRecycleBin(null, ref info);
        return result >= 0 ? (info.ItemCount, info.SizeBytes) : (0, 0);
    }

    private static ulong GetAvailablePhysicalMemory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        if (!GlobalMemoryStatusEx(status))
        {
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        return status.AvailablePhysical;
    }

    private static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    [StructLayout(LayoutKind.Sequential)]
    private sealed class MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo
    {
        public uint Size;
        public long ItemCount;
        public long SizeBytes;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(SafeProcessHandle process, nuint minimumWorkingSetSize, nuint maximumWorkingSetSize, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int systemInformationClass, ref int systemInformation, int systemInformationLength);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref RecycleBinInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr owner, string? rootPath, uint flags);
}

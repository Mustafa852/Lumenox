using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Infrastructure;

/// <summary>Programs with what they use right now, measured between two samples.</summary>
public sealed class ProcessService : IProcessService, IDisposable
{
    private readonly object _gate = new();
    private readonly string _windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
    private readonly Dictionary<string, (string? Title, string? Maker)> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The priority each program had before the user slowed it down.</summary>
    private readonly Dictionary<(int Id, long Started), ProcessPriorityClass> _slowed = [];
    private Dictionary<(int Id, long Started), Known> _known = [];
    private GpuUsage? _gpu;
    private long _sampledAt;

    private sealed record Known(string? Path, long Busy, long Transferred);

    private sealed class Sum
    {
        public readonly List<int> Ids = [];
        public long Memory;
        public long Transferred;
        public double Cpu;
        public double Gpu;
        public bool InSession;
        public bool HasWindow;
        public bool IsSlowed;
        public string? Path;
    }

    public Task<IReadOnlyList<ProcessGroup>> SampleAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<ProcessGroup>>(() => Sample(cancellationToken), cancellationToken);

    public Task<int> EndAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default) =>
        ForEachAsync(processIds, process =>
        {
            process.Kill();
            return true;
        }, cancellationToken);

    public Task<int> CloseAsync(IReadOnlyList<int> processIds, CancellationToken cancellationToken = default) =>
        ForEachAsync(processIds, process => process.CloseMainWindow(), cancellationToken);

    public Task<int> SlowDownAsync(IReadOnlyList<int> processIds, bool slow, CancellationToken cancellationToken = default) =>
        ForEachAsync(processIds, process =>
        {
            var key = (process.Id, process.StartTime.ToFileTime());
            lock (_gate)
            {
                if (slow)
                {
                    var before = process.PriorityClass;
                    if (before is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal)
                    {
                        return false;
                    }

                    process.PriorityClass = ProcessPriorityClass.BelowNormal;
                    _slowed[key] = before;
                    return true;
                }

                if (!_slowed.Remove(key, out var original))
                {
                    return false;
                }

                process.PriorityClass = original;
                return true;
            }
        }, cancellationToken);

    public void Dispose() => _gpu?.Dispose();

    /// <returns>For how many processes it worked.</returns>
    private static Task<int> ForEachAsync(IReadOnlyList<int> processIds, Func<Process, bool> action, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            var done = 0;
            using var self = Process.GetCurrentProcess();
            foreach (var id in processIds)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (id <= 4 || id == self.Id)
                {
                    continue;
                }

                try
                {
                    using var process = Process.GetProcessById(id);
                    // Services run in another session; they are not a task for this list.
                    if (process.SessionId == self.SessionId && !ProtectedProcesses.Contains(process.ProcessName) && action(process))
                    {
                        done++;
                    }
                }
                catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
                {
                    // Already gone, or Windows does not allow it.
                }
            }

            return done;
        }, cancellationToken);

    private ProcessGroup[] Sample(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            var now = Stopwatch.GetTimestamp();
            var elapsed = _sampledAt == 0 ? 0 : Stopwatch.GetElapsedTime(_sampledAt, now).TotalSeconds;
            _gpu ??= new GpuUsage();
            var gpu = _gpu.Read();
            var windows = WindowOwners();
            var known = new Dictionary<(int, long), Known>();
            var groups = new Dictionary<string, Sum>(StringComparer.OrdinalIgnoreCase);
            var session = CurrentSession();
            foreach (var item in ProcessTable.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (item.Id <= 4)
                {
                    continue;
                }

                var key = (item.Id, item.Started);
                _known.TryGetValue(key, out var before);
                var path = before is null ? PathOf(item.Id) : before.Path;
                known[key] = new Known(path, item.Busy, item.Transferred);
                if (!groups.TryGetValue(item.Name, out var sum))
                {
                    groups[item.Name] = sum = new Sum();
                }

                sum.Ids.Add(item.Id);
                sum.Memory += item.Memory;
                sum.Path ??= path;
                sum.InSession |= item.Session == session;
                sum.HasWindow |= windows.Contains(item.Id);
                sum.IsSlowed |= _slowed.ContainsKey(key);
                sum.Gpu += gpu.GetValueOrDefault(item.Id);
                if (before is not null && elapsed > 0)
                {
                    sum.Cpu += Math.Max(0, item.Busy - before.Busy) / 1e7 / elapsed / Environment.ProcessorCount * 100;
                    sum.Transferred += Math.Max(0, item.Transferred - before.Transferred);
                }
            }

            foreach (var gone in _slowed.Keys.Where(key => !known.ContainsKey(key)).ToArray())
            {
                _slowed.Remove(gone);
            }

            _known = known;
            _sampledAt = now;
            return groups.Select(pair =>
            {
                var (title, maker) = pair.Value.Path is { } path ? Describe(path) : default;
                return new ProcessGroup(pair.Key, pair.Value.Ids, pair.Value.Memory, Math.Clamp(pair.Value.Cpu, 0, 100), pair.Value.InSession)
                {
                    Path = pair.Value.Path,
                    Title = title,
                    Maker = maker,
                    GpuPercent = Math.Clamp(pair.Value.Gpu, 0, 100),
                    TransferPerSecond = elapsed > 0 ? pair.Value.Transferred / elapsed : 0,
                    IsSlowed = pair.Value.IsSlowed,
                    Kind = ProtectedProcesses.Contains(pair.Key) && !pair.Key.Equals("Lumenox", StringComparison.OrdinalIgnoreCase) ? ProcessKind.Windows
                        : pair.Value.HasWindow ? ProcessKind.App
                        : pair.Value.Path is { } file ? file.StartsWith(_windows, StringComparison.OrdinalIgnoreCase) ? ProcessKind.Windows : ProcessKind.Background
                        : pair.Value.InSession ? ProcessKind.Background : ProcessKind.Windows
                };
            }).ToArray();
        }
    }

    private (string? Title, string? Maker) Describe(string path)
    {
        if (_files.TryGetValue(path, out var known))
        {
            return known;
        }

        try
        {
            var info = FileVersionInfo.GetVersionInfo(path);
            static string? Clean(string? text) => text?.Trim() is { Length: > 0 } value ? value : null;
            known = (Clean(info.FileDescription) ?? Clean(info.ProductName), Clean(info.CompanyName));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            known = default;
        }

        return _files[path] = known;
    }

    private static int CurrentSession()
    {
        using var self = Process.GetCurrentProcess();
        return self.SessionId;
    }

    private static string? PathOf(int id)
    {
        const uint queryLimited = 0x1000;
        var process = OpenProcess(queryLimited, false, id);
        if (process == 0)
        {
            return null;
        }

        try
        {
            var text = new StringBuilder(1024);
            var length = text.Capacity;
            return QueryFullProcessImageName(process, 0, text, ref length) ? text.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    /// <summary>The programs the user can see: those with a window of their own that has a title.</summary>
    private static HashSet<int> WindowOwners()
    {
        const int owner = 4, cloaked = 14;
        var found = new HashSet<int>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindow(window, owner) == 0 && GetWindowTextLength(window) > 0
                && (DwmGetWindowAttribute(window, cloaked, out var hidden, sizeof(int)) != 0 || hidden == 0))
            {
                _ = GetWindowThreadProcessId(window, out var id);
                found.Add(id);
            }

            return true;
        }, 0);
        return found;
    }

    private delegate bool WindowVisitor(nint window, nint data);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowVisitor visitor, nint data);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, int command);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder name, ref int size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}

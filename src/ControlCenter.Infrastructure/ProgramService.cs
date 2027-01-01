using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Infrastructure;

/// <summary>Finds the user's own running programs and closes the chosen ones, politely where that is possible.</summary>
public sealed class ProgramService : IProgramService
{
    private const uint QueryLimitedInformation = 0x1000;
    private const uint CloseMessage = 0x0010;
    private const int Cloaked = 14;
    private const uint Owner = 4;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(6);

    public Task<IReadOnlyList<OpenProgram>> ListAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        using var self = Process.GetCurrentProcess();
        var windows = Windows();
        var system = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + Path.DirectorySeparatorChar;
        var running = new List<(string Name, string Path, int Id, long Memory)>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (process.SessionId == self.SessionId && process.Id != self.Id && ProtectedProcesses.MaySuggest(process.ProcessName)
                        && PathOf(process.Id) is { } path && !path.StartsWith(system, StringComparison.OrdinalIgnoreCase))
                    {
                        running.Add((process.ProcessName, path, process.Id, process.WorkingSet64));
                    }
                }
                catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
                {
                    // It has just ended.
                }
            }
        }

        return (IReadOnlyList<OpenProgram>)running
            .GroupBy(item => item.Path, StringComparer.OrdinalIgnoreCase)
            .Select(group => new OpenProgram(group.First().Name, TitleOf(group.Key, group.First().Name), group.Key,
                group.Select(item => item.Id).ToArray(), group.Sum(item => item.Memory), group.Any(item => windows.ContainsKey(item.Id))))
            .OrderByDescending(program => program.MemoryBytes)
            .ToArray();
    }, cancellationToken);

    public async Task<IReadOnlyDictionary<OpenProgram, CloseOutcome>> CloseAsync(
        IReadOnlyList<OpenProgram> programs, CancellationToken cancellationToken = default)
    {
        var outcomes = new Dictionary<OpenProgram, CloseOutcome>();
        var asked = new List<OpenProgram>();
        foreach (var program in programs)
        {
            var open = Windows();
            var targets = Alive(program).Where(open.ContainsKey).SelectMany(id => open[id]).ToArray();
            if (targets.Length > 0)
            {
                // A program running as administrator does not take messages from one that is not.
                if (targets.Count(window => PostMessage(window, CloseMessage, 0, 0)) == 0)
                {
                    outcomes[program] = CloseOutcome.Refused;
                }
                else
                {
                    asked.Add(program);
                }
            }
            else if (program.HasWindow)
            {
                // Its window went away since the list was shown. Nobody agreed to ending it by force.
                outcomes[program] = Alive(program).Any() ? CloseOutcome.InBackground : CloseOutcome.Closed;
            }
            else
            {
                outcomes[program] = End(program);
            }
        }

        var limit = Stopwatch.StartNew();
        while (limit.Elapsed < Patience && asked.Any(program => Alive(program).Any()))
        {
            await Task.Delay(300, cancellationToken);
        }

        var left = Windows();
        foreach (var program in asked)
        {
            var alive = Alive(program).ToArray();
            outcomes[program] = alive.Length == 0 ? CloseOutcome.Closed
                : alive.Any(left.ContainsKey) ? CloseOutcome.StillOpen
                : CloseOutcome.InBackground;
        }

        return outcomes;
    }

    private static CloseOutcome End(OpenProgram program)
    {
        foreach (var id in Alive(program))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                process.Kill();
                process.WaitForExit(2000);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // Already gone, or Windows does not allow it; the check below tells which.
            }
        }

        return Alive(program).Any() ? CloseOutcome.Refused : CloseOutcome.Closed;
    }

    /// <summary>Windows reuses process numbers, so the file is compared again.</summary>
    private static IEnumerable<int> Alive(OpenProgram program) =>
        program.ProcessIds.Where(id => string.Equals(PathOf(id), program.Path, StringComparison.OrdinalIgnoreCase)).ToArray();

    private static string TitleOf(string path, string name)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim() is { Length: > 0 } title ? title : name;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return name;
        }
    }

    internal static string? PathOf(int id)
    {
        var handle = OpenProcess(QueryLimitedInformation, false, id);
        if (handle == 0)
        {
            return null;
        }

        try
        {
            // An ended process keeps its number for as long as somebody holds on to it.
            const uint stillActive = 259;
            var path = new StringBuilder(1024);
            var length = path.Capacity;
            return GetExitCodeProcess(handle, out var code) && code == stillActive && QueryFullProcessImageName(handle, 0, path, ref length)
                ? path.ToString()
                : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>The windows a user would recognise, by process.</summary>
    private static Dictionary<int, List<nint>> Windows()
    {
        var found = new Dictionary<int, List<nint>>();
        EnumWindows((window, _) =>
        {
            if (IsWindowVisible(window) && GetWindow(window, Owner) == 0 && GetWindowTextLength(window) > 0
                && (DwmGetWindowAttribute(window, Cloaked, out var cloaked, sizeof(int)) != 0 || cloaked == 0))
            {
                GetWindowThreadProcessId(window, out var id);
                if (!found.TryGetValue(id, out var windows))
                {
                    found[id] = windows = new List<nint>();
                }

                windows.Add(window);
            }

            return true;
        }, 0);
        return found;
    }

    private delegate bool WindowCallback(nint window, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(WindowCallback callback, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(nint window);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint window, uint relation);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out int processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool PostMessage(nint window, uint message, nint wide, nint large);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageName(nint process, int flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetExitCodeProcess(nint process, out uint code);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}

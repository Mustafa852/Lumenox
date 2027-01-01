using System.IO;
using System.Runtime.InteropServices;

namespace ControlCenter.App.Platform;

/// <summary>
/// Is told by Windows when another window comes to the front, and passes on which program the user left.
/// It reads the name of the program and nothing else; no keys, no titles, and nothing is loaded into a game.
/// </summary>
public sealed class FocusWatcher : IDisposable
{
    private const uint Foreground = 3;
    private const uint QueryLimitedInformation = 0x1000;
    private const uint StillActive = 259;
    private readonly Action<string> _left;
    private readonly WinEventProc _callback;
    private readonly nint _hook;
    private uint _current;

    /// <param name="left">Gets the file name of the program, on the thread that created the watcher.</param>
    public FocusWatcher(Action<string> left)
    {
        _left = left;
        // Kept in a field: Windows calls it for as long as the hook exists.
        _callback = OnForeground;
        _hook = SetWinEventHook(Foreground, Foreground, 0, _callback, 0, 0, 0);
        _ = GetWindowThreadProcessId(GetForegroundWindow(), out _current);
    }

    public bool IsWatching => _hook != 0;

    public void Dispose()
    {
        if (_hook != 0)
        {
            UnhookWinEvent(_hook);
        }
    }

    private void OnForeground(nint hook, uint kind, nint window, int item, int child, uint thread, uint time)
    {
        _ = GetWindowThreadProcessId(window, out var next);
        var previous = _current;
        if (next == 0 || next == previous)
        {
            return;
        }

        _current = next;
        // The window of a program that has ended is gone for another reason, and so is one that a crash report covers.
        if (previous != 0 && NameOf(previous) is { } program
            && NameOf(next) is var name && name?.Contains("crash", StringComparison.OrdinalIgnoreCase) != true
            && name?.StartsWith("WerFault", StringComparison.OrdinalIgnoreCase) != true)
        {
            _left(program);
        }
    }

    /// <summary>Null when the program has ended or Windows does not say.</summary>
    private static string? NameOf(uint processId)
    {
        var process = OpenProcess(QueryLimitedInformation, false, processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            var path = new char[1024];
            var length = (uint)path.Length;
            return GetExitCodeProcess(process, out var code) && code == StillActive && QueryFullProcessImageName(process, 0, path, ref length)
                ? Path.GetFileName(new string(path, 0, (int)length)) : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private delegate void WinEventProc(nint hook, uint kind, nint window, int item, int child, uint thread, uint time);

    [DllImport("user32.dll")]
    private static extern nint SetWinEventHook(uint first, uint last, nint module, WinEventProc callback, uint process, uint thread, uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint process);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, uint process);

    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(nint process, out uint code);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
    private static extern bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] path, ref uint length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
}

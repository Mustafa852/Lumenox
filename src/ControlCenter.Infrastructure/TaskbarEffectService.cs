using System.Runtime.InteropServices;
using System.Text;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Tweaks;
using ControlCenter.Core.Localization;

namespace ControlCenter.Infrastructure;

/// <summary>
/// Gives the taskbar an acrylic look. Explorer drops the effect now and then, so it is re-applied on a
/// timer while Lumenox runs.
/// </summary>
public sealed class TaskbarEffectService : ITaskbarEffectService, IDisposable
{
    private const uint AccentPolicyAttribute = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int AccentFlagsDrawAllBorders = 2;
    private const uint AcrylicGradientColor = 0xCC131A25;
    private const int MinimumAcrylicBuild = 18362;
    private const int MinimumSystemBackdropBuild = 22621;
    private const uint DwmSystemBackdropType = 38;
    private const int DwmBackdropTransientAcrylic = 3;

    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1.5);
    private readonly object _gate = new();
    private Timer? _timer;

    public bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumAcrylicBuild);

    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _timer is not null;
            }
        }
    }

    private static bool HasSystemBackdrop => OperatingSystem.IsWindowsVersionAtLeast(10, 0, MinimumSystemBackdropBuild);

    public TaskbarSnapshot Capture()
    {
        var accents = new Dictionary<string, AccentPolicyBackup>(StringComparer.OrdinalIgnoreCase);
        var backdrops = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var taskbars = FindTaskbars();
        if (taskbars.Count == 0)
        {
            throw new InvalidOperationException(Localizer.Instance["Error.TaskbarMissing"]);
        }

        foreach (var (window, key) in taskbars)
        {
            if (!TryGetAccent(window, out var policy))
            {
                throw new NotSupportedException(Localizer.Instance["Error.TaskbarRead"]);
            }

            accents[key] = new AccentPolicyBackup(policy.AccentState, policy.AccentFlags, policy.GradientColor, policy.AnimationId);
        }

        if (HasSystemBackdrop)
        {
            foreach (var (window, key) in FindBackdropTargets(taskbars))
            {
                if (DwmGetWindowAttribute(window, DwmSystemBackdropType, out var backdrop, sizeof(int)) >= 0)
                {
                    backdrops[key] = backdrop;
                }
            }
        }

        return new TaskbarSnapshot(accents, backdrops);
    }

    public void Apply()
    {
        var taskbars = FindTaskbars();
        if (taskbars.Count == 0)
        {
            throw new InvalidOperationException(Localizer.Instance["Error.TaskbarMissing"]);
        }

        var acrylic = Acrylic();
        foreach (var (window, _) in taskbars)
        {
            if (!TrySetAccent(window, acrylic))
            {
                throw new InvalidOperationException("Windows Explorer did not accept the taskbar effect.");
            }
        }

        ApplyBackdrops(taskbars);
        StartTimer();
    }

    public void Restore(TaskbarSnapshot snapshot)
    {
        StopTimer();
        var taskbars = FindTaskbars();
        foreach (var (window, key) in taskbars)
        {
            // Backups from early 1.x builds are keyed by window class alone.
            var className = key[..key.IndexOf('#')];
            if (snapshot.AccentPolicies.TryGetValue(key, out var saved) || snapshot.AccentPolicies.TryGetValue(className, out saved))
            {
                TrySetAccent(window, new AccentPolicy
                {
                    AccentState = saved.AccentState,
                    AccentFlags = saved.AccentFlags,
                    GradientColor = saved.GradientColor,
                    AnimationId = saved.AnimationId
                });
            }
        }

        if (!HasSystemBackdrop)
        {
            return;
        }

        foreach (var (window, key) in FindBackdropTargets(taskbars))
        {
            if (snapshot.DwmBackdropPolicies.TryGetValue(key, out var saved))
            {
                DwmSetWindowAttribute(window, DwmSystemBackdropType, ref saved, sizeof(int));
            }
        }
    }

    public void Resume()
    {
        if (IsSupported)
        {
            StartTimer();
        }
    }

    public void Dispose() => StopTimer();

    private void StartTimer()
    {
        lock (_gate)
        {
            _timer ??= new Timer(_ => Refresh(), null, TimeSpan.Zero, RefreshInterval);
        }
    }

    private void StopTimer()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    private void Refresh()
    {
        // Holding the lock means a restore can never be overwritten by a late refresh.
        lock (_gate)
        {
            if (_timer is null)
            {
                return;
            }

            try
            {
                var taskbars = FindTaskbars();
                foreach (var (window, _) in taskbars)
                {
                    if (TryGetAccent(window, out var current) &&
                        (current.AccentState != AccentEnableAcrylicBlurBehind || current.GradientColor != AcrylicGradientColor))
                    {
                        TrySetAccent(window, Acrylic());
                    }
                }

                ApplyBackdrops(taskbars);
            }
            catch (Exception exception) when (exception is ArgumentException or ExternalException)
            {
                // Taskbar windows disappear briefly while Explorer restarts; the next tick retries.
            }
        }
    }

    private static void ApplyBackdrops(IReadOnlyList<(IntPtr Window, string Key)> taskbars)
    {
        if (!HasSystemBackdrop)
        {
            return;
        }

        foreach (var (window, _) in FindBackdropTargets(taskbars))
        {
            var backdrop = DwmBackdropTransientAcrylic;
            DwmSetWindowAttribute(window, DwmSystemBackdropType, ref backdrop, sizeof(int));
        }
    }

    private static AccentPolicy Acrylic() => new()
    {
        AccentState = AccentEnableAcrylicBlurBehind,
        AccentFlags = AccentFlagsDrawAllBorders,
        GradientColor = AcrylicGradientColor
    };

    private static List<(IntPtr Window, string Key)> FindTaskbars()
    {
        var found = new List<(IntPtr, string)>();
        var ordinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        EnumWindows((window, _) =>
        {
            var name = ClassName(window);
            if (name is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                ordinals.TryGetValue(name, out var ordinal);
                ordinals[name] = ordinal + 1;
                found.Add((window, $"{name}#{ordinal}"));
            }

            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static List<(IntPtr Window, string Key)> FindBackdropTargets(IReadOnlyList<(IntPtr Window, string Key)> taskbars)
    {
        var targets = new List<(IntPtr, string)>();
        foreach (var (taskbar, taskbarKey) in taskbars)
        {
            targets.Add((taskbar, taskbarKey));
            var ordinals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            EnumChildWindows(taskbar, (window, _) =>
            {
                var name = ClassName(window);
                if (name.Contains("Xaml", StringComparison.OrdinalIgnoreCase) || name.Contains("Composition", StringComparison.OrdinalIgnoreCase))
                {
                    ordinals.TryGetValue(name, out var ordinal);
                    ordinals[name] = ordinal + 1;
                    targets.Add((window, $"{taskbarKey}|{name}#{ordinal}"));
                }

                return true;
            }, IntPtr.Zero);
        }

        return targets;
    }

    private static string ClassName(IntPtr window)
    {
        var name = new StringBuilder(128);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    private static bool TryGetAccent(IntPtr window, out AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            var data = new CompositionAttributeData { Attribute = AccentPolicyAttribute, Data = buffer, SizeOfData = size };
            var read = GetWindowCompositionAttribute(window, ref data);
            policy = read ? Marshal.PtrToStructure<AccentPolicy>(buffer) : default;
            return read;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static bool TrySetAccent(IntPtr window, AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, buffer, false);
            var data = new CompositionAttributeData { Attribute = AccentPolicyAttribute, Data = buffer, SizeOfData = size };
            return SetWindowCompositionAttribute(window, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionAttributeData
    {
        public uint Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maximumCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowCompositionAttribute(IntPtr window, ref CompositionAttributeData data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(IntPtr window, ref CompositionAttributeData data);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, uint attribute, ref int value, int size);
}

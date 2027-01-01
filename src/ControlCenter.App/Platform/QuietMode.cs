using System.Runtime;
using System.Runtime.InteropServices;

namespace ControlCenter.App.Platform;

/// <summary>Makes Lumenox step back while it only sits next to the clock, so that a game gets the processor and the memory first.</summary>
public static class QuietMode
{
    private const int MemoryPriority = 0;
    private const int PowerThrottling = 4;
    private const uint LowMemoryPriority = 2;
    private const uint NormalMemoryPriority = 5;

    public static void Enter()
    {
        Set(true);
        // The pages that were open leave a lot behind; give it back instead of waiting for the next collection.
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }

    public static void Leave() => Set(false);

    /// <summary>Older versions of Windows refuse some of this, which does no harm.</summary>
    private static void Set(bool quiet)
    {
        var process = GetCurrentProcess();
        // Runs on the efficient cores and at a lower speed. Mask 0 leaves the decision to Windows again.
        var throttling = new Throttling { Version = 1, ControlMask = quiet ? 1u : 0u, StateMask = quiet ? 1u : 0u };
        SetProcessInformation(process, PowerThrottling, ref throttling, (uint)Marshal.SizeOf<Throttling>());
        var priority = quiet ? LowMemoryPriority : NormalMemoryPriority;
        SetProcessInformation(process, MemoryPriority, ref priority, sizeof(uint));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Throttling
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll")]
    private static extern nint GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(nint process, nint minimum, nint maximum);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(nint process, int kind, ref Throttling value, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(nint process, int kind, ref uint value, uint size);
}

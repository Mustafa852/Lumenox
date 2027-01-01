using System.Runtime.InteropServices;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Infrastructure;

/// <summary>Asks the graphics kernel whether the card can schedule its own work and whether it does.</summary>
public static class GpuSchedulingReader
{
    private const int Wddm27Capabilities = 70;
    private const int Supported = 1;
    private const int Enabled = 2;

    /// <summary>Null when Windows does not answer.</summary>
    public static GpuScheduling? Read()
    {
        try
        {
            var request = new AdapterList();
            if (D3DKMTEnumAdapters2(ref request) != 0 || request.Count == 0)
            {
                return null;
            }

            var adapters = new Adapter[request.Count];
            var pinned = GCHandle.Alloc(adapters, GCHandleType.Pinned);
            try
            {
                request.Adapters = pinned.AddrOfPinnedObject();
                if (D3DKMTEnumAdapters2(ref request) != 0)
                {
                    return null;
                }
            }
            finally
            {
                pinned.Free();
            }

            var answered = false;
            var capabilities = 0;
            foreach (var adapter in adapters.Take((int)request.Count))
            {
                if (Query(adapter.Handle) is { } answer)
                {
                    answered = true;
                    capabilities |= answer;
                }

                var close = adapter.Handle;
                _ = D3DKMTCloseAdapter(ref close);
            }

            return answered ? new GpuScheduling((capabilities & Supported) != 0, (capabilities & Enabled) != 0) : null;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static int? Query(uint adapter)
    {
        var data = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(data, 0);
            var query = new AdapterQuery { Handle = adapter, Type = Wddm27Capabilities, Data = data, Size = sizeof(int) };
            return D3DKMTQueryAdapterInfo(ref query) == 0 ? Marshal.ReadInt32(data) : null;
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Adapter
    {
        public uint Handle;
        public uint LuidLow;
        public int LuidHigh;
        public uint Sources;
        public int PrecisePresent;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterList
    {
        public uint Count;
        public nint Adapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterQuery
    {
        public uint Handle;
        public int Type;
        public nint Data;
        public uint Size;
    }

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTEnumAdapters2(ref AdapterList list);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTQueryAdapterInfo(ref AdapterQuery query);

    [DllImport("gdi32.dll")]
    private static extern int D3DKMTCloseAdapter(ref uint handle);
}

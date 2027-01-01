using System.Globalization;
using System.Runtime.InteropServices;

namespace ControlCenter.Infrastructure;

/// <summary>How much of the graphics card each process uses, from the counters behind Task Manager.</summary>
internal sealed class GpuUsage : IDisposable
{
    private const uint FormatDouble = 0x200;
    private const uint MoreData = 0x800007D2;
    private nint _query;
    private nint _counter;

    public GpuUsage()
    {
        if (PdhOpenQuery(null, 0, out _query) != 0)
        {
            _query = 0;
        }
        else if (PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", 0, out _counter) != 0)
        {
            Dispose();
        }
    }

    /// <summary>Per process the busiest engine, such as 3D or video. Empty when Windows does not count.</summary>
    public Dictionary<int, double> Read()
    {
        var result = new Dictionary<int, double>();
        // The first reading only sets the starting point.
        if (_query == 0 || PdhCollectQueryData(_query) != 0)
        {
            return result;
        }

        uint size = 0, count = 0;
        if (PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, ref count, 0) != MoreData)
        {
            return result;
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (PdhGetFormattedCounterArray(_counter, FormatDouble, ref size, ref count, buffer) != 0)
            {
                return result;
            }

            var engines = new Dictionary<(int, string), double>();
            for (var i = 0; i < count; i++)
            {
                // A name, a status and a value, 24 bytes each.
                var item = buffer + i * 24;
                var status = Marshal.ReadInt32(item, 8);
                var value = BitConverter.Int64BitsToDouble(Marshal.ReadInt64(item, 16));
                if (status is 0 or 1 && value > 0 && Marshal.PtrToStringUni(Marshal.ReadIntPtr(item)) is { } name && Parse(name) is { } key)
                {
                    engines[key] = engines.GetValueOrDefault(key) + value;
                }
            }

            foreach (var ((id, _), value) in engines)
            {
                result[id] = Math.Max(result.GetValueOrDefault(id), value);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return result;
    }

    public void Dispose()
    {
        if (_query != 0)
        {
            _ = PdhCloseQuery(_query);
            _query = 0;
        }
    }

    /// <summary>"pid_1234_luid_0x0_0x1_phys_0_eng_0_engtype_3D" holds the process and the kind of work.</summary>
    internal static (int Id, string Engine)? Parse(string name)
    {
        var parts = name.Split('_');
        var engine = name.IndexOf("engtype_", StringComparison.Ordinal);
        return parts.Length > 1 && parts[0] == "pid" && engine > 0 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? (id, name[engine..])
            : null;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQuery(string? source, nint data, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode, EntryPoint = "PdhAddEnglishCounterW")]
    private static extern uint PdhAddEnglishCounter(nint query, string path, nint data, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", EntryPoint = "PdhGetFormattedCounterArrayW")]
    private static extern uint PdhGetFormattedCounterArray(nint counter, uint format, ref uint size, ref uint count, nint items);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);
}

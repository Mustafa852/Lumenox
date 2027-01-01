using System.Runtime.InteropServices;

namespace ControlCenter.Infrastructure;

/// <param name="Started">When it began; with the id it names a process for good.</param>
/// <param name="Busy">Processor time so far, in units of 100 ns.</param>
/// <param name="Memory">What only this process holds, as in Task Manager.</param>
/// <param name="Transferred">Bytes read and written so far.</param>
internal readonly record struct ProcessRow(int Id, string Name, int Session, long Started, long Busy, long Memory, long Transferred);

/// <summary>Every running process in a single question to Windows, including the ones that may not be opened.</summary>
internal static class ProcessTable
{
    private const int SystemProcessInformation = 5;
    private const int TooSmall = unchecked((int)0xC0000004);

    public static List<ProcessRow> Read()
    {
        var size = 1 << 20;
        while (true)
        {
            var buffer = Marshal.AllocHGlobal(size);
            try
            {
                var status = NtQuerySystemInformation(SystemProcessInformation, buffer, size, out var needed);
                if (status == TooSmall)
                {
                    // A little more, because the list may have grown by the next try.
                    size = Math.Max(size * 2, needed + (64 << 10));
                    continue;
                }

                if (status != 0)
                {
                    throw new InvalidOperationException($"Windows did not list the processes (0x{status:X8}).");
                }

                return Parse(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    // Offsets of SYSTEM_PROCESS_INFORMATION on 64-bit Windows; Lumenox exists for nothing else.
    private static List<ProcessRow> Parse(nint buffer)
    {
        var rows = new List<ProcessRow>();
        for (var entry = buffer; ;)
        {
            var nameLength = (ushort)Marshal.ReadInt16(entry, 56) / 2;
            var name = nameLength > 0 ? Marshal.PtrToStringUni(Marshal.ReadIntPtr(entry, 64), nameLength) : string.Empty;
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^4];
            }

            rows.Add(new ProcessRow(
                (int)Marshal.ReadInt64(entry, 80),
                name,
                Marshal.ReadInt32(entry, 100),
                Marshal.ReadInt64(entry, 32),
                Marshal.ReadInt64(entry, 40) + Marshal.ReadInt64(entry, 48),
                Marshal.ReadInt64(entry, 8),
                Marshal.ReadInt64(entry, 232) + Marshal.ReadInt64(entry, 240)));
            var next = Marshal.ReadInt32(entry, 0);
            if (next == 0)
            {
                return rows;
            }

            entry += next;
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQuerySystemInformation(int kind, nint buffer, int size, out int needed);
}

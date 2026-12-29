using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using ControlCenter.Core.Abstractions;
using Microsoft.Win32.SafeHandles;

namespace ControlCenter.Infrastructure;

/// <summary>Trims process working sets and, when elevated, the standby list. No process is ended.</summary>
public sealed class MemoryService : IMemoryService
{
    private const uint ProcessSetQuota = 0x0100;
    private const uint ProcessQueryInformation = 0x0400;
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;

    private static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "smss", "csrss", "wininit", "winlogon", "services",
        "lsass", "svchost", "dwm", "fontdrvhost", "sihost", "explorer", "audiodg", "MsMpEng",
        "SecurityHealthService", "Lumenox"
    };

    public Task<MemoryReliefResult> RelieveAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Relieve(cancellationToken), cancellationToken);

    private static MemoryReliefResult Relieve(CancellationToken cancellationToken)
    {
        var before = AvailableMemory();
        var trimmed = 0;
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (process.Id <= 4 || process.Id == Environment.ProcessId || Protected.Contains(process.ProcessName))
                    {
                        continue;
                    }

                    using var handle = OpenProcess(ProcessSetQuota | ProcessQueryInformation, false, process.Id);
                    if (!handle.IsInvalid && EmptyWorkingSet(handle))
                    {
                        trimmed++;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
                {
                    // The process ended or does not allow access.
                }
            }
        }

        var purged = false;
        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                var command = MemoryPurgeStandbyList;
                purged = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int)) >= 0;
            }
        }

        Thread.Sleep(200);
        var after = AvailableMemory();
        return new MemoryReliefResult(after > before ? (long)(after - before) : 0, trimmed, purged);
    }

    private static ulong AvailableMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        return GlobalMemoryStatusEx(ref status) ? status.AvailablePhysical : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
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

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(SafeProcessHandle process);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int informationClass, ref int information, int length);
}

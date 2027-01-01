using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.Json;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Infrastructure;

/// <summary>The window's side of a repair: starts the elevated helper and reads what it reports.</summary>
public sealed class RepairService(MachineTweakClient helper, IRegistryStore registry) : IRepairService
{
    public RepairStatus? Read()
    {
        try
        {
            if (!File.Exists(RepairRunner.StatusPath))
            {
                return null;
            }

            // The helper replaces this file while it is being read.
            using var stream = new FileStream(RepairRunner.StatusPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<RepairStatus>(stream);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public bool IsRunning(RepairStatus status)
    {
        if (status.FinishedAt is not null)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(status.ProcessId);
            return process.ProcessName.Equals("Lumenox", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception)
        {
            return false;
        }
    }

    public Task<MachineResult> RepairAsync(CancellationToken cancellationToken = default) =>
        helper.RunAsync(MachineRequest.Repair, cancellationToken);

    public Task<MachineResult> ResetNetworkAsync(CancellationToken cancellationToken = default) =>
        helper.RunAsync(MachineRequest.ResetNetwork, cancellationToken);

    public IReadOnlyList<AdapterNote> ReadNetwork()
    {
        var notes = new List<AdapterNote>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (adapter.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
            {
                continue;
            }

            var properties = adapter.GetIPProperties();
            var addresses = properties.UnicastAddresses.Where(address => address.Address.AddressFamily == AddressFamily.InterNetwork)
                .Select(address => $"{address.Address} / {address.IPv4Mask}").ToArray();
            var servers = properties.DnsAddresses.Select(address => address.ToString()).ToArray();
            if (addresses.Length == 0 && servers.Length == 0)
            {
                continue;
            }

            notes.Add(new AdapterNote(
                adapter.Name,
                addresses,
                properties.GatewayAddresses.Select(address => address.Address.ToString()).ToArray(),
                servers,
                HasManualAddress(adapter, properties),
                HasManualServers(adapter.Id)));
        }

        return notes;
    }

    private static bool HasManualAddress(NetworkInterface adapter, IPInterfaceProperties properties)
    {
        try
        {
            return adapter.Supports(NetworkInterfaceComponent.IPv4) && !properties.GetIPv4Properties().IsDhcpEnabled;
        }
        catch (NetworkInformationException)
        {
            return false;
        }
    }

    private bool HasManualServers(string adapterId)
    {
        try
        {
            return registry.Read(RegistryRoot.LocalMachine, $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{adapterId}", "NameServer")
                ?.Data is string { Length: > 0 };
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            return false;
        }
    }
}

/// <summary>The elevated side. Every program and every argument is written here; nothing comes from outside.</summary>
internal static class RepairRunner
{
    private static readonly string System32 = Environment.SystemDirectory;

    public static string StatusPath => Path.Combine(MachineTweakHelper.Folder, "repair.json");

    public static MachineResult Repair()
    {
        using var mutex = new Mutex(false, @"Global\Lumenox.Repair");
        if (!Acquire(mutex))
        {
            return MachineResult.Busy;
        }

        try
        {
            var status = new RepairStatus { ProcessId = Environment.ProcessId, StartedAt = DateTimeOffset.Now };
            Write(status);
            var store = Run("Dism.exe", ["/Online", "/Cleanup-Image", "/RestoreHealth"],
                percent => Write(status = status with { Percent = percent }));

            // SFC is worth running even when DISM had no source to repair from: it still finds damaged files.
            status = status with { ComponentStoreCode = store, Step = RepairStep.SystemFiles, Percent = 0 };
            Write(status);
            var since = DateTime.Now.AddSeconds(-1);
            Run("sfc.exe", ["/scannow"], percent => Write(status = status with { Percent = percent }));
            status = status with { SystemFiles = ReadLog(since), Percent = 100, FinishedAt = DateTimeOffset.Now };
            Write(status);
            return MachineResult.Done;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    public static MachineResult ResetNetwork()
    {
        if (Run("netsh.exe", ["winsock", "reset"]) != 0)
        {
            return MachineResult.Failed;
        }

        // Windows often keeps one of these values locked and then reports an error although the rest was reset.
        var address = Run("netsh.exe", ["int", "ip", "reset"]);
        Run("ipconfig.exe", ["/flushdns"]);
        return address == 0 ? MachineResult.Done : MachineResult.Partly;
    }

    private static bool Acquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private static int Run(string program, string[] arguments, Action<int>? onPercent = null)
    {
        var start = new ProcessStartInfo(Path.Combine(System32, program))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            WorkingDirectory = System32
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{program} did not start.");
        var progress = new RepairProgress();
        var last = -1;
        var buffer = new byte[1024];
        // The output has to be read to the end anyway, or the program stops when the pipe is full.
        for (int read; (read = process.StandardOutput.BaseStream.Read(buffer)) > 0;)
        {
            if (progress.Read(buffer.AsSpan(0, read)) is { } percent && percent != last)
            {
                last = percent;
                onPercent?.Invoke(percent);
            }
        }

        process.WaitForExit();
        return process.ExitCode;
    }

    private static SystemFileResult ReadLog(DateTime since)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Logs\CBS\CBS.log");
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return SystemFileLog.Read(Lines(reader), since);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return SystemFileResult.Unknown;
        }
    }

    private static IEnumerable<string> Lines(StreamReader reader)
    {
        while (reader.ReadLine() is { } line)
        {
            yield return line;
        }
    }

    private static void Write(RepairStatus status)
    {
        var text = JsonSerializer.Serialize(status);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                AtomicFile.WriteAllText(StatusPath, text);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // The window may be reading it right now. A lost percentage does not matter, the result does.
                if (attempt == 10)
                {
                    if (status.FinishedAt is not null)
                    {
                        throw;
                    }

                    return;
                }

                Thread.Sleep(100);
            }
        }
    }
}

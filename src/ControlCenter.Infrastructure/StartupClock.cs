using System.Management;
using System.Runtime.InteropServices;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Infrastructure;

/// <summary>
/// Reads how long the last full start took. Windows keeps a more detailed log, but only administrators may
/// read it, so this uses the moment the first processes were created.
/// </summary>
public sealed class StartupClock(IRegistryStore registry) : IStartupClock
{
    public Task<StartupTimes> ReadAsync(CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        double? firmware = null;
        try
        {
            firmware = registry.Read(RegistryRoot.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "FwPOSTTime")?.Data
                is { } value && Convert.ToDouble(value) is > 0 and < 600_000 and var milliseconds ? milliseconds / 1000 : null;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException
            or InvalidCastException or FormatException)
        {
        }

        var created = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, CreationDate FROM Win32_Process WHERE Name = 'Registry' OR Name = 'services.exe'");
            using var found = searcher.Get();
            foreach (var item in found)
            {
                using (item)
                {
                    if (item["CreationDate"] is string date)
                    {
                        created[(string)item["Name"]] = ManagementDateTimeConverter.ToDateTime(date);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is ManagementException or COMException or UnauthorizedAccessException or ArgumentOutOfRangeException)
        {
        }

        // "Registry" is the first process the kernel creates.
        if (!created.TryGetValue("Registry", out var kernel) || !created.TryGetValue("services.exe", out var services))
        {
            return new StartupTimes(firmware, null, null);
        }

        // Setting the clock during the start would give nonsense.
        var seconds = (services - kernel).TotalSeconds;
        return new StartupTimes(firmware, seconds is > 0 and < 600 ? seconds : null, kernel);
    }, cancellationToken);
}

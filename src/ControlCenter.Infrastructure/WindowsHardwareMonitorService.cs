using System.Runtime.InteropServices;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Models;
using ControlCenter.Core.SystemTools;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.PawnIo;
using Microsoft.Win32;
using ControlCenter.Core.Localization;

namespace ControlCenter.Infrastructure;

/// <summary>Windows counters plus the sensors and fan controls exposed by LibreHardwareMonitor.</summary>
public sealed class WindowsHardwareMonitorService : IHardwareMonitorService, ISensorControlService, IDisposable
{
    private readonly object _gate = new();
    private readonly Computer _computer;
    private readonly bool _advancedSensors;
    private readonly Dictionary<string, (IControl Control, string Name, string Hardware)> _controls = new();
    private readonly HashSet<string> _manual = new();
    private readonly Lazy<string?> _processorName = new(ReadProcessorName);
    private readonly Lazy<string?> _graphics = new(ReadGraphicsName);
    private bool _computerOpened;
    private bool _disposed;
    private ulong? _lastIdle;
    private ulong? _lastKernel;
    private ulong? _lastUser;

    /// <param name="advancedSensors">Motherboard and fan controller access, which needs administrator rights.</param>
    public WindowsHardwareMonitorService(bool advancedSensors)
    {
        _advancedSensors = advancedSensors;
        _computer = new Computer
        {
            IsCpuEnabled = true,
            IsGpuEnabled = true,
            IsMemoryEnabled = true,
            IsStorageEnabled = true,
            IsMotherboardEnabled = advancedSensors,
            IsControllerEnabled = advancedSensors
        };
    }

    public bool IsSensorDriverInstalled
    {
        get
        {
            try
            {
                return PawnIo.IsInstalled;
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or TypeInitializationException)
            {
                return false;
            }
        }
    }

    public Task<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Capture(cancellationToken), cancellationToken);

    /// <summary>Asks only the graphics cards, which is cheap enough to do while a game runs. Null when none answers.</summary>
    public Task<double?> ReadGpuTemperatureAsync() => Task.Run(() =>
    {
        lock (_gate)
        {
            try
            {
                if (_disposed)
                {
                    return null;
                }

                if (!_computerOpened)
                {
                    _computer.Open();
                    _computerOpened = true;
                }

                var readings = new List<SensorReading>();
                var main = MainGpu();
                foreach (var card in _computer.Hardware.Where(item => IsGpu(item) && item.Name == main))
                {
                    Visit(card, readings);
                }

                return new HardwareSnapshot(DateTimeOffset.UtcNow, readings) { GpuName = main }.GpuTemperature;
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ExternalException)
            {
                return null;
            }
        }
    });

    public IReadOnlyList<FanChannel> GetFanChannels()
    {
        lock (_gate)
        {
            return _controls.Select(pair =>
            {
                var (control, name, hardware) = pair.Value;
                double? current = control.Sensor.Value is { } value && float.IsFinite(value) ? value : null;
                return new FanChannel(
                    pair.Key,
                    name,
                    hardware,
                    current,
                    (int)Math.Ceiling(control.MinSoftwareValue),
                    control.MaxSoftwareValue > 0 ? (int)control.MaxSoftwareValue : 100,
                    _manual.Contains(pair.Key));
            }).OrderBy(channel => channel.HardwareName).ThenBy(channel => channel.Name).ToArray();
        }
    }

    public void SetFanSpeed(string channelId, int percent)
    {
        lock (_gate)
        {
            if (_disposed || !_controls.TryGetValue(channelId, out var entry))
            {
                throw new InvalidOperationException(Localizer.Instance["Error.FanGone"]);
            }

            var control = entry.Control;
            var maximum = control.MaxSoftwareValue > 0 ? (int)control.MaxSoftwareValue : 100;
            // The floor is enforced here too, so no caller can stop a fan.
            var safe = FanSafety.Clamp(percent, (int)Math.Ceiling(control.MinSoftwareValue), maximum);
            _manual.Add(channelId);
            control.SetSoftware(safe);
        }
    }

    public void ResetFan(string channelId)
    {
        lock (_gate)
        {
            if (_controls.TryGetValue(channelId, out var entry) && _manual.Remove(channelId))
            {
                entry.Control.SetDefault();
            }
        }
    }

    public void ResetAllFans()
    {
        lock (_gate)
        {
            foreach (var id in _manual.ToArray())
            {
                try
                {
                    ResetFan(id);
                }
                catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException)
                {
                    // Keep returning the remaining fans to automatic control.
                }
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            ResetAllFans();
            if (_computerOpened)
            {
                _computer.Close();
                _computerOpened = false;
            }

            _controls.Clear();
            _disposed = true;
        }
    }

    private HardwareSnapshot Capture(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var readings = new List<SensorReading>();
            string? gpuName = null;
            string status;
            try
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (!_computerOpened)
                {
                    _computer.Open();
                    _computerOpened = true;
                }

                foreach (var hardware in _computer.Hardware)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    Visit(hardware, readings);
                }

                gpuName = MainGpu();

                status = _advancedSensors ? "advanced" : "standard";
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A faulty sensor driver must not take the CPU, memory and drive figures with it.
                status = "error";
            }

            var (used, total) = ReadMemory();
            return new HardwareSnapshot(DateTimeOffset.UtcNow, readings)
            {
                ProcessorName = _processorName.Value,
                CpuUsagePercent = ReadCpuUsagePercent(),
                MemoryUsedBytes = used,
                MemoryTotalBytes = total,
                GpuName = gpuName,
                Drives = ReadDrives(),
                SensorStatus = status
            };
        }
    }

    private static bool IsGpu(IHardware hardware) => hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel;

    /// <summary>
    /// The card games run on. If its sensors cannot be read, its name is still the right one and its figures stay
    /// empty, rather than those of the small card inside the processor under a wrong name.
    /// </summary>
    private string? MainGpu()
    {
        var read = _computer.Hardware.Where(IsGpu).Select(card => card.Name).OrderByDescending(HardwareNames.GraphicsRank).FirstOrDefault();
        var known = _graphics.Value;
        return known is not null && (read is null || HardwareNames.GraphicsRank(known) > HardwareNames.GraphicsRank(read)) ? known : read;
    }

    private static string? ReadGraphicsName()
    {
        try
        {
            using var searcher = new System.Management.ManagementObjectSearcher("SELECT Name, PNPDeviceID FROM Win32_VideoController");
            using var found = searcher.Get();
            return found.Cast<System.Management.ManagementBaseObject>()
                .Where(item => (item["PNPDeviceID"] as string)?.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) == true)
                .Select(item => (item["Name"] as string)?.Trim()).OfType<string>().OrderByDescending(HardwareNames.GraphicsRank).FirstOrDefault();
        }
        catch (Exception exception) when (exception is System.Management.ManagementException or ExternalException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void Visit(IHardware hardware, List<SensorReading> readings)
    {
        try
        {
            hardware.Update();
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or UnauthorizedAccessException or ExternalException)
        {
        }

        var type = hardware.HardwareType.ToString();
        foreach (var sensor in hardware.Sensors)
        {
            readings.Add(new SensorReading(
                hardware.Name,
                sensor.Name,
                sensor.SensorType.ToString(),
                Finite(sensor.Value),
                Unit(sensor.SensorType))
            {
                HardwareType = type,
                Minimum = Finite(sensor.Min),
                Maximum = Finite(sensor.Max)
            });

            if (sensor.Control is { } control)
            {
                _controls[sensor.Identifier.ToString()] = (control, sensor.Name, hardware.Name);
            }
        }

        foreach (var child in hardware.SubHardware)
        {
            Visit(child, readings);
        }
    }

    private static double? Finite(float? value) => value is { } number && float.IsFinite(number) ? number : null;

    private static string Unit(SensorType type) => type switch
    {
        SensorType.Temperature => "°C",
        SensorType.Load => "%",
        SensorType.Fan => "RPM",
        SensorType.Clock => "MHz",
        SensorType.Voltage => "V",
        SensorType.Power => "W",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Control => "%",
        _ => string.Empty
    };

    private static string? ReadProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", writable: false);
            return (key?.GetValue("ProcessorNameString") as string)?.Trim();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    private static (long? Used, long? Total) ReadMemory()
    {
        var status = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (!GlobalMemoryStatusEx(ref status) || status.TotalPhysical == 0)
        {
            return (null, null);
        }

        return ((long)(status.TotalPhysical - status.AvailablePhysical), (long)status.TotalPhysical);
    }

    private double? ReadCpuUsagePercent()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            return null;
        }

        var (previousIdle, previousKernel, previousUser) = (_lastIdle, _lastKernel, _lastUser);
        (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);
        if (previousIdle is null || previousKernel is null || previousUser is null)
        {
            return null;
        }

        var total = (kernel - previousKernel.Value) + (user - previousUser.Value);
        return total == 0 ? null : Math.Clamp((total - (double)(idle - previousIdle.Value)) * 100d / total, 0d, 100d);
    }

    private static IReadOnlyList<DriveUsage> ReadDrives()
    {
        var drives = new List<DriveUsage>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady && drive.TotalSize > 0)
                {
                    drives.Add(new DriveUsage(drive.Name, drive.TotalSize - drive.AvailableFreeSpace, drive.TotalSize));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        return drives;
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

    // FILETIME is two DWORDs, which is layout-compatible with a 64-bit integer.
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatus buffer);
}

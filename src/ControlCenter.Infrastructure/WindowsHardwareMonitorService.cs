using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using LibreHardwareMonitor.Hardware;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;

namespace ControlCenter.Infrastructure;

/// <summary>Collects read-only Windows memory/CPU data and sensors exposed by LibreHardwareMonitor.</summary>
public sealed class WindowsHardwareMonitorService : IHardwareMonitorService, IDisposable
{
    private readonly object _gate = new();
    private readonly Computer _computer;
    private readonly bool _advancedSensors;
    private bool _computerOpened;
    private string? _sensorStatus;
    private ulong? _lastIdle;
    private ulong? _lastKernel;
    private ulong? _lastUser;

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

    public Task<HardwareSnapshot> CaptureAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => Capture(cancellationToken), cancellationToken);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_computerOpened)
            {
                _computer.Close();
                _computerOpened = false;
            }
        }
    }

    private HardwareSnapshot Capture(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var readings = new List<SensorReading>();
            string? gpuName = null;
            try
            {
                if (!_computerOpened)
                {
                    _computer.Open();
                    _computerOpened = true;
                }

                foreach (var hardware in _computer.Hardware)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    VisitHardware(hardware, readings, ref gpuName);
                }

                _sensorStatus = _advancedSensors
                    ? "Advanced sensor access requested. Sensor availability depends on hardware and drivers."
                    : "Standard sensor mode. Motherboard and controller fan sensors require the optional elevated mode.";
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _sensorStatus = exception.Message;
                if (_computerOpened)
                {
                    try { _computer.Close(); } catch { }
                    _computerOpened = false;
                }
            }

            var memory = ReadMemory();
            var cpuUsage = ReadCpuUsagePercent();
            var drives = ReadDriveUsage();
            return new HardwareSnapshot(DateTimeOffset.UtcNow, readings)
            {
                ProcessorName = ReadProcessorName(),
                CpuUsagePercent = cpuUsage,
                MemoryUsedBytes = memory.Used,
                MemoryTotalBytes = memory.Total,
                GpuName = gpuName,
                Drives = drives,
                SensorStatus = _sensorStatus
            };
        }
    }

    private static void VisitHardware(IHardware hardware, List<SensorReading> readings, ref string? gpuName)
    {
        try { hardware.Update(); } catch { }
        var hardwareName = hardware.Name;
        if (gpuName is null && hardware.HardwareType.ToString().StartsWith("Gpu", StringComparison.OrdinalIgnoreCase))
        {
            gpuName = hardwareName;
        }

        foreach (var sensor in hardware.Sensors)
        {
            var value = sensor.Value is { } reading && float.IsFinite(reading) ? reading : (float?)null;
            readings.Add(new SensorReading(
                hardwareName,
                sensor.Name,
                sensor.SensorType.ToString(),
                value,
                GetUnit(sensor.SensorType))
            {
                HardwareType = hardware.HardwareType.ToString()
            });
        }

        foreach (var child in hardware.SubHardware)
        {
            VisitHardware(child, readings, ref gpuName);
        }
    }

    private static string GetUnit(SensorType sensorType) => sensorType switch
    {
        SensorType.Temperature => "°C",
        SensorType.Load => "%",
        SensorType.Fan => "RPM",
        SensorType.Clock => "MHz",
        SensorType.Voltage => "V",
        SensorType.Power => "W",
        SensorType.Data => "GB",
        SensorType.SmallData => "MB",
        SensorType.Throughput => "B/s",
        SensorType.Energy => "Wh",
        SensorType.TimeSpan => "s",
        _ => string.Empty
    };

    private static string? ReadProcessorName()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", writable: false);
            return key?.GetValue("ProcessorNameString") as string;
        }
        catch (UnauthorizedAccessException) { return null; }
    }

    private (long? Used, long? Total) ReadMemory()
    {
        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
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

        var idleTime = idle.ToUInt64();
        var kernelTime = kernel.ToUInt64();
        var userTime = user.ToUInt64();
        var previousIdle = _lastIdle;
        var previousKernel = _lastKernel;
        var previousUser = _lastUser;
        _lastIdle = idleTime;
        _lastKernel = kernelTime;
        _lastUser = userTime;
        if (previousIdle is null || previousKernel is null || previousUser is null)
        {
            return null;
        }

        var idleDelta = idleTime - previousIdle.Value;
        var totalDelta = (kernelTime - previousKernel.Value) + (userTime - previousUser.Value);
        return totalDelta == 0 ? null : Math.Clamp((totalDelta - idleDelta) * 100d / totalDelta, 0d, 100d);
    }

    private static IReadOnlyList<DriveUsage> ReadDriveUsage()
    {
        var drives = new List<DriveUsage>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is not (DriveType.Fixed or DriveType.Removable) || drive.TotalSize <= 0)
                {
                    continue;
                }

                drives.Add(new DriveUsage(drive.Name, drive.TotalSize - drive.AvailableFreeSpace, drive.TotalSize));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        return drives;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
        public readonly ulong ToUInt64() => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MemoryStatusEx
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}

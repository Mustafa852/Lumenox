using System.Runtime.InteropServices;
using System.Management;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;

namespace ControlCenter.Infrastructure;

/// <summary>Uses Windows display APIs and reports only capabilities returned by the display or driver.</summary>
public sealed class WindowsDisplayControlService : IDisplayControlService
{
    private const int ErrorInsufficientBuffer = 122;
    private const uint DisplayDeviceAttachedToDesktop = 0x00000001;
    private const uint EnumCurrentSettings = unchecked((uint)-1);
    private const uint DmDisplayFrequency = 0x00400000;
    private const uint CdS_Test = 0x00000002;
    private const byte VcpBrightness = 0x10;
    private const byte VcpContrast = 0x12;
    private const uint QueryOnlyActivePaths = 0x00000002;
    private const int GetAdvancedColorInfo = 9;
    private const int SetAdvancedColorState = 10;
    private const int GetAdvancedColorInfo2 = 15;
    private const int SetHdrState = 16;
    private const int Windows11Version24H2Build = 26100;

    public Task<IReadOnlyList<DisplayDescriptor>> DiscoverAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<DisplayDescriptor>>(() => Discover(cancellationToken), cancellationToken);

    public Task SetBrightnessAsync(string deviceId, int value, CancellationToken cancellationToken = default) =>
        Task.Run(() => SetBrightness(deviceId, value, cancellationToken), cancellationToken);

    public Task SetContrastAsync(string deviceId, int value, CancellationToken cancellationToken = default) =>
        Task.Run(() => SetVcpValue(deviceId, VcpContrast, value, cancellationToken), cancellationToken);

    public Task SetRefreshRateAsync(string deviceId, int value, CancellationToken cancellationToken = default) =>
        Task.Run(() => SetRefreshRate(deviceId, value, cancellationToken), cancellationToken);

    public Task SetHdrEnabledAsync(string deviceId, bool enabled, CancellationToken cancellationToken = default) =>
        Task.Run(() => SetHdrEnabled(deviceId, enabled), cancellationToken);

    private static IReadOnlyList<DisplayDescriptor> Discover(CancellationToken cancellationToken)
    {
        var paths = QueryActivePaths();
        var devices = EnumerateAttachedDisplays();
        var displays = new List<DisplayDescriptor>(devices.Count);
        var wmiBrightnessAvailable = HasWmiBrightness();

        for (var index = 0; index < devices.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var device = devices[index];
            var current = GetCurrentMode(device.DeviceName);
            var rates = GetSupportedRefreshRates(device.DeviceName, current?.PelsWidth, current?.PelsHeight);
            var pathsForDevice = paths.Where(path => string.Equals(path.DeviceName, device.DeviceName, StringComparison.OrdinalIgnoreCase)).ToArray();
            var output = pathsForDevice.FirstOrDefault();
            var hdr = output is null ? (Supported: (bool?)null, Enabled: (bool?)null) : GetHdrState(output.TargetAdapterId, output.TargetId);
            var connectionType = output is null ? "Unknown" : GetConnectionName(output.OutputTechnology);
            var ddc = ReadVcp(device.DeviceName, VcpBrightness);
            var contrast = ReadVcp(device.DeviceName, VcpContrast);
            var useWmiBrightness = wmiBrightnessAvailable && devices.Count == 1 && ddc is null;
            var brightness = ddc;
            if (useWmiBrightness)
            {
                var wmiBrightness = ReadWmiBrightness();
                brightness = wmiBrightness is { } level ? (0, level, 100) : null;
                connectionType = connectionType == "Unknown" ? "Internal display" : connectionType;
            }

            displays.Add(new DisplayDescriptor(
                device.DeviceName,
                GetBestDisplayName(output?.FriendlyName, device.FriendlyName, device.DeviceName),
                IsConnected: true,
                SupportsDdcCi: ddc is not null || contrast is not null,
                Brightness: brightness?.Current,
                Contrast: contrast?.Current,
                Width: current?.PelsWidth > 0 ? (int?)current.Value.PelsWidth : null,
                Height: current?.PelsHeight > 0 ? (int?)current.Value.PelsHeight : null,
                RefreshRateHz: output?.RefreshRateHz ?? (current?.DisplayFrequency > 1 ? (double?)current.Value.DisplayFrequency : null),
                SupportsHdr: hdr.Supported,
                HdrEnabled: hdr.Enabled)
            {
                ConnectionType = connectionType,
                MinimumBrightness = brightness?.Minimum,
                MaximumBrightness = brightness?.Maximum,
                MinimumContrast = contrast?.Minimum,
                MaximumContrast = contrast?.Maximum,
                MaximumRefreshRateHz = rates.Count == 0 ? null : rates.Max(),
                SupportedRefreshRatesHz = rates,
                SupportsBrightness = brightness is not null,
                SupportsContrast = contrast is not null
            });
        }

        return displays;
    }

    private static List<DisplayDeviceEntry> EnumerateAttachedDisplays()
    {
        var result = new List<DisplayDeviceEntry>();
        for (uint index = 0; index < 32; index++)
        {
            var display = NewDisplayDevice();
            if (!EnumDisplayDevices(null, index, ref display, 0))
            {
                break;
            }

            if ((display.StateFlags & DisplayDeviceAttachedToDesktop) == 0 || string.IsNullOrWhiteSpace(display.DeviceName))
            {
                continue;
            }

            var friendlyName = display.DeviceString;
            var monitor = NewDisplayDevice();
            if (EnumDisplayDevices(display.DeviceName, 0, ref monitor, 0) && !string.IsNullOrWhiteSpace(monitor.DeviceString))
            {
                friendlyName = monitor.DeviceString;
            }

            result.Add(new DisplayDeviceEntry(display.DeviceName, friendlyName));
        }

        return result;
    }

    private static DevMode? GetCurrentMode(string deviceName)
    {
        var mode = NewDevMode();
        return EnumDisplaySettings(deviceName, EnumCurrentSettings, ref mode) ? mode : null;
    }

    private static IReadOnlyList<double> GetSupportedRefreshRates(string deviceName, uint? width, uint? height)
    {
        var rates = new SortedSet<double>();
        for (uint index = 0; index < 512; index++)
        {
            var mode = NewDevMode();
            if (!EnumDisplaySettings(deviceName, index, ref mode))
            {
                break;
            }

            if (mode.DisplayFrequency > 1 && (width is null || mode.PelsWidth == width) && (height is null || mode.PelsHeight == height))
            {
                rates.Add(mode.DisplayFrequency);
            }
        }

        return rates.ToArray();
    }

    private static void SetRefreshRate(string deviceId, int value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var current = GetCurrentMode(deviceId) ?? throw new InvalidOperationException("Windows could not read the current display mode.");
        var rates = GetSupportedRefreshRates(deviceId, current.PelsWidth, current.PelsHeight);
        if (!rates.Any(rate => Math.Abs(rate - value) < 0.01))
        {
            throw new InvalidOperationException("The selected refresh rate is not listed for the current resolution.");
        }

        current.DisplayFrequency = (uint)value;
        current.Fields = DmDisplayFrequency;
        var testMode = current;
        var testResult = ChangeDisplaySettingsEx(deviceId, ref testMode, IntPtr.Zero, CdS_Test, IntPtr.Zero);
        if (testResult != 0)
        {
            throw new InvalidOperationException($"Windows rejected this display mode (result {testResult}).");
        }

        var applyResult = ChangeDisplaySettingsEx(deviceId, ref current, IntPtr.Zero, 0, IntPtr.Zero);
        if (applyResult != 0)
        {
            throw new InvalidOperationException($"The display driver could not apply this refresh rate (result {applyResult}).");
        }
    }

    private static void SetBrightness(string deviceId, int value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var vcpValue = ReadVcp(deviceId, VcpBrightness);
        if (vcpValue is not null)
        {
            SetVcpValue(deviceId, VcpBrightness, value, cancellationToken);
            return;
        }

        var displays = EnumerateAttachedDisplays();
        if (displays.Count == 1 && string.Equals(displays[0].DeviceName, deviceId, StringComparison.OrdinalIgnoreCase) && HasWmiBrightness())
        {
            SetWmiBrightness(value, cancellationToken);
            return;
        }

        throw new NotSupportedException("This display does not report a writable DDC/CI or unambiguous laptop brightness control.");
    }

    private static void SetVcpValue(string deviceId, byte featureCode, int value, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var range = ReadVcp(deviceId, featureCode);
        if (range is null)
        {
            throw new NotSupportedException(featureCode == VcpBrightness
                ? "The display does not report DDC/CI brightness support."
                : "The display does not report DDC/CI contrast support.");
        }

        if (value < range.Value.Minimum || value > range.Value.Maximum)
        {
            throw new ArgumentOutOfRangeException(nameof(value), $"Choose a value between {range.Value.Minimum} and {range.Value.Maximum}.");
        }

        var written = false;
        UsePhysicalMonitors(deviceId, monitor =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (GetVCPFeatureAndVCPFeatureReply(monitor, featureCode, out _, out _, out _) && SetVCPFeature(monitor, featureCode, (uint)value))
            {
                written = true;
            }
        });

        if (!written)
        {
            throw new InvalidOperationException("The monitor did not accept the DDC/CI setting. Check that DDC/CI is enabled in its on-screen menu.");
        }
    }

    private static (int Minimum, int Current, int Maximum)? ReadVcp(string deviceId, byte featureCode)
    {
        var values = new List<(int Minimum, int Current, int Maximum)>();
        UsePhysicalMonitors(deviceId, monitor =>
        {
            if (GetVCPFeatureAndVCPFeatureReply(monitor, featureCode, out _, out var current, out var maximum) && maximum > 0)
            {
                values.Add((0, (int)current, (int)maximum));
            }
        });

        if (values.Count == 0)
        {
            return null;
        }

        return ((int)Math.Round(values.Average(item => item.Minimum)),
            (int)Math.Round(values.Average(item => item.Current)),
            (int)Math.Round(values.Average(item => item.Maximum)));
    }

    private static void UsePhysicalMonitors(string deviceId, Action<IntPtr> action)
    {
        var physicalMonitors = GetPhysicalMonitors(deviceId);
        try
        {
            foreach (var monitor in physicalMonitors)
            {
                action(monitor.MonitorHandle);
            }
        }
        finally
        {
            if (physicalMonitors.Length > 0)
            {
                DestroyPhysicalMonitors((uint)physicalMonitors.Length, physicalMonitors);
            }
        }
    }

    private static PhysicalMonitor[] GetPhysicalMonitors(string deviceId)
    {
        var found = new List<PhysicalMonitor>();
        MonitorEnumProc callback = (IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data) =>
        {
            var info = new MonitorInfoEx { Size = (uint)Marshal.SizeOf<MonitorInfoEx>() };
            if (!GetMonitorInfo(monitor, ref info) || !string.Equals(info.DeviceName, deviceId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(monitor, out var count) || count == 0)
            {
                return true;
            }

            var monitors = new PhysicalMonitor[count];
            if (GetPhysicalMonitorsFromHMONITOR(monitor, count, monitors))
            {
                found.AddRange(monitors);
            }

            return true;
        };

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return found.ToArray();
    }

    private static bool HasWmiBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT Active FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            return results.Cast<ManagementObject>().Any(item => item["Active"] is bool active && active);
        }
        catch (ManagementException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (COMException) { return false; }
    }

    private static int? ReadWmiBrightness()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness, Active FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    if (item["Active"] is bool active && active && item["CurrentBrightness"] is byte brightness)
                    {
                        return brightness;
                    }
                }
            }
        }
        catch (ManagementException) { }
        catch (UnauthorizedAccessException) { }
        catch (COMException) { }

        return null;
    }

    private static void SetWmiBrightness(int value, CancellationToken cancellationToken)
    {
        if (value is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Laptop brightness must be between 0 and 100.");
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
            using var results = searcher.Get();
            var invoked = false;
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (item["Active"] is not bool active || !active)
                    {
                        continue;
                    }

                    using var parameters = item.GetMethodParameters("WmiSetBrightness");
                    parameters["Timeout"] = (uint)0;
                    parameters["Brightness"] = (byte)value;
                    using var output = item.InvokeMethod("WmiSetBrightness", parameters, null);
                    invoked |= output?["ReturnValue"] is uint returnValue && returnValue == 0;
                }
            }

            if (!invoked)
            {
                throw new InvalidOperationException("Windows did not accept the laptop brightness change.");
            }
        }
        catch (ManagementException exception)
        {
            throw new InvalidOperationException("Windows could not set the laptop panel brightness.", exception);
        }
    }

    private static List<DisplayPath> QueryActivePaths()
    {
        if (GetDisplayConfigBufferSizes(QueryOnlyActivePaths, out var pathCount, out var modeCount) != 0 || pathCount == 0)
        {
            return new List<DisplayPath>();
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            var pathBuffer = Marshal.AllocHGlobal(checked((int)pathCount * Marshal.SizeOf<DisplayConfigPathInfo>()));
            var modeBuffer = Marshal.AllocHGlobal(Math.Max(1, checked((int)modeCount * 64)));
            try
            {
                var actualPaths = pathCount;
                var actualModes = modeCount;
                var result = QueryDisplayConfig(QueryOnlyActivePaths, ref actualPaths, pathBuffer, ref actualModes, modeBuffer, IntPtr.Zero);
                if (result == ErrorInsufficientBuffer)
                {
                    GetDisplayConfigBufferSizes(QueryOnlyActivePaths, out pathCount, out modeCount);
                    continue;
                }

                if (result != 0)
                {
                    return new List<DisplayPath>();
                }

                var paths = new List<DisplayPath>((int)actualPaths);
                var size = Marshal.SizeOf<DisplayConfigPathInfo>();
                for (var index = 0; index < actualPaths; index++)
                {
                    var path = Marshal.PtrToStructure<DisplayConfigPathInfo>(IntPtr.Add(pathBuffer, index * size));
                    var sourceName = new SourceDeviceName
                    {
                        Header = new DeviceInfoHeader
                        {
                            Type = 1,
                            Size = (uint)Marshal.SizeOf<SourceDeviceName>(),
                            AdapterId = path.Source.AdapterId,
                            Id = path.Source.Id
                        }
                    };

                    if (DisplayConfigGetDeviceInfo(ref sourceName) == 0)
                    {
                        var targetName = new TargetDeviceName
                        {
                            Header = new DeviceInfoHeader
                            {
                                Type = 2,
                                Size = (uint)Marshal.SizeOf<TargetDeviceName>(),
                                AdapterId = path.Target.AdapterId,
                                Id = path.Target.Id
                            },
                            MonitorFriendlyDeviceName = string.Empty,
                            MonitorDevicePath = string.Empty
                        };
                        var friendlyName = DisplayConfigGetDeviceInfo(ref targetName) == 0
                            ? targetName.MonitorFriendlyDeviceName
                            : string.Empty;
                        var targetRefreshRate = path.Target.RefreshRate.Denominator > 0
                            ? (double?)path.Target.RefreshRate.Numerator / path.Target.RefreshRate.Denominator
                            : null;
                        paths.Add(new DisplayPath(sourceName.GdiDeviceName, path.Target.AdapterId, path.Target.Id, path.Target.OutputTechnology, friendlyName, targetRefreshRate));
                    }
                }

                return paths;
            }
            finally
            {
                Marshal.FreeHGlobal(pathBuffer);
                Marshal.FreeHGlobal(modeBuffer);
            }
        }

        return new List<DisplayPath>();
    }

    private static (bool? Supported, bool? Enabled) GetHdrState(Luid adapterId, uint targetId)
    {
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, Windows11Version24H2Build))
        {
            var info = new AdvancedColorInfo2
            {
                Header = NewTargetHeader(GetAdvancedColorInfo2, Marshal.SizeOf<AdvancedColorInfo2>(), adapterId, targetId)
            };

            if (DisplayConfigGetDeviceInfo(ref info) == 0)
            {
                var hdrSupported = (info.Value & (1u << 4)) != 0;
                var hdrLimitedByPolicy = (info.Value & (1u << 3)) != 0;
                var hdrEnabled = info.ActiveColorMode == 2;
                return (hdrEnabled || (hdrSupported && !hdrLimitedByPolicy), hdrEnabled);
            }
        }

        var legacy = new AdvancedColorInfo
        {
            Header = NewTargetHeader(GetAdvancedColorInfo, Marshal.SizeOf<AdvancedColorInfo>(), adapterId, targetId)
        };
        if (DisplayConfigGetDeviceInfo(ref legacy) == 0)
        {
            var advancedColorSupported = (legacy.Value & 1) != 0;
            var advancedColorEnabled = (legacy.Value & 2) != 0;
            var wideColorEnforced = (legacy.Value & (1u << 2)) != 0;
            var advancedColorForceDisabled = (legacy.Value & (1u << 3)) != 0;
            var hdrSupported = advancedColorSupported && !wideColorEnforced && !advancedColorForceDisabled;
            var hdrEnabled = hdrSupported && advancedColorEnabled;
            return (hdrSupported, hdrEnabled);
        }

        return (null, null);
    }

    private static void SetHdrEnabled(string deviceId, bool enabled)
    {
        var path = QueryActivePaths().FirstOrDefault(item => string.Equals(item.DeviceName, deviceId, StringComparison.OrdinalIgnoreCase));
        if (path is null)
        {
            throw new InvalidOperationException("Windows could not associate this monitor with an active display path.");
        }

        var useHdrSpecificApi = OperatingSystem.IsWindowsVersionAtLeast(10, 0, Windows11Version24H2Build);
        var request = new SetColorState
        {
            Header = NewTargetHeader(useHdrSpecificApi ? SetHdrState : SetAdvancedColorState,
                Marshal.SizeOf<SetColorState>(), path.TargetAdapterId, path.TargetId),
            Value = enabled ? 1u : 0u
        };

        var result = DisplayConfigSetDeviceInfo(ref request);
        if (result != 0)
        {
            throw new InvalidOperationException($"Windows could not change HDR for this display (result {result}). The GPU driver may not support changing it while the display is active.");
        }
    }

    private static DeviceInfoHeader NewTargetHeader(int type, int size, Luid adapterId, uint targetId) => new()
    {
        Type = type,
        Size = (uint)size,
        AdapterId = adapterId,
        Id = targetId
    };

    private static string GetConnectionName(uint technology) => technology switch
    {
        0 => "Other",
        1 => "VGA",
        2 => "S-Video",
        3 => "Composite",
        4 => "Component",
        5 => "DVI",
        6 => "HDMI",
        10 => "DisplayPort",
        11 => "Embedded DisplayPort",
        12 => "UDI",
        13 => "Embedded UDI",
        15 => "Miracast",
        16 => "Indirect wired",
        17 => "Indirect virtual",
        18 => "DisplayPort USB tunnel",
        0x80000000 => "Internal display",
        _ => $"Output {technology}"
    };

    private static NativeDisplayDevice NewDisplayDevice() => new() { Size = (uint)Marshal.SizeOf<NativeDisplayDevice>() };

    private static DevMode NewDevMode() => new()
    {
        DeviceName = string.Empty,
        FormName = string.Empty,
        Size = (ushort)Marshal.SizeOf<DevMode>()
    };

    private sealed record DisplayDeviceEntry(string DeviceName, string FriendlyName);
    private static string GetBestDisplayName(string? targetName, string? enumeratedName, string fallback)
    {
        static bool IsUsable(string? value) => !string.IsNullOrWhiteSpace(value)
            && !value.Equals("Generic PnP Monitor", StringComparison.OrdinalIgnoreCase)
            && !value.Equals("Generic Monitor", StringComparison.OrdinalIgnoreCase);

        if (IsUsable(targetName)) return targetName!.Trim();
        if (IsUsable(enumeratedName)) return enumeratedName!.Trim();
        return fallback;
    }

    private sealed record DisplayPath(string DeviceName, Luid TargetAdapterId, uint TargetId, uint OutputTechnology, string FriendlyName, double? RefreshRateHz);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeDisplayDevice
    {
        public uint Size;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion;
        public ushort DriverVersion;
        public ushort Size;
        public ushort DriverExtra;
        public uint Fields;
        public int PositionX;
        public int PositionY;
        public uint DisplayOrientation;
        public uint DisplayFixedOutput;
        public short Color;
        public short Duplex;
        public short YResolution;
        public short TTOption;
        public short Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel;
        public uint PelsWidth;
        public uint PelsHeight;
        public uint DisplayFlags;
        public uint DisplayFrequency;
        public uint IcmMethod;
        public uint IcmIntent;
        public uint MediaType;
        public uint DitherType;
        public uint Reserved1;
        public uint Reserved2;
        public uint PanningWidth;
        public uint PanningHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public uint Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PhysicalMonitor
    {
        public IntPtr MonitorHandle;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceInfoHeader
    {
        public int Type;
        public uint Size;
        public Luid AdapterId;
        public uint Id;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SourceDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string GdiDeviceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetDeviceName
    {
        public DeviceInfoHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort EdidManufactureId;
        public ushort EdidProductCodeId;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string MonitorFriendlyDeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string MonitorDevicePath;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rational
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathSourceInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIndex;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathTargetInfo
    {
        public Luid AdapterId;
        public uint Id;
        public uint ModeInfoIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public Rational RefreshRate;
        public uint ScanLineOrdering;
        public int TargetAvailable;
        public uint StatusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DisplayConfigPathInfo
    {
        public DisplayConfigPathSourceInfo Source;
        public DisplayConfigPathTargetInfo Target;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo
    {
        public DeviceInfoHeader Header;
        public uint Value;
        public uint ColorEncoding;
        public uint BitsPerColorChannel;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AdvancedColorInfo2
    {
        public DeviceInfoHeader Header;
        public uint Value;
        public uint ColorEncoding;
        public uint BitsPerColorChannel;
        public uint ActiveColorMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SetColorState
    {
        public DeviceInfoHeader Header;
        public uint Value;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, ref Rect rect, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "EnumDisplayDevicesW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayDevices(string? device, uint deviceNumber, ref NativeDisplayDevice displayDevice, uint flags);

    [DllImport("user32.dll", EntryPoint = "EnumDisplaySettingsW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplaySettings(string deviceName, uint modeNumber, ref DevMode devMode);

    [DllImport("user32.dll", EntryPoint = "ChangeDisplaySettingsExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int ChangeDisplaySettingsEx(string deviceName, ref DevMode devMode, IntPtr hwnd, uint flags, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clipRect, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx monitorInfo);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr monitor, out uint count);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr monitor, uint count, [Out] PhysicalMonitor[] physicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyPhysicalMonitors(uint count, [In] PhysicalMonitor[] physicalMonitors);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr monitor, byte code, out byte type, out uint currentValue, out uint maximumValue);

    [DllImport("dxva2.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetVCPFeature(IntPtr monitor, byte code, uint newValue);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint numberOfPathArrayElements, out uint numberOfModeInfoArrayElements);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int QueryDisplayConfig(uint flags, ref uint numberOfPathArrayElements, IntPtr pathArray, ref uint numberOfModeInfoArrayElements, IntPtr modeInfoArray, IntPtr currentTopologyId);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", SetLastError = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref SourceDeviceName requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", SetLastError = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetDeviceName requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", SetLastError = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigGetDeviceInfo", SetLastError = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref AdvancedColorInfo2 requestPacket);

    [DllImport("user32.dll", EntryPoint = "DisplayConfigSetDeviceInfo", SetLastError = true)]
    private static extern int DisplayConfigSetDeviceInfo(ref SetColorState requestPacket);
}

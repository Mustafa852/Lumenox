using System.Runtime.InteropServices;
using System.Text;

namespace ControlCenter.Infrastructure;

/// <summary>What Windows keeps about a device and WMI does not hand out.</summary>
internal static class DeviceProperties
{
    private const uint FileTimeType = 0x10;
    private const uint TextType = 0x12;
    private static readonly PropertyKey InstallDate = new(new Guid("83da6326-97a6-4088-9453-a1923f573b29"), 100);
    private static readonly PropertyKey Driver = new(new Guid("a45c254e-df1c-4efd-8020-67d146a850e0"), 11);

    /// <summary>When the driver was put on this computer. Null when Windows does not say.</summary>
    public static DateTimeOffset? DriverInstalled(string deviceId) =>
        Read(deviceId, InstallDate, FileTimeType) is { Length: sizeof(long) } value && BitConverter.ToInt64(value) is > 0 and var time
            ? DateTimeOffset.FromFileTime(time) : null;

    /// <summary>Where the driver keeps its own values, below HKEY_LOCAL_MACHINE.</summary>
    public static string? DriverKey(string deviceId) => Read(deviceId, Driver, TextType) is { } value
        && Encoding.Unicode.GetString(value).TrimEnd('\0') is { Length: > 0 } key
            ? @"SYSTEM\CurrentControlSet\Control\Class\" + key : null;

    private static byte[]? Read(string deviceId, PropertyKey key, uint expected)
    {
        var buffer = new byte[1024];
        var size = (uint)buffer.Length;
        return CM_Locate_DevNode(out var device, deviceId, 0) == 0
            && CM_Get_DevNode_Property(device, key, out var type, buffer, ref size, 0) == 0 && type == expected
                ? buffer[..(int)size] : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct PropertyKey(Guid format, uint id)
    {
        public readonly Guid Format = format;
        public readonly uint Id = id;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern int CM_Locate_DevNode(out uint device, string id, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern int CM_Get_DevNode_Property(uint device, in PropertyKey key, out uint type, [Out] byte[] value, ref uint size, uint flags);
}

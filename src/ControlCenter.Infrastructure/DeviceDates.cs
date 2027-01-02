using System.Runtime.InteropServices;

namespace ControlCenter.Infrastructure;

/// <summary>Asks Windows when the driver of a device was installed on this computer.</summary>
internal static class DeviceDates
{
    private const uint FileTimeType = 0x10;

    /// <summary>Null when Windows does not say.</summary>
    public static DateTimeOffset? DriverInstalled(string deviceId)
    {
        // DEVPKEY_Device_InstallDate
        var key = new PropertyKey { Format = new Guid("83da6326-97a6-4088-9453-a1923f573b29"), Id = 100 };
        uint size = sizeof(long);
        return CM_Locate_DevNode(out var device, deviceId, 0) == 0
            && CM_Get_DevNode_Property(device, key, out var type, out var time, ref size, 0) == 0
            && type == FileTimeType && time > 0
                ? DateTimeOffset.FromFileTime(time) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public uint Id;
    }

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Locate_DevNodeW")]
    private static extern int CM_Locate_DevNode(out uint device, string id, uint flags);

    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_DevNode_PropertyW")]
    private static extern int CM_Get_DevNode_Property(uint device, in PropertyKey key, out uint type, out long value, ref uint size, uint flags);
}

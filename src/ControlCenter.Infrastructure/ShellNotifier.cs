using System.Runtime.InteropServices;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Infrastructure;

public sealed class ShellNotifier : IShellNotifier
{
    private const uint WmSettingChange = 0x001A;
    private const uint SmtoAbortIfHung = 0x0002;
    private const uint SpiSetMouse = 0x0004;
    private const uint ShcneAssocChanged = 0x08000000;
    private static readonly IntPtr Broadcast = new(0xFFFF);

    public void SettingsChanged()
    {
        // Theme and taskbar listen for the named section; other apps for the plain message.
        SendNotifyMessage(Broadcast, WmSettingChange, IntPtr.Zero, "ImmersiveColorSet");
        SendMessageTimeout(Broadcast, WmSettingChange, IntPtr.Zero, "TraySettings", SmtoAbortIfHung, 2000, out _);
        SendMessageTimeout(Broadcast, WmSettingChange, IntPtr.Zero, null, SmtoAbortIfHung, 2000, out _);
        SHChangeNotify(ShcneAssocChanged, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public void ApplyMouseSettings(int speed, int threshold1, int threshold2) =>
        SystemParametersInfo(SpiSetMouse, 0, [threshold1, threshold2, speed], 0);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr wParam, string? lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessage(IntPtr window, uint message, IntPtr wParam, string lParam);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, int[] value, uint flags);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}

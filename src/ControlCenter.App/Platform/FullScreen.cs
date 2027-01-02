using System.Runtime.InteropServices;

namespace ControlCenter.App.Platform;

/// <summary>Whether something fills the screen, which is when the graphics card is worth watching.</summary>
public static class FullScreen
{
    private const int Busy = 2;
    private const int Direct3D = 3;

    public static bool IsActive => SHQueryUserNotificationState(out var state) == 0 && state is Busy or Direct3D;

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);
}

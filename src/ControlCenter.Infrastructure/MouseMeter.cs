using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Infrastructure;

/// <summary>
/// Counts the reports the mouse sends. Only their times are kept, never where the pointer is or what is
/// clicked, and listening ends with the measurement. It hears the mouse only while Lumenox is in front:
/// Windows 11 cuts what background windows get to 125 reports a second, which would look like a slow mouse.
/// </summary>
public sealed class MouseMeter : IMouseMeter
{
    private const uint InputMessage = 0x00FF;
    private const uint WhileInFront = 0;
    private const uint HeaderOnly = 0x10000005;
    private const uint StopListening = 0x0001;
    private const uint AllInput = 0x04FF;
    private const uint Remove = 1;
    private static readonly nint MessageOnly = -3;

    public Task<double?> MeasureAsync(TimeSpan duration, CancellationToken cancellationToken = default)
    {
        var result = new TaskCompletionSource<double?>(TaskCreationOptions.RunContinuationsAsynchronously);
        // Its own thread: the window's thread is busy drawing and would see the reports late.
        var thread = new Thread(() =>
        {
            try
            {
                // Two mice moving at once must not add up to one fast one.
                var busiest = Listen(duration, cancellationToken).Values.MaxBy(times => times.Count);
                result.SetResult(busiest is null ? null : PollingRate.From(busiest));
            }
            catch (Exception exception)
            {
                result.SetException(exception);
            }
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        thread.Start();
        return result.Task;
    }

    /// <summary>When each device sent its reports, in seconds.</summary>
    private static Dictionary<nint, List<double>> Listen(TimeSpan duration, CancellationToken cancellationToken)
    {
        var devices = new Dictionary<nint, List<double>>();
        var window = CreateWindowEx(0, "STATIC", null, 0, 0, 0, 0, 0, MessageOnly, 0, 0, 0);
        if (window == 0)
        {
            throw new Win32Exception();
        }

        try
        {
            Register(WhileInFront, window);
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < duration && !cancellationToken.IsCancellationRequested)
            {
                _ = MsgWaitForMultipleObjects(0, 0, false, 50, AllInput);
                while (PeekMessage(out var message, 0, 0, 0, Remove))
                {
                    if (message.Id == InputMessage)
                    {
                        var size = Marshal.SizeOf<RawInputHeader>();
                        if (GetRawInputData(message.Large, HeaderOnly, out var header, ref size, size) > 0)
                        {
                            if (!devices.TryGetValue(header.Device, out var times))
                            {
                                devices[header.Device] = times = new List<double>();
                            }

                            times.Add(clock.Elapsed.TotalSeconds);
                        }
                    }

                    // Windows frees the input data here.
                    DispatchMessage(ref message);
                }
            }

            Register(StopListening, 0);
        }
        finally
        {
            DestroyWindow(window);
        }

        return devices;
    }

    private static void Register(uint flags, nint window)
    {
        var mouse = new RawInputDevice { UsagePage = 1, Usage = 2, Flags = flags, Window = window };
        if (!RegisterRawInputDevices([mouse], 1, Marshal.SizeOf<RawInputDevice>()))
        {
            throw new Win32Exception();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputDevice
    {
        public ushort UsagePage;
        public ushort Usage;
        public uint Flags;
        public nint Window;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawInputHeader
    {
        public uint Type;
        public uint Size;
        public nint Device;
        public nint Wide;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nint Wide;
        public nint Large;
        public uint Time;
        public int X;
        public int Y;
        public uint Private;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterRawInputDevices(RawInputDevice[] devices, uint count, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetRawInputData(nint input, uint command, out RawInputHeader header, ref int size, int headerSize);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(uint extendedStyle, string type, string? name, uint style,
        int x, int y, int width, int height, nint parent, nint menu, nint instance, nint parameter);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(nint window);

    [DllImport("user32.dll")]
    private static extern uint MsgWaitForMultipleObjects(uint count, nint handles, bool all, uint milliseconds, uint mask);

    [DllImport("user32.dll", EntryPoint = "PeekMessageW")]
    private static extern bool PeekMessage(out Message message, nint window, uint first, uint last, uint remove);

    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")]
    private static extern nint DispatchMessage(ref Message message);
}

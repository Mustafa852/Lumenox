using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Image = System.Windows.Controls.Image;

namespace ControlCenter.App.Platform;

/// <summary>Shows the icon of a program file. Read in the background and only once for each file.</summary>
public static class FileIcon
{
    private static readonly ConcurrentDictionary<string, Task<ImageSource?>> Icons = new(StringComparer.OrdinalIgnoreCase);

    public static readonly DependencyProperty PathProperty = DependencyProperty.RegisterAttached(
        "Path", typeof(string), typeof(FileIcon), new PropertyMetadata(null, OnPathChanged));

    public static string? GetPath(DependencyObject element) => (string?)element.GetValue(PathProperty);

    public static void SetPath(DependencyObject element, string? value) => element.SetValue(PathProperty, value);

    private static async void OnPathChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Image image)
        {
            return;
        }

        image.Source = null;
        if (args.NewValue is string path)
        {
            var icon = await Icons.GetOrAdd(path, file => Task.Run(() => Read(file)));
            if (GetPath(image) == path)
            {
                image.Source = icon;
            }
        }
    }

    private static ImageSource? Read(string path)
    {
        const uint icon = 0x100, large = 0;
        if (SHGetFileInfo(path, 0, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(), icon | large) == 0 || info.Icon == 0)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(info.Icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        public nint Icon;
        public int Index;
        public uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string Name;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string Type;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SHGetFileInfo(string path, uint attributes, out ShellFileInfo info, uint size, uint flags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);
}

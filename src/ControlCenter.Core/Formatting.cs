using System.Globalization;

namespace ControlCenter.Core;

public static class Formatting
{
    private static readonly string[] Units = ["B", "KB", "MB", "GB", "TB"];

    public static string Bytes(long value)
    {
        double size = Math.Max(0, value);
        var unit = 0;
        while (size >= 1024 && unit < Units.Length - 1)
        {
            size /= 1024;
            unit++;
        }

        var format = unit >= 3 ? "0.0" : "0";
        return $"{size.ToString(format, CultureInfo.CurrentCulture)} {Units[unit]}";
    }

    public static string Rate(double bytesPerSecond) => $"{Bytes((long)Math.Max(0, bytesPerSecond))}/s";

    public static string Uptime(TimeSpan value, string day = "d", string hour = "h", string minute = "m") =>
        value.TotalDays >= 1
            ? $"{(int)value.TotalDays}{day} {value.Hours}{hour} {value.Minutes}{minute}"
            : $"{value.Hours}{hour} {value.Minutes}{minute}";
}

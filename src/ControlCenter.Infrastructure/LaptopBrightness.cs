using System.Management;
using System.Runtime.InteropServices;
using ControlCenter.Core.Localization;

namespace ControlCenter.Infrastructure;

/// <summary>Built-in panels do not speak DDC/CI; Windows exposes their brightness through WMI.</summary>
internal static class LaptopBrightness
{
    public static int? Read()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT CurrentBrightness, Active FROM WmiMonitorBrightness");
            using var results = searcher.Get();
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    if (item["Active"] is true && item["CurrentBrightness"] is byte brightness)
                    {
                        return brightness;
                    }
                }
            }
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or COMException)
        {
            // Desktop computers have no such class.
        }

        return null;
    }

    public static void Set(int value)
    {
        if (value is < 0 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "Brightness must be between 0 and 100.");
        }

        try
        {
            using var searcher = new ManagementObjectSearcher("root\\wmi", "SELECT * FROM WmiMonitorBrightnessMethods");
            using var results = searcher.Get();
            var applied = false;
            foreach (ManagementObject item in results)
            {
                using (item)
                {
                    if (item["Active"] is not true)
                    {
                        continue;
                    }

                    item.InvokeMethod("WmiSetBrightness", [(uint)0, (byte)value]);
                    applied = true;
                }
            }

            if (!applied)
            {
                throw new InvalidOperationException(Localizer.Instance["Error.LaptopBrightness"]);
            }
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException or COMException)
        {
            throw new InvalidOperationException(Localizer.Instance["Error.LaptopBrightness"], exception);
        }
    }
}

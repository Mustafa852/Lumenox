using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Computer;

namespace ControlCenter.Core.SystemTools;

public sealed record SystemInformation(
    string OperatingSystem,
    string? Device,
    string? Motherboard,
    string? Bios,
    int Build)
{
    private const string Windows = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string Bios_ = @"HARDWARE\DESCRIPTION\System\BIOS";

    public static SystemInformation Read(IRegistryStore registry, int build)
    {
        string? Value(string key, string name)
        {
            try
            {
                return (registry.Read(RegistryRoot.LocalMachine, key, name)?.Data as string)?.Trim();
            }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
            {
                return null;
            }
        }

        static string? Join(params string?[] parts)
        {
            var text = string.Join(' ', parts.Where(part => !HardwareNames.IsPlaceholder(part)));
            return text.Length == 0 ? null : text;
        }

        var product = Value(Windows, "ProductName") ?? "Windows";
        // The registry still says "Windows 10" on Windows 11; the build number is authoritative.
        if (build >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        }

        return new SystemInformation(
            Join(product, Value(Windows, "DisplayVersion"), $"(build {build})")!,
            Join(Value(Bios_, "SystemManufacturer"),
                HardwareNames.ModelName(Value(Bios_, "SystemManufacturer"), Value(Bios_, "SystemProductName"), Value(Bios_, "SystemVersion"))),
            Join(Value(Bios_, "BaseBoardManufacturer"), Value(Bios_, "BaseBoardProduct")),
            Join(Value(Bios_, "BIOSVersion"), Value(Bios_, "BIOSReleaseDate")),
            build);
    }
}

/// <summary>Protects the machine from a manual fan setting that turns out too low.</summary>
public static class FanSafety
{
    public const int MinimumPercent = 30;
    public const double CriticalTemperature = 85;

    public static bool MustReturnToAutomatic(double? cpuTemperature, double? gpuTemperature) =>
        cpuTemperature >= CriticalTemperature || gpuTemperature >= CriticalTemperature;

    public static int Clamp(int percent, int hardwareMinimum, int hardwareMaximum) =>
        Math.Clamp(percent, Math.Max(MinimumPercent, hardwareMinimum), Math.Max(Math.Max(MinimumPercent, hardwareMinimum), hardwareMaximum));
}

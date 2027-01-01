using System.Globalization;
using System.Text.RegularExpressions;

namespace ControlCenter.Core.Computer;

/// <summary>Reads facts out of product names. Returns null rather than guessing.</summary>
public static partial class HardwareNames
{
    // Longer names first: "X670E" also starts with "X670".
    private static readonly (string Socket, string[] Chipsets)[] AmdChipsets =
    [
        ("am5", ["X870E", "X870", "B850", "B840", "X670E", "X670", "B650E", "B650", "A620"]),
        ("am4", ["X570", "B550", "A520", "X470", "B450", "X370", "B350", "A320"])
    ];

    public static bool IsNvidia(string name) => name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)
        || name.Contains("GeForce", StringComparison.OrdinalIgnoreCase);

    public static bool IsAmd(string name) => name.Contains("AMD", StringComparison.OrdinalIgnoreCase)
        || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase);

    public static bool IsIntel(string name) => name.Contains("Intel", StringComparison.OrdinalIgnoreCase);

    /// <summary>"B550M PRO-VDH" becomes ("am4", "B550").</summary>
    public static (string Socket, string Chipset)? AmdChipset(ComputerFacts facts)
    {
        if (facts.Board is not { } board || facts.Processor is not { } processor || !IsAmd(processor.Name))
        {
            return null;
        }

        foreach (var (socket, chipsets) in AmdChipsets)
        {
            foreach (var chipset in chipsets)
            {
                if (Regex.IsMatch(board.Model, $"(?<![A-Z0-9]){chipset}(?![0-9])", RegexOptions.IgnoreCase))
                {
                    return (socket, chipset);
                }
            }
        }

        return null;
    }

    /// <summary>Windows numbers an NVIDIA driver 32.0.16.2147 where NVIDIA says 621.47.</summary>
    public static string? NvidiaVersion(string windowsVersion)
    {
        var parts = windowsVersion.Split('.');
        if (parts.Length != 4 || !parts.All(part => part.Length > 0 && part.All(char.IsAsciiDigit)))
        {
            return null;
        }

        var digits = parts[2] + parts[3].PadLeft(4, '0');
        return digits.Length < 5 ? null : $"{int.Parse(digits[^5..^2], CultureInfo.InvariantCulture)}.{digits[^2..]}";
    }

    /// <summary>
    /// The speed a memory kit is sold with. Many boards report only the slower standard speed, but the
    /// big makers print the kit's speed in the part number. Unknown patterns return null.
    /// </summary>
    public static int? KitSpeed(string? partNumber)
    {
        if (string.IsNullOrWhiteSpace(partNumber))
        {
            return null;
        }

        var match = KitPattern().Match(partNumber.Trim());
        var text = match.Success ? match.Groups.Values.Skip(1).First(group => group.Success).Value : null;
        if (text is null)
        {
            return null;
        }

        var speed = int.Parse(text, CultureInfo.InvariantCulture) * (text.Length == 2 ? 100 : 1);
        return speed is >= 2000 and <= 10000 ? speed : null;
    }

    /// <summary>The maker's support page for the board. Opens the model itself where the address is predictable.</summary>
    public static string? SupportPage(ComputerFacts facts)
    {
        var maker = facts.Board?.Maker ?? facts.Maker ?? string.Empty;
        var model = MarketingName().Replace(facts.Board?.Model ?? string.Empty, string.Empty).Trim();
        bool Is(string name) => maker.Contains(name, StringComparison.OrdinalIgnoreCase);

        if (model.Length > 0 && !facts.IsLaptop)
        {
            if (Is("Micro-Star") || Is("MSI"))
            {
                return $"https://www.msi.com/Motherboard/{Uri.EscapeDataString(model.Replace(' ', '-'))}/support";
            }

            if (Is("ASUS"))
            {
                return $"https://www.asus.com/supportonly/{Uri.EscapeDataString(model.ToLowerInvariant())}/helpdesk_bios/";
            }

            if (Is("ASRock") && facts.Processor is { } processor)
            {
                return $"https://www.asrock.com/mb/{(IsAmd(processor.Name) ? "AMD" : "Intel")}/{Uri.EscapeDataString(model)}/index.asp";
            }
        }

        return Is("Micro-Star") || Is("MSI") ? "https://www.msi.com/support"
            : Is("ASUS") ? "https://www.asus.com/support/"
            : Is("ASRock") ? "https://www.asrock.com/support/index.asp"
            : Is("Gigabyte") ? "https://www.gigabyte.com/Support"
            : Is("Dell") || Is("Alienware") ? "https://www.dell.com/support/home"
            : Is("HP") || Is("Hewlett") ? "https://support.hp.com/drivers"
            : Is("Lenovo") ? "https://pcsupport.lenovo.com/"
            : Is("Acer") ? "https://www.acer.com/support"
            : Is("Microsoft") ? "https://support.microsoft.com/surface"
            : null;
    }

    // G.Skill F4-3600C18…, Corsair …B3200C16, Kingston KF436C17 / KF560C36.
    [GeneratedRegex(@"^F[345]-(\d{4,5})[CJ]|^CM.*[A-Z](\d{4,5})C\d{2}|^KF[345](\d{2})[CS]\d{2}", RegexOptions.IgnoreCase)]
    private static partial Regex KitPattern();

    // MSI adds its internal number: "B550M PRO-VDH (MS-7C95)".
    [GeneratedRegex(@"\s*\([^)]*\)\s*$")]
    private static partial Regex MarketingName();
}

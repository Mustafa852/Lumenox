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

    /// <summary>
    /// How much a card is meant for games: 2 for a card of its own, 1 for the one inside the processor, 0 for
    /// something Windows only draws the desktop with. Windows lists them in no particular order.
    /// </summary>
    public static int GraphicsRank(string name) =>
        IsNvidia(name) ? 2
        : IsIntel(name) ? IntelCard().IsMatch(name) ? 2 : 1
        : IsAmd(name) ? RadeonCard().IsMatch(name) ? 2 : 1
        : 0;

    public static bool IsBuiltInGraphics(string name) => GraphicsRank(name) == 1;

    /// <summary>The card games run on. Between equals the one with more memory counts, then the first.</summary>
    public static GraphicsCard? MainCard(IEnumerable<GraphicsCard>? cards) =>
        cards?.OrderByDescending(card => GraphicsRank(card.Name)).ThenByDescending(card => card.MemoryBytes ?? 0).FirstOrDefault();

    /// <summary>
    /// AMD's page with the newest driver for this card. Graphics inside a processor is listed under the processor.
    /// Null for names whose page cannot be told from the name, such as cards of laptops.
    /// </summary>
    public static string? AmdDriverPage(string card, string? processor)
    {
        const string root = "https://www.amd.com/en/support/downloads/drivers.html/";
        if (DesktopRadeon().Match(card) is { Success: true } radeon)
        {
            var (number, kind) = (radeon.Groups[1].Value, radeon.Groups[2].Value.ToLowerInvariant());
            return $"{root}graphics/radeon-rx/radeon-rx-{number[0]}000-series/amd-radeon-rx-{number}{(kind.Length > 0 ? "-" + kind : "")}.html";
        }

        if (!IsAmd(card) || !IsBuiltInGraphics(card) || processor is null)
        {
            return null;
        }

        if (RyzenAi().Match(processor) is { Success: true } ai)
        {
            var (tier, hx, number) = (ai.Groups[1].Value, ai.Groups[2].Success, ai.Groups[3].Value);
            return $"{root}processors/ryzen/ryzen-ai-{number[0]}00-series/amd-ryzen-ai-{tier}-{(hx ? "hx-" : "")}{number}.html";
        }

        return Ryzen().Match(processor) is { Success: true } ryzen
            ? $"{root}processors/ryzen/ryzen-{ryzen.Groups[2].Value[0]}000-series/amd-ryzen-{ryzen.Groups[1].Value}-{ryzen.Groups[2].Value.ToLowerInvariant()}.html"
            : null;
    }

    /// <summary>Text that makers forget to fill in.</summary>
    public static bool IsPlaceholder(string? text) => string.IsNullOrWhiteSpace(text)
        || text.Contains("O.E.M", StringComparison.OrdinalIgnoreCase)
        || Placeholders.Contains(text.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Lenovo writes an order number such as "82XV" where others write the name, and the name into the version.</summary>
    public static string? ModelName(string? maker, string? model, string? version) =>
        maker?.Contains("Lenovo", StringComparison.OrdinalIgnoreCase) == true && !IsPlaceholder(version) && version!.Contains(' ')
            ? version.Trim() : IsPlaceholder(model) ? null : model!.Trim();

    private static readonly string[] Placeholders =
        ["Default string", "System Product Name", "System manufacturer", "System Version", "Not Applicable", "Not Specified", "Undefined", "INVALID", "Unknown", "None", "N/A"];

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

    // "Arc A770" and "Arc B580" are cards; "Arc 140V" and "Arc Graphics" are inside the processor.
    [GeneratedRegex(@"Arc.*\b[AB]\d{2,3}M?\b", RegexOptions.IgnoreCase)]
    private static partial Regex IntelCard();

    // Inside the processor: "Radeon 780M", "Radeon(TM) Graphics", "RX Vega 11 Graphics", "R7 Graphics", "HD 7660D".
    [GeneratedRegex(@"\bRX\s*\d{3,4}|Vega\s*(56|64)\b|Radeon\s*VII\b|Radeon\s*(\(TM\)\s*)?Pro\b|\bR[579]\s*M?\d{3}|\bHD\s*\d{4}M?\b(?![DG])", RegexOptions.IgnoreCase)]
    private static partial Regex RadeonCard();

    [GeneratedRegex(@"Radeon\s*(?:\(TM\)\s*)?RX\s*([5-9]\d{3})(?:\s*(XTX|XT|GRE))?(?:\s*Series)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex DesktopRadeon();

    [GeneratedRegex(@"Ryzen AI ([579]) (HX )?(\d{3})\b", RegexOptions.IgnoreCase)]
    private static partial Regex RyzenAi();

    [GeneratedRegex(@"Ryzen ([3579]) (\d{4}[A-Z0-9]*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Ryzen();

    // MSI adds its internal number: "B550M PRO-VDH (MS-7C95)".
    [GeneratedRegex(@"\s*\([^)]*\)\s*$")]
    private static partial Regex MarketingName();
}

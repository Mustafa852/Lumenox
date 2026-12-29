using System.Globalization;

namespace ControlCenter.Core.SystemTools;

/// <summary>Constants and parsing for the VESA Monitor Control Command Set used over DDC/CI.</summary>
public static class Mccs
{
    public const byte Brightness = 0x10;
    public const byte Contrast = 0x12;
    public const byte ColorPreset = 0x14;
    public const byte InputSource = 0x60;
    public const byte Volume = 0x62;
    public const byte Sharpness = 0x87;

    /// <summary>
    /// Returns the allowed values a capability string lists for a feature, for example
    /// "vcp(10 12 60(0F 11 12))" gives 0x0F, 0x11 and 0x12 for feature 0x60.
    /// </summary>
    public static IReadOnlyList<int> ParseAllowedValues(string? capabilities, byte featureCode)
    {
        if (string.IsNullOrWhiteSpace(capabilities))
        {
            return Array.Empty<int>();
        }

        var start = capabilities.IndexOf("vcp(", StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return Array.Empty<int>();
        }

        var depth = 1;
        var token = string.Empty;
        var lastFeature = -1;
        var values = new List<int>();
        for (var i = start + 4; i < capabilities.Length && depth > 0; i++)
        {
            var c = capabilities[i];
            if (Uri.IsHexDigit(c))
            {
                token += c;
                continue;
            }

            if (token.Length > 0)
            {
                if (int.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed))
                {
                    if (depth == 1)
                    {
                        lastFeature = parsed;
                    }
                    else if (depth == 2 && lastFeature == featureCode)
                    {
                        values.Add(parsed);
                    }
                }

                token = string.Empty;
            }

            if (c == '(')
            {
                depth++;
            }
            else if (c == ')')
            {
                depth--;
            }
        }

        return values;
    }

    public static string InputSourceName(int value) => value switch
    {
        0x01 => "VGA 1",
        0x02 => "VGA 2",
        0x03 => "DVI 1",
        0x04 => "DVI 2",
        0x0F => "DisplayPort 1",
        0x10 => "DisplayPort 2",
        0x11 => "HDMI 1",
        0x12 => "HDMI 2",
        0x13 => "HDMI 3",
        0x1B => "USB-C",
        _ => $"0x{value:X2}"
    };

    public static string ColorPresetName(int value) => value switch
    {
        0x01 => "sRGB",
        0x02 => "Native",
        0x03 => "4000 K",
        0x04 => "5000 K",
        0x05 => "6500 K",
        0x06 => "7500 K",
        0x08 => "9300 K",
        0x09 => "10000 K",
        0x0A => "11500 K",
        0x0B => "User 1",
        0x0C => "User 2",
        0x0D => "User 3",
        _ => $"0x{value:X2}"
    };
}

using System.Text.RegularExpressions;

namespace ControlCenter.Core;

/// <summary>"AMD Ryzen 5 5500 6-Core Processor" is a "Ryzen 5 5500" to everybody who owns one.</summary>
public static partial class PartNames
{
    public static string Short(string name)
    {
        var text = Extras().Replace(name, " ");
        text = Spaces().Replace(text, " ").Trim();
        return text.Length > 0 ? text : name.Trim();
    }

    [GeneratedRegex(@"\((R|TM|C)\)|®|™|\b(AMD|Intel|NVIDIA|GeForce|Radeon Graphics|CPU|Processor|\d+-Core|\d+th Gen|with)\b|@.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Extras();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

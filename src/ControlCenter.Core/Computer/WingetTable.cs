using System.Text.RegularExpressions;

namespace ControlCenter.Core.Computer;

/// <summary>Reads the table winget prints. Its headings follow the Windows language, so only the shape of a row counts.</summary>
public static partial class WingetTable
{
    public static IReadOnlyList<ProgramUpdate> Parse(string output)
    {
        var lines = output.Split('\n').Select(line => line.TrimEnd()).ToArray();
        var ruler = Array.FindIndex(lines, line => line.Length > 10 && line.All(letter => letter == '-'));
        if (ruler < 0)
        {
            return [];
        }

        // The first line that is no row ends the table; a summary sentence follows.
        return lines.Skip(ruler + 1).Select(line => Row().Match(line)).TakeWhile(match => match.Success)
            .Select(match => new ProgramUpdate(
                match.Groups["name"].Value, match.Groups["id"].Value, match.Groups["installed"].Value, match.Groups["available"].Value))
            .ToArray();
    }

    // Name may contain spaces. Id always has a dot and a version always has a digit.
    [GeneratedRegex(@"^(?<name>\S.*?)\s+(?<id>[^\s.]+\.\S+)\s+(?<installed>(?:[<>]\s)?\S+)\s+(?<available>\S*\d\S*)$")]
    private static partial Regex Row();
}

using System.Text.RegularExpressions;

namespace ControlCenter.Core.Games;

/// <summary>Takes the name of the user out of a text that will be handed to somebody else.</summary>
public static partial class PrivateText
{
    /// <param name="profile">The folder of the user, whose name may contain spaces.</param>
    public static string WithoutNames(string text, string profile)
    {
        if (profile.TrimEnd('\\') is { Length: > 3 } folder)
        {
            text = text.Replace(folder, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase)
                .Replace(folder.Replace('\\', '/'), "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        }

        return OtherUser().Replace(text, "$1…");
    }

    [GeneratedRegex(@"([\\/]Users[\\/])[^\\/\r\n""”]+", RegexOptions.IgnoreCase)]
    private static partial Regex OtherUser();
}

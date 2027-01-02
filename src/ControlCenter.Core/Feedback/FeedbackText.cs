namespace ControlCenter.Core.Feedback;

public enum FeedbackKind
{
    Bug,
    Idea,
    Opinion
}

/// <summary>Turns what somebody wrote into the filled-in page on GitHub. Nothing is sent from here.</summary>
public static class FeedbackText
{
    private const string Page = "https://github.com/Mustafa852/Lumenox/issues/new";

    /// <summary>Windows opens no longer addresses reliably.</summary>
    public const int LongestAddress = 2000;

    /// <summary>The first line, short enough for a list.</summary>
    public static string Title(string message)
    {
        const int longest = 70;
        var line = message.Trim().Split('\n')[0].Trim();
        return line.Length <= longest ? line : line[..longest].TrimEnd() + "…";
    }

    /// <param name="paste">Shown in the box instead when the text is too long for an address.</param>
    /// <returns>The address, and whether the text has to be pasted there.</returns>
    public static (string Address, bool MustPaste) For(FeedbackKind kind, string title, string text, string paste)
    {
        string Make(string body) => $"{Page}?template={kind.ToString().ToLowerInvariant()}.yml"
            + $"&title={Uri.EscapeDataString(title)}&text={Uri.EscapeDataString(body)}";
        return Make(text) is { Length: <= LongestAddress } whole ? (whole, false) : (Make(paste), true);
    }
}

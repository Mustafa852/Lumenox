using System.Text;

namespace ControlCenter.Core;

/// <summary>Finds texts whatever letters the keyboard has: "sifirla" finds "sıfırla".</summary>
public static class SearchText
{
    public static string Fold(string text)
    {
        var folded = new StringBuilder(text.Length);
        foreach (var letter in text)
        {
            folded.Append(letter switch
            {
                'I' or 'İ' or 'ı' => 'i',
                'ş' or 'Ş' => 's',
                'ç' or 'Ç' => 'c',
                'ğ' or 'Ğ' => 'g',
                'ö' or 'Ö' => 'o',
                'ü' or 'Ü' => 'u',
                'â' or 'Â' => 'a',
                _ => char.ToLowerInvariant(letter)
            });
        }

        return folded.ToString();
    }

    /// <summary>
    /// How well a text answers what was typed, or 0 when a word of it appears nowhere. Hits at the start of the title count
    /// most, then the start of any word of it, then the description.
    /// </summary>
    public static int Score(string typed, string title, string body)
    {
        var words = Fold(typed).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var (foldedTitle, foldedBody) = (Fold(title), Fold(body));
        var score = 0;
        foreach (var word in words)
        {
            var at = foldedTitle.IndexOf(word, StringComparison.Ordinal);
            var points = at == 0 ? 8
                : at > 0 && (foldedTitle.Contains(" " + word, StringComparison.Ordinal) || foldedTitle[at - 1] is '(' or '"') ? 6
                : at > 0 ? 4
                : foldedBody.Contains(word, StringComparison.Ordinal) ? 1 : 0;
            if (points == 0)
            {
                return 0;
            }

            score += points;
        }

        return score;
    }
}

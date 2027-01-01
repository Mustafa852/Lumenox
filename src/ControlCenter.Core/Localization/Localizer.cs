using System.Globalization;
using System.Text.Json;

namespace ControlCenter.Core.Localization;

/// <summary>Turkish and English strings. UI bindings use the indexer and refresh when the language changes.</summary>
public sealed class Localizer : ObservableObject
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Turkish = new(() => Load("tr"));
    private static readonly Lazy<IReadOnlyDictionary<string, string>> English = new(() => Load("en"));
    private IReadOnlyDictionary<string, string> _current;

    public Localizer(string language = "tr")
    {
        Language = Normalize(language);
        _current = Table(Language);
    }

    public static Localizer Instance { get; } = new();

    public event EventHandler? LanguageChanged;

    public string Language { get; private set; }

    public string this[string key] => _current.TryGetValue(key, out var value) ? value : key;

    public bool Contains(string key) => _current.ContainsKey(key);

    public string Format(string key, params object?[] arguments) =>
        string.Format(CultureInfo.CurrentCulture, this[key], arguments);

    public void SetLanguage(string language)
    {
        var normalized = Normalize(language);
        if (normalized == Language)
        {
            return;
        }

        Language = normalized;
        _current = Table(normalized);
        Raise(nameof(Language));
        Raise("Item[]");
        LanguageChanged?.Invoke(this, EventArgs.Empty);
    }

    public static IReadOnlyDictionary<string, string> Table(string language) =>
        Normalize(language) == "en" ? English.Value : Turkish.Value;

    private static string Normalize(string? language) =>
        string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "tr";

    private static IReadOnlyDictionary<string, string> Load(string language)
    {
        using var stream = typeof(Localizer).Assembly
            .GetManifestResourceStream($"ControlCenter.Core.Localization.{language}.json")
            ?? throw new InvalidOperationException($"Missing language resource: {language}");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"Empty language resource: {language}");
    }
}

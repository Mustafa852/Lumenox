using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ControlCenter.Core.Computer;

/// <summary>
/// The lookup behind NVIDIA's own driver page. It is not documented, so every surprise is an error
/// and the page then says "could not be checked".
/// </summary>
public sealed class NvidiaDriverClient(HttpClient http) : INvidiaDrivers
{
    private const string Lists = "https://www.nvidia.com/Download/API/lookupValueSearch.aspx?TypeID=";
    private const string Lookup = "https://gfwsl.geforce.com/services_toolkit/services/com/nvidia/services/AjaxDriverService.php"
        + "?func=DriverManualLookup&languageCode=1033&isWHQL=1&dch=1&sort1=0&numberOfResults=1";

    public async Task<LatestDriver> FindAsync(string card, bool isLaptop, int windowsBuild, CancellationToken cancellationToken = default)
    {
        var series = WebText.GetAsync(http, Lists + "2", cancellationToken);
        var products = WebText.GetAsync(http, Lists + "3", cancellationToken);
        await Task.WhenAll(series, products);
        var product = FindProduct(card, isLaptop, await series, await products)
            ?? throw new InvalidDataException("NVIDIA does not list this card.");
        var system = windowsBuild >= 22000 ? 135 : 57;
        return ParseAnswer(await WebText.GetAsync(http, $"{Lookup}&pfid={product}&osID={system}", cancellationToken));
    }

    /// <summary>Some names exist twice, once for laptops. Returns null unless exactly one product fits.</summary>
    public static int? FindProduct(string card, bool isLaptop, string seriesXml, string productsXml)
    {
        var laptopSeries = Values(seriesXml)
            .Where(item => item.Name.Contains("Notebook", StringComparison.OrdinalIgnoreCase))
            .Select(item => item.Value).ToHashSet();
        var wanted = Simplify(card);
        var matches = Values(productsXml).Where(item => Simplify(item.Name) == wanted).ToArray();
        if (matches.Length > 1)
        {
            matches = matches.Where(item => laptopSeries.Contains(item.Parent) == isLaptop).ToArray();
        }

        return matches.Select(item => item.Value).Distinct().ToArray() is [var only]
            && int.TryParse(only, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    public static LatestDriver ParseAnswer(string json)
    {
        using var document = JsonDocument.Parse(json);
        var driver = document.RootElement.GetProperty("IDS")[0].GetProperty("downloadInfo");
        string Text(string name) => driver.GetProperty(name).GetString() ?? string.Empty;
        if (Text("Success") != "1" || !Version.TryParse(Text("Version"), out _))
        {
            throw new InvalidDataException("NVIDIA returned no driver.");
        }

        var date = DateOnly.TryParseExact(Text("ReleaseDateTime"), "ddd MMM dd, yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
            ? day
            : (DateOnly?)null;
        var page = Uri.TryCreate(Text("DetailsURL"), UriKind.Absolute, out var uri) && uri is { Scheme: "https", Host: "www.nvidia.com" }
            ? uri.AbsoluteUri
            : "https://www.nvidia.com/Download/index.aspx";
        return new LatestDriver(Text("Version"), date, page);
    }

    private static string Simplify(string name) => string.Join(' ', name.ToUpperInvariant()
        .Replace("NVIDIA", " ").Replace("(TM)", " ").Replace("(R)", " ")
        .Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static IEnumerable<(string Parent, string Name, string Value)> Values(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
        return XDocument.Load(reader).Descendants("LookupValue").Select(item => (
            (string?)item.Attribute("ParentID") ?? string.Empty,
            ((string?)item.Element("Name") ?? string.Empty).Trim(),
            ((string?)item.Element("Value") ?? string.Empty).Trim())).ToArray();
    }
}

/// <summary>Reads the version from AMD's public page for a chipset.</summary>
public sealed partial class AmdChipsetClient(HttpClient http) : IAmdChipsetDrivers
{
    public async Task<LatestDriver> FindAsync(string socket, string chipset, int windowsBuild, CancellationToken cancellationToken = default)
    {
        var page = PageFor(socket, chipset);
        var (version, date) = Parse(await WebText.GetAsync(http, page, cancellationToken), windowsBuild);
        return new LatestDriver(version, date, page);
    }

    public static string PageFor(string socket, string chipset) =>
        $"https://www.amd.com/en/support/downloads/drivers.html/chipsets/{socket}/{chipset.ToLowerInvariant()}.html";

    /// <summary>What the page says about this Windows, without its markup.</summary>
    internal static string Section(string html, int windowsBuild)
    {
        var text = Spaces().Replace(WebUtility.HtmlDecode(Tags().Replace(Scripts().Replace(html, " "), " ")), " ");
        var heading = windowsBuild >= 22000 ? "Windows 11 - 64-Bit Edition" : "Windows 10 - 64-Bit Edition";
        var start = text.IndexOf(heading, StringComparison.Ordinal);
        if (start < 0)
        {
            throw new InvalidDataException("AMD's page has changed.");
        }

        var section = text[(start + heading.Length)..];
        var end = section.IndexOf("- 64-Bit Edition", StringComparison.Ordinal);
        return end < 0 ? section : section[..end];
    }

    public static (string Version, DateOnly? Date) Parse(string html, int windowsBuild)
    {
        var match = Driver().Match(Section(html, windowsBuild));
        if (!match.Success)
        {
            throw new InvalidDataException("AMD's page has changed.");
        }

        return (match.Groups[1].Value,
            DateOnly.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null);
    }

    [GeneratedRegex("<(script|style)[^>]*>.*?</\\1>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex Scripts();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"AMD Chipset Drivers Revision Number (\d+(?:\.\d+){2,3}) (?:.{0,40}?Release Date (\d{4}-\d{2}-\d{2}))?")]
    private static partial Regex Driver();
}

/// <summary>Reads the version of AMD's graphics software from the public page of a card or processor.</summary>
public sealed partial class AmdGraphicsClient(HttpClient http) : IAmdGraphicsDrivers
{
    public async Task<LatestDriver> FindAsync(string page, int windowsBuild, CancellationToken cancellationToken = default)
    {
        var (version, date) = Parse(await WebText.GetAsync(http, page, cancellationToken), windowsBuild);
        return new LatestDriver(version, date, page);
    }

    public static (string Version, DateOnly? Date) Parse(string html, int windowsBuild)
    {
        var match = Driver().Match(AmdChipsetClient.Section(html, windowsBuild));
        return match.Success
            ? (match.Groups[1].Value,
                DateOnly.TryParseExact(match.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null)
            : throw new InvalidDataException("AMD's page has changed.");
    }

    // Optional versions are for trying things out, so only the recommended one counts.
    [GeneratedRegex(@"Revision Number Adrenalin (\d+\.\d+\.\d+) \(?WHQL.{0,40}?(?:Release Date (\d{4}-\d{2}-\d{2})|$)")]
    private static partial Regex Driver();
}

internal static class WebText
{
    private const int MaximumBytes = 5 * 1024 * 1024;

    /// <summary>One lost answer should not leave a part unchecked for the day, so it asks a second time.</summary>
    public static async Task<string> GetAsync(HttpClient http, string address, CancellationToken cancellationToken)
    {
        try
        {
            return await AskAsync(http, address, cancellationToken);
        }
        catch (HttpRequestException exception) when (exception.StatusCode is null or >= HttpStatusCode.InternalServerError)
        {
            await Task.Delay(TimeSpan.FromSeconds(1), cancellationToken);
            return await AskAsync(http, address, cancellationToken);
        }
    }

    private static async Task<string> AskAsync(HttpClient http, string address, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaximumBytes, timeout.Token);
        return await response.Content.ReadAsStringAsync(timeout.Token);
    }
}

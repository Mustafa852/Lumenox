using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using ControlCenter.Core.Computer;

namespace ControlCenter.Core.Feedback;

/// <summary>
/// What somebody who switched statistics on tells once a week. It carries nothing that recognises a person or a
/// computer: no name, no number, no time. Together with the server (server/statistics) this is all there is.
/// </summary>
public static partial class UsageReport
{
    private static readonly int[] MemorySizes = [8, 16, 24, 32, 48, 64];

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static string Write(Version version, int windowsBuild, string language, ComputerFacts facts, IEnumerable<string> pages)
    {
        var report = new Dictionary<string, object>
        {
            ["version"] = version.ToString(3),
            ["windows"] = $"{(windowsBuild >= 22000 ? 11 : 10)} {windowsBuild}",
            ["language"] = language,
            ["device"] = facts.IsLaptop ? "laptop" : "desktop"
        };
        if (HardwareNames.MainCard(facts.Graphics) is { } card && Graphics().IsMatch(card.Name))
        {
            report["graphics"] = card.Name;
        }

        if (facts.Memory is { Count: > 0 } modules)
        {
            report["memory"] = Memory(modules.Sum(module => module.Bytes));
        }

        report["pages"] = pages.Distinct().Order(StringComparer.Ordinal).ToArray();
        return JsonSerializer.Serialize(report, Options);
    }

    /// <summary>Only the size class: an unusual amount could single somebody out.</summary>
    private static string Memory(long bytes)
    {
        var size = (int)Math.Round(bytes / (double)(1L << 30));
        return size < MemorySizes[0] ? "<8 GB" : size > MemorySizes[^1] ? ">64 GB" : $"{MemorySizes.Last(known => known <= size)} GB";
    }

    // The same rule as on the server.
    [GeneratedRegex(@"^(NVIDIA|AMD|Radeon|Intel)[A-Za-z0-9 ()-]{0,60}\z")]
    private static partial Regex Graphics();
}

/// <summary>Where the weekly report goes.</summary>
public interface IUsageServer
{
    /// <summary>False in builds without an address. Lumenox then does not offer statistics at all.</summary>
    bool Exists { get; }

    Task SendAsync(string report, CancellationToken cancellationToken = default);
}

/// <param name="address">Empty when there is no server.</param>
public sealed class UsageServer(HttpClient http, string address) : IUsageServer
{
    public bool Exists => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public async Task SendAsync(string report, CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(report, Encoding.UTF8, "application/json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var answer = await http.PostAsync(address, content, limit.Token);
        answer.EnsureSuccessStatusCode();
    }
}

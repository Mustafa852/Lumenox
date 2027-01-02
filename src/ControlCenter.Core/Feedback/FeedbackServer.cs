using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace ControlCenter.Core.Feedback;

/// <summary>What somebody wrote, in the parts that were shown before. Empty parts are left out.</summary>
/// <param name="Contact">Only if the user wants an answer.</param>
public sealed record FeedbackMessage(FeedbackKind Kind, string Text, string Contact, string Computer, string Crashes)
{
    // The server refuses anything longer.
    public const int LongestText = 4000;
    public const int LongestContact = 100;
    public const int LongestComputer = 1000;
    public const int LongestCrashes = 40_000;
}

public enum FeedbackAnswer
{
    Arrived,

    /// <summary>The limit against spam, for this connection or for everybody, is reached for today.</summary>
    TooMany
}

/// <summary>Takes messages for the developer, so that nobody needs an account anywhere.</summary>
public interface IFeedbackServer
{
    /// <summary>False in builds without an address. Then only GitHub and copying are offered.</summary>
    bool Exists { get; }

    /// <exception cref="HttpRequestException">The message did not arrive.</exception>
    Task<FeedbackAnswer> SendAsync(FeedbackMessage message, CancellationToken cancellationToken = default);
}

/// <param name="address">Empty when there is no server.</param>
public sealed class FeedbackServer(HttpClient http, string address) : IFeedbackServer
{
    private static readonly JsonSerializerOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public bool Exists => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

    public static string Write(FeedbackMessage message)
    {
        var parts = new (string Name, string Value)[]
        {
            ("text", message.Text), ("contact", message.Contact), ("computer", message.Computer), ("crashes", message.Crashes)
        };
        return JsonSerializer.Serialize(
            parts.Where(part => part.Value.Length > 0).Prepend(("kind", message.Kind.ToString().ToLowerInvariant())).ToDictionary(part => part.Item1, part => part.Item2),
            Options);
    }

    public async Task<FeedbackAnswer> SendAsync(FeedbackMessage message, CancellationToken cancellationToken = default)
    {
        using var content = new StringContent(Write(message), Encoding.UTF8, "application/json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            using var answer = await http.PostAsync(address, content, limit.Token);
            if (answer.StatusCode == HttpStatusCode.TooManyRequests)
            {
                return FeedbackAnswer.TooMany;
            }

            answer.EnsureSuccessStatusCode();
            return FeedbackAnswer.Arrived;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new HttpRequestException("The server did not answer in time.", exception);
        }
    }
}

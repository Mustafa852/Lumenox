using System.Text.Json;

namespace ControlCenter.Core.Computer;

/// <summary>Asks every source at once and keeps the answers for a day. One failing source never affects the others.</summary>
public sealed class OnlineChecker(
    INvidiaDrivers nvidia,
    IAmdChipsetDrivers amd,
    IWindowsUpdateDrivers windowsUpdate,
    IProgramUpdates programs,
    string path,
    TimeSpan? sourceTimeout = null)
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);
    private readonly TimeSpan _sourceTimeout = sourceTimeout ?? TimeSpan.FromSeconds(90);
    private bool _triedThisSession;

    public OnlineAnswers Answers { get; private set; } = Load(path);

    public bool IsDue(DateTimeOffset now) =>
        Answers.CheckedAt is not { } checkedAt
        || now - checkedAt >= Lifetime
        || checkedAt > now // The clock was moved back.
        || (!Answers.IsComplete && !_triedThisSession);

    public async Task CheckAsync(ComputerFacts facts, CancellationToken cancellationToken = default)
    {
        var answers = new OnlineAnswers { IsComplete = true };
        var work = AskForUpdates(answers, cancellationToken);
        foreach (var card in (facts.Graphics ?? []).Select(card => card.Name).Where(HardwareNames.IsNvidia).Distinct())
        {
            work.Add(AskAsync(answers,
                token => nvidia.FindAsync(card, facts.IsLaptop, facts.WindowsBuild, token),
                found => answers.Nvidia[card] = found, cancellationToken));
        }

        if (HardwareNames.AmdChipset(facts) is var (socket, chipset))
        {
            work.Add(AskAsync(answers,
                token => amd.FindAsync(socket, chipset, facts.WindowsBuild, token),
                found => answers.AmdChipsets[chipset] = found, cancellationToken));
        }

        await Task.WhenAll(work);
        answers.CheckedAt = DateTimeOffset.Now;
        _triedThisSession = true;
        Keep(answers);
    }

    /// <summary>Asks again only for what Lumenox can install; the makers' answers stay as they are.</summary>
    public async Task CheckUpdatesAsync(CancellationToken cancellationToken = default)
    {
        var answers = new OnlineAnswers
        {
            CheckedAt = Answers.CheckedAt, IsComplete = Answers.IsComplete, Nvidia = Answers.Nvidia, AmdChipsets = Answers.AmdChipsets
        };
        await Task.WhenAll(AskForUpdates(answers, cancellationToken));
        Keep(answers);
    }

    private List<Task> AskForUpdates(OnlineAnswers answers, CancellationToken cancellationToken) =>
    [
        AskAsync(answers, windowsUpdate.SearchAsync, found => answers.WindowsUpdate = found.ToList(), cancellationToken),
        AskAsync(answers, programs.ListAsync, found => answers.Programs = found.ToList(), cancellationToken)
    ];

    private void Keep(OnlineAnswers answers)
    {
        Answers = answers;
        try
        {
            AtomicFile.WriteAllText(path, JsonSerializer.Serialize(answers, Options));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The answers are still shown; they are only asked for again next time.
        }
    }

    private async Task AskAsync<T>(OnlineAnswers answers, Func<CancellationToken, Task<T>> ask, Action<T> use, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_sourceTimeout);
        try
        {
            // WaitAsync as well: Windows Update cannot be interrupted once it is searching.
            var found = await Task.Run(() => ask(limit.Token), limit.Token).WaitAsync(limit.Token);
            lock (answers)
            {
                use(found);
            }
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            // Whatever went wrong, the answer stays missing and the page says it could not be checked.
            lock (answers)
            {
                answers.IsComplete = false;
            }
        }
    }

    private static OnlineAnswers Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<OnlineAnswers>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}

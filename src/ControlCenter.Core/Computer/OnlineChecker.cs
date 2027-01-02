using System.Text.Json;

namespace ControlCenter.Core.Computer;

/// <summary>Asks every source at once and keeps the answers for a day. One failing source never affects the others.</summary>
public sealed class OnlineChecker(
    INvidiaDrivers nvidia,
    IAmdChipsetDrivers amd,
    IAmdGraphicsDrivers radeon,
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

    /// <param name="facts">A part nobody asked about yet, such as a new card, does not wait for the next day.</param>
    public bool IsDue(DateTimeOffset now, ComputerFacts? facts = null) =>
        Answers.CheckedAt is not { } checkedAt
        || now - checkedAt >= Lifetime
        || checkedAt > now // The clock was moved back.
        || (!_triedThisSession && (!Answers.IsComplete || (facts is not null && Misses(facts))));

    private bool Misses(ComputerFacts facts) =>
        Nvidia(facts).Any(card => !Answers.Nvidia.ContainsKey(card))
        || Radeons(facts).Any(card => !Answers.AmdGraphics.ContainsKey(card.Name))
        || (HardwareNames.AmdChipset(facts) is var (_, chipset) && !Answers.AmdChipsets.ContainsKey(chipset));

    private static IEnumerable<string> Nvidia(ComputerFacts facts) =>
        (facts.Graphics ?? []).Select(card => card.Name).Where(HardwareNames.IsNvidia).Distinct();

    private static IEnumerable<(string Name, string Page)> Radeons(ComputerFacts facts) =>
        (facts.Graphics ?? []).Select(card => (card.Name, Page: HardwareNames.AmdDriverPage(card.Name, facts.Processor?.Name)))
            .Where(card => card.Page is not null).Select(card => (card.Name, card.Page!)).Distinct();

    public async Task CheckAsync(ComputerFacts facts, CancellationToken cancellationToken = default)
    {
        var answers = new OnlineAnswers { IsComplete = true };
        var work = AskForUpdates(answers, cancellationToken);
        foreach (var (name, page) in Radeons(facts))
        {
            work.Add(AskAsync(answers, token => radeon.FindAsync(page, facts.WindowsBuild, token),
                found => answers.AmdGraphics[name] = found, cancellationToken));
        }

        foreach (var card in Nvidia(facts))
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
            CheckedAt = Answers.CheckedAt, IsComplete = Answers.IsComplete, Nvidia = Answers.Nvidia,
            AmdGraphics = Answers.AmdGraphics, AmdChipsets = Answers.AmdChipsets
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

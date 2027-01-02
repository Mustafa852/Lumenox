using ControlCenter.Core.Computer;

namespace ControlCenter.Core.Games;

/// <summary>What the records point to first. Only trying the steps shows what it really was.</summary>
public enum GraphicsSuspect
{
    /// <summary>The card was very hot in the minute before.</summary>
    Heat,

    /// <summary>The hardware reported errors, or the computer simply went off, at the same moments.</summary>
    Hardware,

    /// <summary>It began after the driver was installed.</summary>
    NewDriver,

    /// <summary>It always happens in the same game.</summary>
    OneGame,
    OldDriver,

    /// <summary>It happens in different games, so none of them is to blame alone.</summary>
    ManyGames,
    Unclear,

    /// <summary>Windows wrote nothing down, which is not proof that nothing happened.</summary>
    NoRecord,
    NotReadable
}

/// <summary>Tried one at a time, because otherwise nobody knows what helped.</summary>
public enum GraphicsStep
{
    /// <summary>Back to the speeds of the maker.</summary>
    Tuning,
    DriverBack,
    Driver,
    ShaderCache,
    GameFiles,
    Heat,
    Power,

    /// <summary>Fewer frames: if that helps, it points to power, heat or the card.</summary>
    Load,
    Card
}

/// <param name="Crashes">When it happened, the newest first. Errors within a few minutes are one.</param>
/// <param name="Game">The only game it happens in.</param>
public sealed record GraphicsFindings(
    GraphicsSuspect Suspect, IReadOnlyList<DateTimeOffset> Crashes, IReadOnlyList<Phrase> Evidence, IReadOnlyList<GraphicsStep> Steps,
    InstalledGame? Game = null)
{
    public int CountSince(DateTimeOffset time) => Crashes.Count(at => at > time);
}

/// <summary>Why the graphics card or its driver keeps crashing. Pure: records and facts in, findings out.</summary>
public static class GraphicsCheck
{
    /// <summary>Close to where the makers begin to slow their cards down.</summary>
    public const int VeryHot = 87;
    private const int OldDriverDays = 180;

    /// <summary>A driver is suspected when it was quiet this long before it came and began within as many days.</summary>
    private const int QuietDays = 14;
    private static readonly TimeSpan SameCrash = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Nearby = TimeSpan.FromMinutes(5);

    /// <summary>Programs that can change the speed or voltage of a card, by the name they run under.</summary>
    private static readonly Dictionary<string, string> TuningPrograms = new(StringComparer.OrdinalIgnoreCase)
    {
        ["MSIAfterburner"] = "MSI Afterburner", ["PrecisionX_x64"] = "EVGA Precision X1", ["GPUTweakII"] = "ASUS GPU Tweak",
        ["GPUTweakIII"] = "ASUS GPU Tweak", ["FireStorm"] = "ZOTAC FireStorm", ["ThunderMaster"] = "Palit ThunderMaster"
    };

    private sealed class Crash(DateTimeOffset at)
    {
        public DateTimeOffset First { get; } = at;
        public DateTimeOffset Last { get; set; } = at;
        public int? Degrees { get; set; }
        public bool IsNear(DateTimeOffset at) => at >= First - Nearby && at <= Last + Nearby;
    }

    public static IReadOnlyList<string> TuningAmong(IEnumerable<string> running) =>
        running.Select(name => TuningPrograms.GetValueOrDefault(name)).OfType<string>().Distinct().Order().ToArray();

    /// <param name="tuning">Programs that are open and can change the speed of the card.</param>
    public static GraphicsFindings Build(CrashRecords records, ComputerFacts facts, IReadOnlyList<string> tuning, DateTimeOffset now)
    {
        var events = records.Events ?? [];
        var games = CrashReport.Games(records).ToArray();
        var moments = events.Where(item => item.Kind is SystemEventKind.GraphicsReset or SystemEventKind.GraphicsStop)
            .Select(item => (item.At, item.GpuTemperature))
            .Concat(games.Where(item => CrashReport.Judge(item.Crash, events).Cause == CrashCause.Graphics).Select(item => (item.Crash.At, item.Crash.GpuTemperature)))
            .OrderBy(item => item.At);
        var crashes = new List<Crash>();
        foreach (var (at, degrees) in moments)
        {
            if (crashes.LastOrDefault() is not { } open || at - open.Last > SameCrash)
            {
                crashes.Add(open = new Crash(at));
            }

            open.Last = at;
            open.Degrees = degrees is null ? open.Degrees : Math.Max(degrees.Value, open.Degrees ?? 0);
        }

        var evidence = new List<Phrase>();
        var card = CardAmong(facts.Graphics);
        var restarts = events.Where(item => item.Kind == SystemEventKind.SuddenRestart).ToArray();
        if (crashes.Count == 0)
        {
            if (restarts.Length > 0)
            {
                evidence.Add(new Phrase("Graphics.Evidence.Restarts", restarts.Length, Day(restarts.Max(item => item.At))));
            }

            AddDriver(evidence, card, [], records.EventsFrom, now);
            return new GraphicsFindings(
                records.Events is null || records.Crashes is null ? GraphicsSuspect.NotReadable : GraphicsSuspect.NoRecord, [], evidence,
                Steps(restarts.Length > 0 ? GraphicsSuspect.Hardware : GraphicsSuspect.NoRecord, null));
        }

        var from = records.EventsFrom ?? crashes[0].First;
        evidence.Add(new Phrase("Graphics.Evidence.Count", Math.Max(1, (int)Math.Ceiling((now - from).TotalDays)), crashes.Count, Day(crashes[^1].Last)));
        if (events.Count(item => item.Kind == SystemEventKind.GraphicsStop) is > 0 and var stops)
        {
            evidence.Add(new Phrase("Graphics.Evidence.Stops", stops));
        }

        var inGames = crashes.Select(crash => games.Where(item => crash.IsNear(item.Crash.At)).Select(item => item.Name).Distinct().ToArray()).ToArray();
        var names = inGames.SelectMany(item => item).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length > 0)
        {
            evidence.Add(new Phrase("Graphics.Evidence.Games", string.Join(", ", names)));
        }

        var measured = crashes.Where(crash => crash.Degrees is not null).ToArray();
        evidence.Add(measured.Length > 0
            ? new Phrase("Graphics.Evidence.Heat", measured.Max(crash => crash.Degrees!.Value), measured.Length)
            : new Phrase("Graphics.Evidence.NoHeat"));
        var broken = crashes.Count(crash => events.Any(item => item.Kind == SystemEventKind.HardwareError && crash.IsNear(item.At)));
        if (broken > 0)
        {
            evidence.Add(new Phrase("Graphics.Evidence.Hardware", broken));
        }

        var off = crashes.Count(crash => restarts.Any(item => crash.IsNear(item.At)));
        if (off > 0)
        {
            evidence.Add(new Phrase("Graphics.Evidence.Off", off));
        }

        var isNew = AddDriver(evidence, card, crashes, records.EventsFrom, now);
        if (tuning.Count > 0)
        {
            evidence.Add(new Phrase("Graphics.Evidence.Tuning", string.Join(", ", tuning)));
        }

        var suspect = measured.Count(crash => crash.Degrees >= VeryHot) * 2 > measured.Length ? GraphicsSuspect.Heat
            : broken + off > 0 ? GraphicsSuspect.Hardware
            : isNew ? GraphicsSuspect.NewDriver
            : crashes.Count >= 3 && names.Length == 1 && inGames.All(item => item.Length == 1) ? GraphicsSuspect.OneGame
            : IsOld(card, now) ? GraphicsSuspect.OldDriver
            : names.Length > 1 ? GraphicsSuspect.ManyGames
            : GraphicsSuspect.Unclear;
        var game = suspect == GraphicsSuspect.OneGame ? games.First(item => item.Name.Equals(names[0], StringComparison.OrdinalIgnoreCase)).Installed : null;
        return new GraphicsFindings(suspect, crashes.Select(crash => crash.Last).Reverse().ToArray(), evidence, Steps(suspect, game), game);
    }

    /// <summary>What fits the suspicion comes first; after that, what is free and easy before what opens the computer.</summary>
    private static IReadOnlyList<GraphicsStep> Steps(GraphicsSuspect suspect, InstalledGame? game)
    {
        GraphicsStep? first = suspect switch
        {
            GraphicsSuspect.Heat => GraphicsStep.Heat,
            GraphicsSuspect.Hardware => GraphicsStep.Power,
            GraphicsSuspect.NewDriver => GraphicsStep.DriverBack,
            GraphicsSuspect.OneGame when game?.SteamId is not null => GraphicsStep.GameFiles,
            GraphicsSuspect.OldDriver => GraphicsStep.Driver,
            _ => null
        };
        var usual = new[]
        {
            GraphicsStep.Tuning, suspect == GraphicsSuspect.NewDriver ? GraphicsStep.DriverBack : GraphicsStep.Driver, GraphicsStep.ShaderCache,
            GraphicsStep.Heat, GraphicsStep.Load, GraphicsStep.Power, GraphicsStep.Card
        };
        return first is { } step ? usual.Prepend(step).Distinct().ToArray() : usual;
    }

    /// <summary>A computer with two cards plays on the one that is not built into the processor.</summary>
    public static GraphicsCard? CardAmong(IReadOnlyList<GraphicsCard>? cards) =>
        cards?.FirstOrDefault(card => card.Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase))
        ?? cards?.FirstOrDefault(card => card.Name.Contains("Radeon RX", StringComparison.OrdinalIgnoreCase))
        ?? cards?.FirstOrDefault();

    /// <returns>Whether it began with this driver.</returns>
    private static bool AddDriver(
        List<Phrase> evidence, GraphicsCard? card, IReadOnlyList<Crash> crashes, DateTimeOffset? from, DateTimeOffset now)
    {
        if (card is null)
        {
            return false;
        }

        var isNew = false;
        if (crashes.Count > 0 && card.InstalledAt is { } installed && from is { } start && installed > start && installed < now)
        {
            var before = crashes.Count(crash => crash.First < installed);
            var after = crashes.Count - before;
            evidence.Add(new Phrase("Graphics.Evidence.Installed", Day(installed), before, after, Math.Max(1, (int)(installed - start).TotalDays)));
            isNew = before == 0 && after >= 2 && (installed - start).TotalDays >= QuietDays && (crashes[0].First - installed).TotalDays <= QuietDays;
        }

        if (card.DriverDate is { } date)
        {
            evidence.Add(new Phrase(IsOld(card, now) ? "Graphics.Evidence.OldDriver" : "Graphics.Evidence.Driver", card.Name, date));
        }

        return isNew;
    }

    private static bool IsOld(GraphicsCard? card, DateTimeOffset now) =>
        card?.DriverDate is { } date && DateOnly.FromDateTime(now.LocalDateTime).DayNumber - date.DayNumber > OldDriverDays;

    private static DateOnly Day(DateTimeOffset time) => DateOnly.FromDateTime(time.LocalDateTime);
}

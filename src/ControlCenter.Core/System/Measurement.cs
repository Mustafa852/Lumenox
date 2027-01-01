using System.Text.Json;

namespace ControlCenter.Core.SystemTools;

/// <summary>How many replies came back, how long they took on average, and how much that varied.</summary>
public sealed record PingSummary(int Sent, int Received, double? AverageMilliseconds, double? JitterMilliseconds)
{
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100d / Sent;

    public static PingSummary From(IReadOnlyList<PingResult> results)
    {
        var times = results.Where(result => result.Succeeded).Select(result => (double)result.RoundtripMilliseconds).ToArray();
        return new PingSummary(
            results.Count,
            times.Length,
            times.Length == 0 ? null : times.Average(),
            times.Length < 2 ? null : times.Zip(times.Skip(1), (first, second) => Math.Abs(second - first)).Average());
    }
}

/// <param name="FirmwareSeconds">Time the BIOS took, as Task Manager shows it.</param>
/// <param name="WindowsSeconds">From the Windows kernel starting until its services start.</param>
/// <param name="StartedAt">Tells two starts apart.</param>
public sealed record StartupTimes(double? FirmwareSeconds, double? WindowsSeconds, DateTimeOffset? StartedAt);

public interface IStartupClock
{
    Task<StartupTimes> ReadAsync(CancellationToken cancellationToken = default);
}

public interface IMouseMeter
{
    /// <summary>Listens for the given time. Null when the mouse hardly moved or Lumenox was not in front.</summary>
    Task<double?> MeasureAsync(TimeSpan duration, CancellationToken cancellationToken = default);
}

public static class PollingRate
{
    private const double WindowSeconds = 0.2;
    private const int MinimumWindows = 3;

    /// <summary>
    /// Reports per second while the mouse was really moving. A mouse is silent when it rests, so only the
    /// busier half of the time slices counts.
    /// </summary>
    public static double? From(IReadOnlyList<double> seconds)
    {
        if (seconds.Count == 0)
        {
            return null;
        }

        var start = seconds[0];
        // The last slice is usually cut short.
        var last = (int)((seconds[^1] - start) / WindowSeconds);
        var busy = seconds.Select(time => (int)((time - start) / WindowSeconds)).Where(slice => slice < last)
            .GroupBy(slice => slice).Select(slice => slice.Count()).Where(count => count / WindowSeconds >= 50)
            .OrderDescending().ToArray();
        if (busy.Length < MinimumWindows)
        {
            return null;
        }

        var upper = busy.Take((busy.Length + 1) / 2).ToArray();
        return upper[upper.Length / 2] / WindowSeconds;
    }
}

public sealed record Measurement(DateTimeOffset Time, PingSummary Ping, double? MouseHertz, StartupTimes Startup);

public enum MeasureKind
{
    Ping,
    PacketLoss,
    MouseRate,
    Firmware,
    WindowsStart
}

public enum MeasureVerdict
{
    Better,
    Worse,

    /// <summary>The difference is no larger than two measurements in a row would show.</summary>
    Same,

    /// <summary>One side is missing.</summary>
    Incomplete,

    /// <summary>Both measurements describe the same start of the computer.</summary>
    NotRestarted
}

public sealed record MeasureLine(MeasureKind Kind, double? Before, double? After, MeasureVerdict Verdict);

/// <summary>The two measurements that are compared. They are kept on disk because a restart often lies in between.</summary>
public sealed class MeasurementPair
{
    public Measurement? Before { get; set; }
    public Measurement? After { get; set; }

    public IReadOnlyList<MeasureLine> Compare()
    {
        var ping = Math.Max(2, Math.Max(Before?.Ping.JitterMilliseconds ?? 0, After?.Ping.JitterMilliseconds ?? 0));
        var restarted = Before?.Startup.StartedAt is not { } first || After?.Startup.StartedAt is not { } second
            || (second - first).Duration() > TimeSpan.FromSeconds(5);
        return
        [
            Line(MeasureKind.Ping, item => item.Ping.AverageMilliseconds, ping),
            // One lost packet of thirty is chance.
            Line(MeasureKind.PacketLoss, item => item.Ping.LossPercent, 5),
            Line(MeasureKind.MouseRate, item => item.MouseHertz, (Before?.MouseHertz ?? 0) * 0.1, higherIsBetter: true),
            Startup(MeasureKind.Firmware, item => item.Startup.FirmwareSeconds, 1),
            Startup(MeasureKind.WindowsStart, item => item.Startup.WindowsSeconds, 2)
        ];

        MeasureLine Startup(MeasureKind kind, Func<Measurement, double?> read, double tolerance)
        {
            var line = Line(kind, read, tolerance);
            return !restarted && line.Verdict != MeasureVerdict.Incomplete ? line with { Verdict = MeasureVerdict.NotRestarted } : line;
        }

        MeasureLine Line(MeasureKind kind, Func<Measurement, double?> read, double tolerance, bool higherIsBetter = false)
        {
            var before = Before is null ? null : read(Before);
            var after = After is null ? null : read(After);
            if (before is not { } old || after is not { } now)
            {
                return new(kind, before, after, MeasureVerdict.Incomplete);
            }

            var change = now - old;
            return new(kind, before, after, Math.Abs(change) <= tolerance ? MeasureVerdict.Same
                : change > 0 == higherIsBetter ? MeasureVerdict.Better : MeasureVerdict.Worse);
        }
    }
}

/// <summary>Takes measurements when the user asks, and remembers the last pair.</summary>
public sealed class Measurer
{
    public const string PingHost = "1.1.1.1";
    public const int PingCount = 30;
    private readonly Func<string, Task<PingResult>> _ping;
    private readonly IMouseMeter _mouse;
    private readonly IStartupClock _clock;
    private readonly TimeSpan _interval;
    private readonly string _path;

    public Measurer(Func<string, Task<PingResult>> ping, IMouseMeter mouse, IStartupClock clock, TimeSpan interval, string path)
    {
        _ping = ping;
        _mouse = mouse;
        _clock = clock;
        _interval = interval;
        _path = path;
        Pair = Load(path);
    }

    public MeasurementPair Pair { get; private set; }

    /// <summary>Roughly how long <see cref="TakeAsync"/> listens to the mouse.</summary>
    public TimeSpan Duration => _interval * PingCount;

    public async Task TakeAsync(bool after, CancellationToken cancellationToken = default)
    {
        var mouse = _mouse.MeasureAsync(Duration, cancellationToken);
        var clock = _clock.ReadAsync(cancellationToken);
        var replies = new List<Task<PingResult>>();
        for (var i = 0; i < PingCount; i++)
        {
            // Sent on time whether or not the last one was answered; waiting for lost ones would take a minute.
            replies.Add(_ping(PingHost));
            await Task.Delay(_interval, cancellationToken);
        }

        var result = new Measurement(DateTimeOffset.Now, PingSummary.From(await Task.WhenAll(replies)), await mouse, await clock);
        Pair = after ? new MeasurementPair { Before = Pair.Before, After = result } : new MeasurementPair { Before = result };
        AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(Pair));
    }

    public void Clear()
    {
        Pair = new MeasurementPair();
        File.Delete(_path);
    }

    private static MeasurementPair Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<MeasurementPair>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            // Measurements can simply be taken again.
            return new();
        }
    }
}

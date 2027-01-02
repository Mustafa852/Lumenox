using System.Text.Json;

namespace ControlCenter.Core.Games;

/// <summary>
/// How hot the graphics card was just before something went wrong. The readings of the last minutes stay in
/// memory; only the highest one before a crash is saved.
/// </summary>
public sealed class HeatLog(string storePath)
{
    private const int MostCrashes = 100;
    private static readonly TimeSpan Kept = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Before = TimeSpan.FromMinutes(1);

    /// <summary>Errors this close together belong to one crash and share its reading.</summary>
    private static readonly TimeSpan Same = TimeSpan.FromMinutes(1);
    private readonly object _lock = new();
    private readonly Queue<Reading> _readings = new();
    private List<Reading>? _crashes;

    private sealed record Reading(DateTimeOffset At, int Degrees);

    public void Add(double degrees, DateTimeOffset at)
    {
        lock (_lock)
        {
            _readings.Enqueue(new Reading(at, (int)Math.Round(degrees)));
            while (_readings.Peek().At < at - Kept)
            {
                _readings.Dequeue();
            }
        }
    }

    /// <summary>Writes the temperature into the crashes and graphics errors for which there is one.</summary>
    public CrashRecords Mark(CrashRecords records)
    {
        lock (_lock)
        {
            _crashes ??= Load();
            var count = _crashes.Count;
            var marked = records with
            {
                // The driver notices first, so its moment is the one that is remembered.
                Events = records.Events?.Select(item => item.Kind is SystemEventKind.GraphicsReset && Find(item.At) is { } degrees
                    ? item with { GpuTemperature = degrees } : item).ToArray(),
                Crashes = records.Crashes?.Select(crash => Find(crash.At) is { } degrees ? crash with { GpuTemperature = degrees } : crash).ToArray()
            };
            if (_crashes.Count > count)
            {
                _crashes = _crashes.OrderByDescending(item => item.At).Take(MostCrashes).ToList();
                AtomicFile.WriteAllText(storePath, JsonSerializer.Serialize(_crashes));
            }

            return marked;
        }
    }

    private int? Find(DateTimeOffset at)
    {
        if (_crashes!.FirstOrDefault(item => (item.At - at).Duration() <= Same) is { } known)
        {
            return known.Degrees;
        }

        var before = _readings.Where(item => item.At <= at && item.At >= at - Before).ToArray();
        if (before.Length == 0)
        {
            return null;
        }

        var highest = before.Max(item => item.Degrees);
        _crashes!.Add(new Reading(at, highest));
        return highest;
    }

    private List<Reading> Load()
    {
        try
        {
            return File.Exists(storePath) ? JsonSerializer.Deserialize<List<Reading>>(File.ReadAllText(storePath)) ?? [] : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

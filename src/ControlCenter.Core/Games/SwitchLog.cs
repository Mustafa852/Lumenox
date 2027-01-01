using System.Text.Json;

namespace ControlCenter.Core.Games;

/// <summary>
/// Remembers when the user went from a program to another window, to see whether a game closed right after that.
/// Only the last time per program is kept, in memory; what is saved is the crashes it explains.
/// </summary>
public sealed class SwitchLog(string storePath)
{
    private const int MostPrograms = 32;
    private const int MostCrashes = 100;

    /// <summary>A crash sooner than this may itself have taken the window away.</summary>
    private static readonly TimeSpan Shortest = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);
    private readonly object _lock = new();
    private readonly Dictionary<string, DateTimeOffset> _left = new(StringComparer.OrdinalIgnoreCase);
    private List<Switched>? _crashes;

    private sealed record Switched(string Program, DateTimeOffset At, int Seconds);

    /// <param name="program">The file name.</param>
    public void Left(string program, DateTimeOffset at)
    {
        lock (_lock)
        {
            _left[program] = at;
            if (_left.Count > MostPrograms)
            {
                _left.Remove(_left.MinBy(item => item.Value).Key);
            }
        }
    }

    /// <summary>Writes into the crashes how long after leaving the game they happened.</summary>
    public CrashRecords Mark(CrashRecords records)
    {
        if (records.Crashes is not { } crashes)
        {
            return records;
        }

        lock (_lock)
        {
            _crashes ??= Load();
            var count = _crashes.Count;
            var marked = crashes.Select(crash => Find(crash) is { } seconds ? crash with { SecondsAfterSwitch = seconds } : crash).ToArray();
            if (_crashes.Count > count)
            {
                _crashes = _crashes.OrderByDescending(item => item.At).Take(MostCrashes).ToList();
                AtomicFile.WriteAllText(storePath, JsonSerializer.Serialize(_crashes));
            }

            return records with { Crashes = marked };
        }
    }

    private int? Find(CrashRecord crash)
    {
        if (_crashes!.FirstOrDefault(item => item.Program.Equals(crash.Program, StringComparison.OrdinalIgnoreCase)
            && (item.At - crash.At).Duration() < TimeSpan.FromSeconds(1)) is { } known)
        {
            return known.Seconds;
        }

        // Somebody who leaves a game because it hangs did not make it hang.
        if (crash.Froze || !_left.TryGetValue(crash.Program, out var left) || crash.At - left < Shortest || crash.At - left > Longest)
        {
            return null;
        }

        var seconds = Math.Max(1, (int)Math.Round((crash.At - left).TotalSeconds));
        _crashes!.Add(new Switched(crash.Program, crash.At, seconds));
        return seconds;
    }

    private List<Switched> Load()
    {
        try
        {
            return File.Exists(storePath)
                ? (JsonSerializer.Deserialize<List<Switched>>(File.ReadAllText(storePath)) ?? []).Where(item => item is { Program: not null }).ToList()
                : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

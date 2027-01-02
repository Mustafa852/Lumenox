using ControlCenter.Core.Feedback;

namespace ControlCenter.Presentation;

/// <summary>Anonymous statistics, only after the user switched them on. Remembers which pages were opened and tells once a week.</summary>
public sealed class UsageStatistics(Shell shell)
{
    private static readonly TimeSpan Pause = TimeSpan.FromDays(7);
    private bool _sending;

    private Core.Settings.AppSettings Settings => shell.Services.Settings.Current;

    /// <summary>Without a server there is no switch to show.</summary>
    public bool IsOffered => shell.Services.Usage.Exists;

    /// <summary>Until the user has said yes or no, once.</summary>
    public bool Asks => IsOffered && Settings is { ShareStatistics: false, StatisticsAsked: false };

    public bool IsOn
    {
        get => IsOffered && Settings.ShareStatistics;
        set
        {
            Settings.ShareStatistics = value;
            Settings.StatisticsAsked = true;
            // Starts counting now, and off also means that nothing stays behind.
            Settings.StatisticsPages.Clear();
            Settings.StatisticsSince = value ? DateTimeOffset.Now : null;
        }
    }

    public void Opened(string page)
    {
        if (IsOn && !Settings.StatisticsPages.Contains(page))
        {
            Settings.StatisticsPages.Add(page);
            shell.Services.Settings.Save();
        }
    }

    /// <summary>Word for word what would be sent now.</summary>
    public async Task<string> ReadAsync() => UsageReport.Write(shell.Services.Updates.CurrentVersion, shell.Services.System.Build,
        shell.Services.Text.Language, await shell.Computer.GetFactsAsync(false), Settings.StatisticsPages);

    /// <summary>Called at start-up and every few hours. Without an answer it simply tries again later.</summary>
    public async Task SendWhenDueAsync(DateTimeOffset now)
    {
        if (!IsOn || _sending || Settings.StatisticsSince is not { } since || (now - since < Pause && now >= since))
        {
            return;
        }

        _sending = true;
        try
        {
            var report = await ReadAsync();
            // It may have been switched off in the meantime.
            if (IsOn)
            {
                await shell.Services.Usage.SendAsync(report);
                Settings.StatisticsPages.Clear();
                Settings.StatisticsSince = now;
                shell.Services.Settings.Save();
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            // Nobody has to be bothered with this.
        }
        finally
        {
            _sending = false;
        }
    }
}

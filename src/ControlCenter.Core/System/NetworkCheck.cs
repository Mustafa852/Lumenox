namespace ControlCenter.Core.SystemTools;

/// <summary>What a row of small packets to one place showed.</summary>
/// <param name="Average">Milliseconds there and back.</param>
/// <param name="Jitter">How much that changes from one packet to the next, in milliseconds.</param>
public sealed record LinkQuality(int Sent, int Received, double Average, double Jitter)
{
    public double LossPercent => Sent == 0 ? 0 : (Sent - Received) * 100d / Sent;

    public bool Answered => Received > 0;

    /// <param name="replies">Null for each packet that did not come back.</param>
    public static LinkQuality From(IReadOnlyList<double?> replies)
    {
        var times = replies.OfType<double>().ToArray();
        return new LinkQuality(replies.Count, times.Length, times.Length == 0 ? 0 : times.Average(),
            times.Length < 2 ? 0 : times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average());
    }
}

public enum NetworkVerdict
{
    /// <summary>No cable and no Wi-Fi.</summary>
    Disconnected,

    /// <summary>Connected to the modem, but nothing beyond it answers.</summary>
    NoInternet,

    /// <summary>Packets already get lost or wait between the computer and the modem.</summary>
    Modem,

    /// <summary>The way to the modem is fine; packets get lost after it.</summary>
    Provider,

    /// <summary>Nothing is lost, but the time changes a lot.</summary>
    Unsteady,

    /// <summary>Nothing is lost, but every answer takes long.</summary>
    Slow,

    Good,

    /// <summary>Pages open, but the network lets no measuring packets through.</summary>
    NotMeasurable
}

/// <summary>Says where a connection problem sits, from the same measurement at the modem and at a server outside.</summary>
public static class NetworkCheck
{
    public const double BadLoss = 5;
    public const double SlowModem = 30;
    public const double UnsteadyJitter = 20;
    public const double SlowInternet = 100;

    /// <param name="modem">Null when the network has no modem that could be asked.</param>
    /// <param name="reachable">A page on the internet could be reached some other way.</param>
    public static NetworkVerdict Judge(bool connected, LinkQuality? modem, LinkQuality? internet, bool reachable)
    {
        if (!connected)
        {
            return NetworkVerdict.Disconnected;
        }

        if (internet is not { Answered: true })
        {
            return reachable ? NetworkVerdict.NotMeasurable : NetworkVerdict.NoInternet;
        }

        // Some modems never answer, or answer only now and then while passing everything on. That counts only with trouble further out.
        var troubled = internet.LossPercent >= BadLoss || internet.Jitter >= UnsteadyJitter || internet.Average >= SlowInternet;
        if (troubled && modem is { Answered: true } near && (near.LossPercent >= BadLoss || near.Average >= SlowModem || near.Jitter >= UnsteadyJitter))
        {
            return NetworkVerdict.Modem;
        }

        return internet.LossPercent >= BadLoss ? NetworkVerdict.Provider
            : internet.Jitter >= UnsteadyJitter ? NetworkVerdict.Unsteady
            : internet.Average >= SlowInternet ? NetworkVerdict.Slow
            : NetworkVerdict.Good;
    }
}

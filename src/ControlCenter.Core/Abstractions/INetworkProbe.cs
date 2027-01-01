using System.Net;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Core.Abstractions;

/// <param name="SignalPercent">Null when Windows keeps it to itself, which it does while location is switched off.</param>
/// <param name="ReceiveMegabits">What the card and the modem agreed on, not what the internet gives.</param>
public sealed record WifiInfo(int? SignalPercent, double? ReceiveMegabits);

/// <param name="Fraction">How far this direction is, 0 to 1.</param>
public sealed record SpeedProgress(bool IsUpload, double BitsPerSecond, double Fraction);

/// <param name="Loaded">Packets sent while the line was busy.</param>
public sealed record SpeedResult(double DownloadBits, double UploadBits, LinkQuality Loaded, long BytesUsed);

/// <summary>Everything that asks the network something. Only called after the user pressed a button, except for what this computer knows by itself.</summary>
public interface INetworkProbe
{
    /// <summary>The connections in use. Read from Windows, nothing is sent.</summary>
    IReadOnlyList<AdapterInfo> Adapters();

    /// <summary>Open connections to other computers for each process. Read from Windows, nothing is sent.</summary>
    IReadOnlyDictionary<int, int> Connections();

    /// <summary>Null when this computer has no Wi-Fi in use.</summary>
    WifiInfo? ReadWifi();

    /// <param name="station">Measures this stop on the way to the host instead: 1 is the modem. Works for stops that ignore packets sent straight to them.</param>
    /// <returns>Milliseconds, or null when nothing came back.</returns>
    Task<double?> PingAsync(string host, int station = 0, CancellationToken cancellationToken = default);

    /// <summary>The number of the first stop after the modem that answers, or null.</summary>
    Task<int?> FindProviderAsync(string towards, CancellationToken cancellationToken = default);

    /// <summary>Whether a connection to a web server can be made at all.</summary>
    Task<bool> IsReachableAsync(CancellationToken cancellationToken = default);

    /// <returns>The usual time for one name in milliseconds, or null when the server does not answer.</returns>
    Task<double?> MeasureDnsAsync(IPAddress server, CancellationToken cancellationToken = default);

    Task<SpeedResult> MeasureSpeedAsync(IProgress<SpeedProgress>? progress, CancellationToken cancellationToken = default);
}

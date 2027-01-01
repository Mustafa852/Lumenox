using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace ControlCenter.Core.SystemTools;

/// <param name="Id">How Windows calls the card, a GUID in braces.</param>
public sealed record AdapterInfo(
    string Id,
    string Name,
    string Description,
    long LinkSpeedBitsPerSecond,
    string? IPv4,
    string? Gateway,
    IReadOnlyList<string> DnsServers,
    bool IsWireless = false);

public sealed record NetworkSample(double DownloadBytesPerSecond, double UploadBytesPerSecond, long TotalReceived, long TotalSent);

public sealed record PingResult(string Host, bool Succeeded, long RoundtripMilliseconds);

/// <summary>Reads adapter counters locally. A ping is sent only when the user asks for a test.</summary>
public sealed class NetworkMonitor
{
    private long? _received;
    private long? _sent;
    private DateTime _sampledAt;

    public NetworkSample Sample()
    {
        long received = 0;
        long sent = 0;
        foreach (var adapter in ActiveAdapters())
        {
            try
            {
                var statistics = adapter.GetIPStatistics();
                received += statistics.BytesReceived;
                sent += statistics.BytesSent;
            }
            catch (Exception exception) when (exception is NetworkInformationException or PlatformNotSupportedException)
            {
            }
        }

        var now = DateTime.UtcNow;
        var seconds = (now - _sampledAt).TotalSeconds;
        var down = _received is { } previousReceived && seconds > 0 ? Math.Max(0, received - previousReceived) / seconds : 0;
        var up = _sent is { } previousSent && seconds > 0 ? Math.Max(0, sent - previousSent) / seconds : 0;
        _received = received;
        _sent = sent;
        _sampledAt = now;
        return new NetworkSample(down, up, received, sent);
    }

    public static IReadOnlyList<AdapterInfo> Adapters() => ActiveAdapters().Select(adapter =>
    {
        var properties = adapter.GetIPProperties();
        return new AdapterInfo(
            adapter.Id,
            adapter.Name,
            adapter.Description,
            Safe(() => adapter.Speed, 0),
            properties.UnicastAddresses
                .FirstOrDefault(address => address.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString(),
            properties.GatewayAddresses
                .FirstOrDefault(address => address.Address.AddressFamily == AddressFamily.InterNetwork)?.Address.ToString(),
            Safe<IReadOnlyList<string>>(() => properties.DnsAddresses.Select(address => address.ToString()).ToArray(), []),
            adapter.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
    }).ToArray();

    public static async Task<PingResult> PingAsync(string host)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, 2000);
            return new PingResult(host, reply.Status == IPStatus.Success, reply.RoundtripTime);
        }
        catch (Exception exception) when (exception is PingException or InvalidOperationException or PlatformNotSupportedException)
        {
            return new PingResult(host, false, 0);
        }
    }

    private static IEnumerable<NetworkInterface> ActiveAdapters()
    {
        try
        {
            return NetworkInterface.GetAllNetworkInterfaces().Where(adapter =>
                adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                adapter.GetIPProperties().GatewayAddresses.Count > 0).ToArray();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    private static T Safe<T>(Func<T> read, T fallback)
    {
        try
        {
            return read();
        }
        catch (Exception exception) when (exception is NetworkInformationException or PlatformNotSupportedException)
        {
            return fallback;
        }
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Infrastructure;

public sealed class NetworkProbe(HttpClient http) : INetworkProbe
{
    private const string SpeedHost = "https://speed.cloudflare.com/";
    private static readonly string[] Names = ["google.com", "youtube.com", "steampowered.com", "discord.com", "wikipedia.org", "microsoft.com", "instagram.com"];

    public IReadOnlyList<AdapterInfo> Adapters() => NetworkMonitor.Adapters();

    public async Task<double?> PingAsync(string host, int station = 0, CancellationToken cancellationToken = default)
    {
        var (status, time, _) = await EchoAsync(host, station == 0 ? 64 : station, cancellationToken);
        return status == (station == 0 ? IPStatus.Success : IPStatus.TtlExpired) ? time : null;
    }

    public async Task<int?> FindProviderAsync(string towards, CancellationToken cancellationToken = default)
    {
        // All at once: a station that keeps silent costs no extra time.
        var stations = await Task.WhenAll(Enumerable.Range(2, 5).Select(async hops => (Hops: hops, Reply: await EchoAsync(towards, hops, cancellationToken))));
        return stations
            .Where(station => station.Reply.Status == IPStatus.TtlExpired && station.Reply.Address is { } address
                // A second modem at home is not the provider yet.
                && !address.ToString().StartsWith("192.168.", StringComparison.Ordinal))
            .Select(station => (int?)station.Hops)
            .FirstOrDefault();
    }

    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var socket = new TcpClient();
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(3000);
            await socket.ConnectAsync("speed.cloudflare.com", 443, limit.Token);
            return true;
        }
        catch (Exception exception) when (exception is SocketException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<double?> MeasureDnsAsync(IPAddress server, CancellationToken cancellationToken = default)
    {
        var times = new List<double>();
        foreach (var name in Names)
        {
            if (await AskAsync(server, name, cancellationToken) is { } time)
            {
                times.Add(time);
            }
            else if (times.Count == 0)
            {
                // Silent from the start: no need to wait for it six more times.
                return null;
            }
        }

        times.Sort();
        return times.Count < Names.Length / 2 ? null : times[times.Count / 2];
    }

    public async Task<SpeedResult> MeasureSpeedAsync(IProgress<SpeedProgress>? progress, CancellationToken cancellationToken = default)
    {
        using var measuring = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var loaded = PingWhileBusyAsync(measuring.Token);
        try
        {
            var (down, received) = await RunAsync(false, 6, TimeSpan.FromSeconds(7), progress, cancellationToken);
            var (up, sent) = await RunAsync(true, 4, TimeSpan.FromSeconds(6), progress, cancellationToken);
            await measuring.CancelAsync();
            return new SpeedResult(down, up, await loaded, received + sent);
        }
        finally
        {
            await measuring.CancelAsync();
        }
    }

    private async Task<LinkQuality> PingWhileBusyAsync(CancellationToken cancellationToken)
    {
        var replies = new List<double?>();
        try
        {
            await Task.Delay(1500, cancellationToken);
            while (true)
            {
                replies.Add(await PingAsync("1.1.1.1", 0, cancellationToken));
                await Task.Delay(200, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }

        return LinkQuality.From(replies);
    }

    /// <summary>Several transfers at once until the time is up. The start, while the line is still speeding up, does not count.</summary>
    private async Task<(double Bits, long Bytes)> RunAsync(bool upload, int lanes, TimeSpan time, IProgress<SpeedProgress>? progress, CancellationToken cancellationToken)
    {
        long moved = 0;
        using var end = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var clock = Stopwatch.StartNew();
        var work = Enumerable.Range(0, lanes)
            .Select(_ => upload ? SendAsync(count => Interlocked.Add(ref moved, count), end.Token) : ReceiveAsync(count => Interlocked.Add(ref moved, count), end.Token))
            .ToArray();
        var warm = TimeSpan.FromSeconds(1.5);
        (TimeSpan Time, long Bytes) from = default, last = default;
        var bits = 0d;
        while (clock.Elapsed < time && !work.Any(lane => lane.IsFaulted))
        {
            await Task.Delay(200, cancellationToken);
            var now = (Time: clock.Elapsed, Bytes: Interlocked.Read(ref moved));
            if (from == default && now.Time >= warm)
            {
                from = now;
            }

            var since = from == default || now == from ? last : from;
            bits = (now.Bytes - since.Bytes) * 8 / Math.Max(0.001, (now.Time - since.Time).TotalSeconds);
            last = now;
            progress?.Report(new SpeedProgress(upload, bits, Math.Min(1, now.Time / time)));
        }

        await end.CancelAsync();
        try
        {
            await Task.WhenAll(work);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Cutting the transfers off is how the measurement ends.
        }

        return (bits, moved);
    }

    private async Task ReceiveAsync(Action<int> count, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 << 10];
        while (true)
        {
            using var response = await http.GetAsync(SpeedHost + "__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            for (int read; (read = await stream.ReadAsync(buffer, cancellationToken)) > 0;)
            {
                count(read);
            }
        }
    }

    private async Task SendAsync(Action<int> count, CancellationToken cancellationToken)
    {
        while (true)
        {
            using var response = await http.PostAsync(SpeedHost + "__up", new CountedContent(10_000_000, count), cancellationToken);
            response.EnsureSuccessStatusCode();
        }
    }

    /// <summary>Random bytes, so nothing on the way can shrink them.</summary>
    private sealed class CountedContent(int length, Action<int> count) : HttpContent
    {
        private static readonly byte[] Noise = MakeNoise();

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, default);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            for (var left = length; left > 0;)
            {
                var part = Math.Min(left, Noise.Length);
                await stream.WriteAsync(Noise.AsMemory(0, part), cancellationToken);
                left -= part;
                count(part);
            }
        }

        protected override bool TryComputeLength(out long computed)
        {
            computed = length;
            return true;
        }

        private static byte[] MakeNoise()
        {
            var noise = new byte[32 << 10];
            Random.Shared.NextBytes(noise);
            return noise;
        }
    }

    private static async Task<(IPStatus Status, double Time, IPAddress? Address)> EchoAsync(string host, int hops, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var ping = new Ping();
            // Windows itself only counts whole milliseconds; the clock here tells 0.4 from 0.9.
            var clock = Stopwatch.GetTimestamp();
            var reply = await ping.SendPingAsync(host, 1000, new byte[32], new PingOptions(hops, true));
            var measured = Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
            return (reply.Status, Math.Min(measured, reply.RoundtripTime + 1), reply.Address);
        }
        catch (Exception exception) when (exception is PingException or InvalidOperationException or PlatformNotSupportedException)
        {
            return (IPStatus.Unknown, 0, null);
        }
    }

    private static async Task<double?> AskAsync(IPAddress server, string name, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(1000);
        try
        {
            using var socket = new UdpClient(server.AddressFamily);
            socket.Connect(server, 53);
            var id = (ushort)Random.Shared.Next(ushort.MaxValue);
            var clock = Stopwatch.GetTimestamp();
            await socket.SendAsync(DnsMessage.Ask(id, name), limit.Token);
            while (true)
            {
                var reply = await socket.ReceiveAsync(limit.Token);
                if (DnsMessage.IsAnswer(reply.Buffer, id))
                {
                    return Stopwatch.GetElapsedTime(clock).TotalMilliseconds;
                }
            }
        }
        catch (Exception exception) when (exception is SocketException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return null;
        }
    }

    public IReadOnlyDictionary<int, int> Connections()
    {
        var counts = new Dictionary<int, int>();
        void Add(int pid) => counts[pid] = counts.GetValueOrDefault(pid) + 1;

        const int established = 5;
        Read(AddressFamily.InterNetwork, 24, row =>
        {
            if (Marshal.ReadInt32(row) == established && Marshal.ReadByte(row, 12) != 127)
            {
                Add(Marshal.ReadInt32(row, 20));
            }
        });
        Read(AddressFamily.InterNetworkV6, 56, row =>
        {
            var address = new byte[16];
            Marshal.Copy(row + 24, address, 0, address.Length);
            var remote = new IPAddress(address);
            if (Marshal.ReadInt32(row, 48) == established && !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote))
            {
                Add(Marshal.ReadInt32(row, 52));
            }
        });
        return counts;
    }

    private static void Read(AddressFamily family, int rowSize, Action<nint> visit)
    {
        const int connectionsWithOwner = 4;
        const uint tooSmall = 122;
        var size = 64 << 10;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var table = Marshal.AllocHGlobal(size);
            try
            {
                var error = GetExtendedTcpTable(table, ref size, false, (int)family, connectionsWithOwner, 0);
                if (error == tooSmall)
                {
                    size += 8 << 10;
                    continue;
                }

                for (var i = 0; error == 0 && i < Marshal.ReadInt32(table); i++)
                {
                    visit(table + 4 + i * rowSize);
                }

                return;
            }
            finally
            {
                Marshal.FreeHGlobal(table);
            }
        }
    }

    public WifiInfo? ReadWifi()
    {
        const int connected = 1, currentConnection = 7;
        const uint accessDenied = 5;
        if (WlanOpenHandle(2, 0, out _, out var client) != 0)
        {
            return null;
        }

        try
        {
            if (WlanEnumInterfaces(client, 0, out var list) != 0)
            {
                return null;
            }

            try
            {
                for (var i = 0; i < Marshal.ReadInt32(list); i++)
                {
                    var card = list + 8 + i * 532;
                    if (Marshal.ReadInt32(card, 528) != connected)
                    {
                        continue;
                    }

                    var id = Marshal.PtrToStructure<Guid>(card);
                    var error = WlanQueryInterface(client, ref id, currentConnection, 0, out _, out var data, 0);
                    if (error != 0)
                    {
                        return error == accessDenied ? new WifiInfo(null, null) : null;
                    }

                    try
                    {
                        return new WifiInfo(Math.Clamp(Marshal.ReadInt32(data, 576), 0, 100), Marshal.ReadInt32(data, 580) / 1000d);
                    }
                    finally
                    {
                        WlanFreeMemory(data);
                    }
                }
            }
            finally
            {
                WlanFreeMemory(list);
            }
        }
        finally
        {
            _ = WlanCloseHandle(client, 0);
        }

        return null;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(nint table, ref int size, bool sort, int family, int kind, int reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint client);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(nint client, nint reserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(nint client, nint reserved, out nint list);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(nint client, ref Guid card, int question, nint reserved, out int size, out nint data, nint kind);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(nint memory);
}

/// <summary>Tells Windows at once about a server list that was written to the registry. Needs administrator rights.</summary>
internal static class DnsApply
{
    public static void Now(ChangeTarget target)
    {
        const ulong isIPv6 = 1, nameServers = 2;
        var servers = Marshal.StringToHGlobalUni(target.Servers);
        try
        {
            var settings = new Settings { Version = 1, Flags = nameServers | (target.IsIPv6 ? isIPv6 : 0), NameServer = servers };
            var error = SetInterfaceDnsSettings(target.Adapter, ref settings);
            if (error != 0)
            {
                throw new System.ComponentModel.Win32Exception((int)error);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(servers);
        }

        _ = DnsFlushResolverCache();
    }

    internal sealed record ChangeTarget(Guid Adapter, bool IsIPv6, string Servers);

    [StructLayout(LayoutKind.Sequential)]
    private struct Settings
    {
        public uint Version;
        public ulong Flags;
        public nint Domain;
        public nint NameServer;
        public nint SearchList;
        public uint RegistrationEnabled;
        public uint RegisterAdapterName;
        public uint EnableLlmnr;
        public uint QueryAdapterName;
        public nint ProfileNameServer;
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint SetInterfaceDnsSettings(Guid adapter, ref Settings settings);

    [DllImport("dnsapi.dll")]
    private static extern uint DnsFlushResolverCache();
}

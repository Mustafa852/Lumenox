using System.Buffers.Binary;
using System.Net;
using System.Text;
using ControlCenter.Core.Abstractions;

namespace ControlCenter.Core.SystemTools;

/// <summary>A public server that turns names into addresses.</summary>
public sealed record DnsProvider(string Id, string Name, string IPv4, string IPv6)
{
    public IPAddress First => IPAddress.Parse(IPv4.Split(',')[0]);
}

/// <summary>The servers Lumenox offers, and where Windows keeps the choice. Nothing else can be set.</summary>
public static class DnsServers
{
    /// <summary>What a change of the server is called in the history.</summary>
    public const string ChangeId = "network-dns";

    /// <summary>Whatever the modem hands out, which is how Windows comes.</summary>
    public const string Automatic = "automatic";

    public const string ValueName = "NameServer";
    private const string Key4 = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\";
    private const string Key6 = @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters\Interfaces\";

    public static IReadOnlyList<DnsProvider> All { get; } =
    [
        new("cloudflare", "Cloudflare", "1.1.1.1,1.0.0.1", "2606:4700:4700::1111,2606:4700:4700::1001"),
        new("google", "Google", "8.8.8.8,8.8.4.4", "2001:4860:4860::8888,2001:4860:4860::8844"),
        new("quad9", "Quad9", "9.9.9.9,149.112.112.112", "2620:fe::fe,2620:fe::9"),
        new("opendns", "OpenDNS", "208.67.222.222,208.67.220.220", "2620:119:35::35,2620:119:53::53"),
        new("adguard", "AdGuard", "94.140.14.14,94.140.15.15", "2a10:50c0::ad1:ff,2a10:50c0::ad2:ff")
    ];

    public static bool IsChoice(string id) => id == Automatic || All.Any(provider => provider.Id == id);

    /// <summary>The registry values for one choice. An empty text means the ones from the modem.</summary>
    public static IReadOnlyList<(string KeyPath, string Servers)> Values(Guid adapter, string id, bool withIPv6)
    {
        var provider = All.FirstOrDefault(item => item.Id == id);
        var values = new List<(string, string)> { (Key4 + adapter.ToString("B"), provider?.IPv4 ?? string.Empty) };
        if (withIPv6)
        {
            values.Add((Key6 + adapter.ToString("B"), provider?.IPv6 ?? string.Empty));
        }

        return values;
    }

    /// <summary>Which network card a saved value belongs to, or null when it is no such value.</summary>
    public static (Guid Adapter, bool IsIPv6)? Owner(string keyPath)
    {
        foreach (var (root, isIPv6) in new[] { (Key4, false), (Key6, true) })
        {
            if (keyPath.StartsWith(root, StringComparison.OrdinalIgnoreCase) && Guid.TryParseExact(keyPath[root.Length..], "B", out var adapter))
            {
                return (adapter, isIPv6);
            }
        }

        return null;
    }

    /// <summary>Only a list of addresses, as Windows writes it.</summary>
    public static bool IsList(RegistryData? data) => data is null || data.Data is string text
        && text.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).All(part => IPAddress.TryParse(part, out _));

    /// <summary>The name of the service behind a saved value, or the addresses themselves. Null when they come from the modem.</summary>
    public static string? NameOf(string? servers)
    {
        var first = servers?.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        return first is null ? null
            : All.FirstOrDefault(item => $"{item.IPv4},{item.IPv6}".Split(',').Contains(first, StringComparer.OrdinalIgnoreCase))?.Name ?? servers;
    }
}

/// <summary>The few bytes of a question for an address, and the check of the answer.</summary>
public static class DnsMessage
{
    public static byte[] Ask(ushort id, string name)
    {
        var message = new List<byte> { (byte)(id >> 8), (byte)id, 1, 0, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.Split('.'))
        {
            message.Add((byte)label.Length);
            message.AddRange(Encoding.ASCII.GetBytes(label));
        }

        message.AddRange([0, 0, 1, 0, 1]);
        return message.ToArray();
    }

    /// <summary>The answer belongs to the question and the server found the name.</summary>
    public static bool IsAnswer(ReadOnlySpan<byte> reply, ushort id) => reply.Length >= 12
        && BinaryPrimitives.ReadUInt16BigEndian(reply) == id
        && (reply[2] & 0x80) != 0 && (reply[3] & 0x0F) == 0
        && BinaryPrimitives.ReadUInt16BigEndian(reply[6..]) > 0;
}

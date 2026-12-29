using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed record AdapterItem(string Name, string Description, string Speed, string Address, string Gateway, string Dns);

public sealed record PingItem(string Host, string Result, bool Succeeded);

public sealed class NetworkViewModel : PageViewModel
{
    private static readonly string[] PingHosts = ["1.1.1.1", "8.8.8.8", "github.com"];
    private readonly TelemetryService.History _download = new();
    private readonly TelemetryService.History _upload = new();

    public NetworkViewModel(Shell shell) : base(shell, "Network", "Wifi124")
    {
        PingCommand = Command(PingAsync);
        FlushDnsCommand = Command(async () =>
        {
            await Services.Shell.FlushDnsAsync();
            Shell.Toasts.Success(T["Network.DnsFlushed"]);
        });
    }

    public AsyncCommand PingCommand { get; }

    public AsyncCommand FlushDnsCommand { get; }

    public ObservableCollection<AdapterItem> Adapters { get; } = new();

    public ObservableCollection<PingItem> Pings { get; } = new();

    public string DownloadText { get; private set; } = "0 B/s";

    public string UploadText { get; private set; } = "0 B/s";

    public string TotalsText { get; private set; } = string.Empty;

    public IReadOnlyList<double> DownloadHistory => _download.Values;

    public IReadOnlyList<double> UploadHistory => _upload.Values;

    public bool IsOffline => Adapters.Count == 0;

    public override Task ActivateAsync()
    {
        LoadAdapters();
        Services.Network.Sample();
        return Task.CompletedTask;
    }

    public override Task TickAsync()
    {
        var sample = Services.Network.Sample();
        _download.Add(sample.DownloadBytesPerSecond);
        _upload.Add(sample.UploadBytesPerSecond);
        DownloadText = Formatting.Rate(sample.DownloadBytesPerSecond);
        UploadText = Formatting.Rate(sample.UploadBytesPerSecond);
        TotalsText = T.Format("Network.Totals", Formatting.Bytes(sample.TotalReceived), Formatting.Bytes(sample.TotalSent));
        RaiseAll();
        return Task.CompletedTask;
    }

    private void LoadAdapters()
    {
        Replace(Adapters, Services.Network.Adapters().Select(adapter => new AdapterItem(
            adapter.Name,
            adapter.Description,
            adapter.LinkSpeedBitsPerSecond > 0 ? $"{adapter.LinkSpeedBitsPerSecond / 1_000_000d:0} Mbps" : "—",
            adapter.IPv4 ?? "—",
            adapter.Gateway ?? "—",
            adapter.DnsServers.Count > 0 ? string.Join(", ", adapter.DnsServers.Take(3)) : "—")));
        Raise(nameof(IsOffline));
    }

    private async Task PingAsync()
    {
        Pings.Clear();
        var results = await Task.WhenAll(PingHosts.Select(NetworkMonitor.PingAsync));
        Replace(Pings, results.Select(result => new PingItem(
            result.Host,
            result.Succeeded ? $"{result.RoundtripMilliseconds} ms" : T["Network.PingFailed"],
            result.Succeeded)));
    }
}

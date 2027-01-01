using System.Collections.ObjectModel;
using System.Net;
using ControlCenter.Core;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <param name="Note">What the numbers of this connection mean, or empty.</param>
public sealed record AdapterItem(string Name, string Description, string Speed, string Address, string Gateway, string Dns, string Note);

/// <summary>One station of the way to the internet.</summary>
public sealed record StationItem(string Name, string About, string Delay, string Jitter, string Loss, bool IsFine);

/// <summary>A program with open connections.</summary>
public sealed record ConnectionItem(string Title, string? Path, string Count);

public sealed class DnsItem : ObservableObject
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string About { get; init; }
    public required AsyncCommand UseCommand { get; init; }

    public string Result { get; private set; } = string.Empty;
    public bool IsFastest { get; private set; }
    public bool IsCurrent { get; private set; }
    public bool CanUse => !IsCurrent;

    internal void Show(string result, bool isFastest, bool isCurrent)
    {
        (Result, IsFastest, IsCurrent) = (result, isFastest, isCurrent);
        RaiseAll();
    }
}

public sealed class NetworkViewModel : PageViewModel
{
    private const string Server = "1.1.1.1";
    private const int Programs = 8;

    private readonly TelemetryService.History _download = new();
    private readonly TelemetryService.History _upload = new();
    private readonly TelemetryService.History _delay = new();
    private readonly Dictionary<string, double?> _dnsTimes = [];
    private IReadOnlyList<AdapterInfo> _adapters = [];
    private (LinkQuality? Modem, LinkQuality? Provider, LinkQuality? Internet)? _measured;
    private NetworkVerdict? _verdict;
    private WifiInfo? _wifi;
    private SpeedResult? _speed;
    private SpeedProgress? _speedNow;
    private bool _isChecking;
    private bool _isWatching;
    private int _ticks;

    /// <summary>Between two packets, so a short stutter is not missed.</summary>
    public TimeSpan Pause { get; set; } = TimeSpan.FromMilliseconds(50);

    public NetworkViewModel(Shell shell) : base(shell, "Network", "Wifi124")
    {
        CheckCommand = Command(CheckAsync);
        WatchCommand = new RelayCommand(() =>
        {
            _isWatching = !_isWatching;
            RaiseAll();
        });
        SpeedCommand = Command(MeasureSpeedAsync);
        MeasureDnsCommand = Command(MeasureDnsAsync);
        FlushDnsCommand = Command(async () =>
        {
            await Services.Shell.FlushDnsAsync();
            Shell.Toasts.Success(T["Network.DnsFlushed"]);
        });
        BuildServers();
    }

    public AsyncCommand CheckCommand { get; }
    public RelayCommand WatchCommand { get; }
    public AsyncCommand SpeedCommand { get; }
    public AsyncCommand MeasureDnsCommand { get; }
    public AsyncCommand FlushDnsCommand { get; }

    public ObservableCollection<AdapterItem> Adapters { get; } = new();
    public ObservableCollection<StationItem> Stations { get; } = new();
    public ObservableCollection<DnsItem> Servers { get; } = new();
    public ObservableCollection<ConnectionItem> Connections { get; } = new();

    public override StageScene Scene => StageScene.Network;

    public override string Heading => _isChecking ? T["Network.Checking"]
        : _verdict is { } verdict ? T[$"Network.Verdict.{verdict}.Title"]
        : IsOffline ? T["Network.Verdict.Disconnected.Title"]
        : T["Network.Heading"];

    public override string Lead => _isChecking ? T["Network.CheckingBody"]
        : _verdict is { } verdict ? T[$"Network.Verdict.{verdict}.Body"]
        : IsOffline ? T["Network.Verdict.Disconnected.Body"]
        : T["Network.Lead"];

    public override string MainText => T[_verdict is null ? "Network.Test" : "Network.TestAgain"];

    public override AsyncCommand MainCommand => CheckCommand;

    public override bool CanRunMain => !_isChecking;

    public string DownloadText { get; private set; } = "0 B/s";
    public string UploadText { get; private set; } = "0 B/s";
    public string TotalsText { get; private set; } = string.Empty;
    public string DelayText { get; private set; } = "—";

    public IReadOnlyList<double> DownloadHistory => _download.Values;
    public IReadOnlyList<double> UploadHistory => _upload.Values;
    public IReadOnlyList<double> DelayHistory => _delay.Values;

    public bool HasDelays => _delay.Values.Count > 1;

    public string WatchText => T[_isWatching ? "Network.WatchStop" : "Network.Watch"];

    public bool IsOffline => _adapters.Count == 0;

    public bool HasStations => Stations.Count > 0;

    public bool HasConnections => Connections.Count > 0;

    public bool IsMeasuringSpeed => _speedNow is not null;

    public double SpeedFraction => _speedNow is null ? 0 : (_speedNow.Fraction + (_speedNow.IsUpload ? 1 : 0)) * 50;

    public string SpeedNow => _speedNow is null ? string.Empty
        : T.Format(_speedNow.IsUpload ? "Network.SpeedUp" : "Network.SpeedDown", Megabits(_speedNow.BitsPerSecond));

    public bool HasSpeed => _speed is not null;
    public string SpeedDownload => _speed is null ? string.Empty : Megabits(_speed.DownloadBits);
    public string SpeedUpload => _speed is null ? string.Empty : Megabits(_speed.UploadBits);
    public string SpeedDelay => _speed is { Loaded.Answered: true } ? Milliseconds(_speed.Loaded.Average) : "—";

    /// <summary>What the speed means in daily life.</summary>
    public string SpeedMeaning
    {
        get
        {
            if (_speed is not { DownloadBits: > 0 } speed)
            {
                return string.Empty;
            }

            var minutes = 50e9 * 8 / speed.DownloadBits / 60;
            var time = minutes < 90 ? T.Format("Network.Minutes", Math.Max(1, Math.Round(minutes))) : T.Format("Network.Hours", (minutes / 60).ToString("0.#", Culture));
            var text = T.Format("Network.SpeedMeaning", time, Formatting.Bytes(speed.BytesUsed));
            return _measured?.Internet is { Answered: true } calm && speed.Loaded.Answered && speed.Loaded.Average > calm.Average + 50
                ? text + " " + T.Format("Network.SpeedBusy", Math.Round(calm.Average), Math.Round(speed.Loaded.Average))
                : text;
        }
    }

    protected override int HiddenCount => 1;

    public override async Task ActivateAsync()
    {
        LoadAdapters();
        ShowHops();
        Services.Network.Sample();
        await ShowConnectionsAsync();
    }

    public override async Task TickAsync()
    {
        var sample = Services.Network.Sample();
        _download.Add(sample.DownloadBytesPerSecond);
        _upload.Add(sample.UploadBytesPerSecond);
        DownloadText = Formatting.Rate(sample.DownloadBytesPerSecond);
        UploadText = Formatting.Rate(sample.UploadBytesPerSecond);
        TotalsText = T.Format("Network.Totals", Formatting.Bytes(sample.TotalReceived), Formatting.Bytes(sample.TotalSent));
        if (_isWatching)
        {
            var delay = await Services.Probe.PingAsync(Server);
            _delay.Add(delay ?? 0);
            DelayText = delay is { } time ? Milliseconds(time) : T["Network.PingFailed"];
        }

        RaiseAll();
        if (++_ticks % 5 == 0)
        {
            await ShowConnectionsAsync();
        }
    }

    public override void OnLanguageChanged()
    {
        BuildServers();
        ShowAdapters();
        ShowStations();
        ShowHops();
        base.OnLanguageChanged();
    }

    private void LoadAdapters()
    {
        _adapters = Services.Probe.Adapters();
        if (IsOffline || _verdict == NetworkVerdict.Disconnected)
        {
            _verdict = null;
        }

        ShowAdapters();
        ShowServers();
        Raise(nameof(IsOffline));
        RaiseHeader();
    }

    private void ShowAdapters() => Replace(Adapters, _adapters.Select(adapter => new AdapterItem(
        adapter.Name,
        adapter.Description,
        adapter.LinkSpeedBitsPerSecond > 0 ? Megabits(adapter.LinkSpeedBitsPerSecond) : "—",
        adapter.IPv4 ?? "—",
        adapter.Gateway ?? "—",
        adapter.DnsServers.Count > 0 ? string.Join(", ", adapter.DnsServers.Where(server => !server.Contains(':')).DefaultIfEmpty(adapter.DnsServers[0]).Take(2)) : "—",
        NoteFor(adapter))));

    private string NoteFor(AdapterInfo adapter) =>
        adapter.IsWireless
            ? _wifi is null ? string.Empty
                : _wifi.SignalPercent is not { } signal ? T["Network.SignalHidden"]
                : T.Format(signal >= 65 ? "Network.SignalGood" : signal >= 40 ? "Network.SignalFair" : "Network.SignalWeak", signal)
            // A cable that only manages 100 Mbps is worn, old or not fully plugged in more often than not.
            : adapter.LinkSpeedBitsPerSecond is > 0 and <= 100_000_000 ? T["Network.SlowCable"] : string.Empty;

    private async Task CheckAsync()
    {
        LoadAdapters();
        _verdict = null;
        _measured = null;
        Stations.Clear();
        _isChecking = true;
        RaiseHeader();
        Raise(nameof(HasStations));
        try
        {
            if (IsOffline)
            {
                _verdict = NetworkVerdict.Disconnected;
                return;
            }

            if (_adapters.Any(adapter => adapter.IsWireless))
            {
                _wifi = Services.Probe.ReadWifi();
                ShowAdapters();
            }

            var gateway = _adapters.Select(adapter => adapter.Gateway).FirstOrDefault(address => address is not null);
            var finding = Services.Probe.FindProviderAsync(Server);
            _measured = (null, null, null);
            ShowHops();

            Shell.Stage.Packet = 0;
            var modem = gateway is null ? null : await MeasureAsync(gateway, 0, 20);
            modem = modem is { Answered: true } ? modem : await MeasureAsync(Server, 1, 20);
            _measured = (modem, null, null);
            ShowHops();

            Shell.Stage.Packet = 1;
            var provider = await finding is { } station ? await MeasureAsync(Server, station, 20) : null;
            _measured = (modem, provider, null);
            ShowHops();

            Shell.Stage.Packet = 2;
            var internet = await MeasureAsync(Server, 0, 40);
            _measured = (modem, provider, internet);
            _verdict = NetworkCheck.Judge(true, modem, internet, internet.Answered || await Services.Probe.IsReachableAsync());
        }
        finally
        {
            Shell.Stage.Packet = null;
            _isChecking = false;
            ShowStations();
            ShowHops();
            RaiseAll();
        }
    }

    private async Task<LinkQuality> MeasureAsync(string address, int station, int count)
    {
        var replies = new List<double?>();
        for (var i = 0; i < count; i++)
        {
            var reply = await Services.Probe.PingAsync(address, station);
            replies.Add(reply);
            if (reply is not null)
            {
                await Task.Delay(Pause);
            }
            else if (i == 2 && replies.All(item => item is null))
            {
                // Three in a row from the start: it does not answer, and waiting longer tells nothing new.
                break;
            }
        }

        return LinkQuality.From(replies);
    }

    private void ShowHops() => Shell.Stage.Hops = new[]
    {
        new StageHop(T["Network.Station.Modem"], HopResult(_measured?.Modem, true)),
        new StageHop(T["Network.Station.Provider"], HopResult(_measured?.Provider, true)),
        new StageHop(T["Network.Station.Internet"], HopResult(_measured?.Internet, false))
    };

    private string? HopResult(LinkQuality? quality, bool mayBeSilent) =>
        quality is { Answered: true } ? Milliseconds(quality.Average) : quality is null || mayBeSilent ? null : T["Network.PingFailed"];

    private void ShowStations()
    {
        if (_measured is not { } measured)
        {
            Stations.Clear();
            return;
        }

        // A stop that drops packets meant for itself is no trouble while everything beyond it arrives.
        var fine = _verdict is NetworkVerdict.Good or NetworkVerdict.Slow;
        StationItem Item(string key, LinkQuality? quality, bool mayBeSilent) => quality is not { Answered: true }
            ? new StationItem(T["Network.Station." + key], T[mayBeSilent ? "Network.Silent" : "Network.Station." + key + "Body"], "—", "—", "—", mayBeSilent)
            : new StationItem(T["Network.Station." + key], T[mayBeSilent && fine && quality.LossPercent >= NetworkCheck.BadLoss ? "Network.Busy" : "Network.Station." + key + "Body"], Milliseconds(quality.Average), Milliseconds(quality.Jitter),
                T.Format("Network.LossOf", quality.Sent - quality.Received, quality.Sent),
                fine || quality.LossPercent < NetworkCheck.BadLoss && quality.Jitter < NetworkCheck.UnsteadyJitter);

        Replace(Stations,
        [
            // Stations on the way may ignore packets meant for them and still pass all others on.
            Item("Modem", measured.Modem, true),
            Item("Provider", measured.Provider, true),
            Item("Internet", measured.Internet, _verdict == NetworkVerdict.NotMeasurable)
        ]);
        Raise(nameof(HasStations));
    }

    private async Task MeasureSpeedAsync()
    {
        _speed = null;
        _speedNow = new SpeedProgress(false, 0, 0);
        RaiseAll();
        try
        {
            _speed = await Services.Probe.MeasureSpeedAsync(new Progress<SpeedProgress>(progress =>
            {
                // A last report may arrive after the end.
                if (_speedNow is not null)
                {
                    _speedNow = progress;
                    Raise(nameof(SpeedNow));
                    Raise(nameof(SpeedFraction));
                }
            }));
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            Shell.Toasts.Error(T["Network.SpeedFailed"]);
        }
        finally
        {
            _speedNow = null;
            RaiseAll();
        }
    }

    private void BuildServers()
    {
        Replace(Servers, DnsServers.All.Select(provider => provider.Id).Prepend(DnsServers.Automatic).Select(id => new DnsItem
        {
            Id = id,
            Name = DnsServers.All.FirstOrDefault(provider => provider.Id == id)?.Name ?? T["Network.Dns.Automatic"],
            About = T["Network.Dns.About." + id],
            UseCommand = Command(() => UseDnsAsync(id))
        }));
        ShowServers();
    }

    /// <summary>The card that leads to the internet; the others keep their servers.</summary>
    private AdapterInfo? MainAdapter => _adapters.FirstOrDefault(adapter => adapter.Gateway is not null) ?? _adapters.FirstOrDefault();

    private void ShowServers()
    {
        var used = MainAdapter?.DnsServers ?? [];
        var current = DnsServers.All.FirstOrDefault(provider => used.Contains(provider.First.ToString()))?.Id ?? DnsServers.Automatic;
        // A lead of a few percent is chance, not speed.
        var order = _dnsTimes.Where(pair => pair.Value is not null).OrderBy(pair => pair.Value).ToArray();
        var fastest = order.Length > 1 && order[1].Value > order[0].Value * 1.15 ? order[0].Key : null;
        foreach (var item in Servers)
        {
            item.Show(!_dnsTimes.TryGetValue(item.Id, out var time) ? string.Empty : time is { } value ? Milliseconds(value) : T["Network.PingFailed"],
                item.Id == fastest, item.Id == current && !IsOffline);
        }
    }

    /// <summary>
    /// Different companies that all need the same, long time: most likely one and the same machine answers for all of them.
    /// </summary>
    public string DnsNote
    {
        get
        {
            var times = DnsServers.All.Select(provider => _dnsTimes.GetValueOrDefault(provider.Id)).OfType<double>().ToArray();
            return times.Length == DnsServers.All.Count && times.Min() > 50 && times.Max() < times.Min() * 1.25
                && _measured?.Internet is { Answered: true } internet && times.Min() > internet.Average * 2
                    ? T.Format("Network.Dns.Same", Math.Round(times.Average()))
                    : string.Empty;
        }
    }

    private async Task MeasureDnsAsync()
    {
        _dnsTimes.Clear();
        ShowServers();
        foreach (var item in Servers.ToArray())
        {
            // One after another, so they do not slow each other down.
            var address = item.Id != DnsServers.Automatic ? DnsServers.All.Single(provider => provider.Id == item.Id).First
                : MainAdapter is { } adapter && item.IsCurrent && adapter.DnsServers.Count > 0 && IPAddress.TryParse(adapter.DnsServers[0], out var own) ? own : null;
            if (address is not null)
            {
                _dnsTimes[item.Id] = await Services.Probe.MeasureDnsAsync(address);
                ShowServers();
            }
        }

        Raise(nameof(DnsNote));
    }

    private async Task UseDnsAsync(string id)
    {
        LoadAdapters();
        if (MainAdapter is not { } adapter || !Guid.TryParse(adapter.Id, out var card))
        {
            Shell.Toasts.Info(T["Network.Verdict.Disconnected.Title"]);
            return;
        }

        var name = Servers.Single(item => item.Id == id).Name;
        if (!await ConfirmChangeAsync(T.Format("Network.Dns.Confirm", name, adapter.Name)) || !await Shell.History.MayOverwriteAsync(DnsServers.ChangeId))
        {
            return;
        }

        try
        {
            var change = await Services.Tweaks.SetDnsAsync(card, id, adapter.DnsServers.Any(server => server.Contains(':') && !server.StartsWith("fec0", StringComparison.OrdinalIgnoreCase)));
            Shell.History.Announce(T.Format("Network.Dns.Done", name), change);
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }

        LoadAdapters();
    }

    private async Task ShowConnectionsAsync()
    {
        var counts = await Task.Run(Services.Probe.Connections);
        var groups = counts.Count == 0 ? [] : await Services.Processes.SampleAsync();
        var items = groups
            .Select(group => (Group: group, Count: group.ProcessIds.Sum(id => counts.GetValueOrDefault(id))))
            .Where(entry => entry.Count > 0)
            .OrderByDescending(entry => entry.Count)
            .Take(Programs)
            .Select(entry => new ConnectionItem(ProcessesViewModel.TitleOf(entry.Group), entry.Group.Path, T.Format("Network.ConnectionCount", entry.Count)))
            .ToArray();
        if (!items.SequenceEqual(Connections))
        {
            Replace(Connections, items);
            Raise(nameof(HasConnections));
        }
    }

    private string Milliseconds(double value) => (value < 10 ? value.ToString("0.#", Culture) : value.ToString("0", Culture)) + " ms";

    private string Megabits(double bits) => bits >= 1e9 ? (bits / 1e9).ToString("0.##", Culture) + " Gbps"
        : (bits / 1e6).ToString(bits < 1e7 ? "0.#" : "0", Culture) + " Mbps";
}

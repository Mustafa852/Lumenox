using System.Globalization;
using System.Text;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>Windows' own repair tools. They cannot be undone, so each one is always asked about first.</summary>
public sealed class RepairViewModel : PageViewModel
{
    private const string NotesPrefix = "network-before-reset-";
    private RepairStatus? _status;
    private bool _isWaiting;
    private bool _isRunning;
    private string? _notes;

    public RepairViewModel(Shell shell) : base(shell, "Repair", "Wrench24")
    {
        RepairCommand = Command(RepairAsync);
        ResetNetworkCommand = Command(ResetNetworkAsync);
        OpenNotesCommand = new RelayCommand(() =>
        {
            if (_notes is not null)
            {
                Services.Shell.Open(_notes);
            }
        });
    }

    public AsyncCommand RepairCommand { get; }

    public AsyncCommand ResetNetworkCommand { get; }

    public RelayCommand OpenNotesCommand { get; }

    /// <summary>Also true for a repair that was started before Lumenox was closed and opened again.</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set => Set(ref _isRunning, value);
    }

    public bool CanRepair => !IsRunning && !_isWaiting;

    public int Percent => _status?.Percent ?? 0;

    public string ProgressText => _status is not { } status ? string.Empty
        : T.Format(status.Step == RepairStep.ComponentStore ? "Repair.StepStore" : "Repair.StepFiles", status.Percent);

    public bool HasResult => _status is not null && !IsRunning;

    public string ResultTitle => _status switch
    {
        null => string.Empty,
        { FinishedAt: { } finished } => T.Format("Repair.Finished", Shell.History.Moment(finished)),
        { StartedAt: var started } => T.Format("Repair.Interrupted", Shell.History.Moment(started))
    };

    public string StoreResult => _status?.ComponentStoreCode is not { } code ? string.Empty
        : _status.ComponentStoreHealthy ? T["Repair.StoreHealthy"]
        : T.Format("Repair.StoreFailed", "0x" + code.ToString("X8", CultureInfo.InvariantCulture));

    public string FilesResult => _status?.FinishedAt is null ? string.Empty : T["Repair.Files." + _status.SystemFiles];

    public string StateColor => _status switch
    {
        { FinishedAt: not null, ComponentStoreHealthy: true, SystemFiles: SystemFileResult.Healthy or SystemFileResult.Repaired } => "Success",
        _ => "Warning"
    };

    /// <summary>A file with the network settings from before the last reset.</summary>
    public bool HasNotes => _notes is not null;

    public override Task ActivateAsync()
    {
        _notes = Directory.Exists(Services.DataDirectory)
            ? Directory.GetFiles(Services.DataDirectory, NotesPrefix + "*.txt").Order(StringComparer.Ordinal).LastOrDefault()
            : null;
        ReadStatus();
        return Task.CompletedTask;
    }

    public override Task TickAsync()
    {
        if (IsRunning || _isWaiting)
        {
            ReadStatus();
        }

        return Task.CompletedTask;
    }

    private void ReadStatus()
    {
        // Unreadable for a moment while the helper replaces the file; the last known state is better than none.
        _status = Services.Repair.Read() ?? _status;
        IsRunning = _status is not null && Services.Repair.IsRunning(_status);
        RaiseAll();
    }

    private async Task RepairAsync()
    {
        if (!CanRepair || !await Shell.Dialog.ConfirmAsync(T["Repair.Files.Title"], T["Repair.Files.Confirm"], T["Repair.Files.Start"]))
        {
            return;
        }

        _isWaiting = true;
        RaiseAll();
        MachineResult result;
        try
        {
            result = await Services.Repair.RepairAsync();
        }
        finally
        {
            _isWaiting = false;
            ReadStatus();
        }

        switch (result)
        {
            case MachineResult.Done:
                // The user may be on another page by now.
                Shell.Toasts.Success(T["Repair.Files.Done"]);
                break;
            case MachineResult.Declined:
                Shell.Toasts.Info(T["Error.MachineDeclined"]);
                break;
            case MachineResult.Busy:
                Shell.Toasts.Info(T["Repair.Busy"]);
                break;
            default:
                Shell.Toasts.Error(T["Repair.Failed"]);
                break;
        }
    }

    private async Task ResetNetworkAsync()
    {
        var adapters = Services.Repair.ReadNetwork();
        var message = T["Repair.Network.Confirm"];
        if (adapters.Where(adapter => adapter.IsManual).Select(adapter => "• " + adapter.Name).ToArray() is { Length: > 0 } manual)
        {
            message += "\n\n" + T.Format("Repair.Network.Manual", string.Join('\n', manual));
        }

        if (!await Shell.Dialog.ConfirmAsync(T["Repair.Network.Title"], message, T["Repair.Network.Start"], isDanger: true))
        {
            return;
        }

        // Written first: if this fails, nothing is reset.
        Directory.CreateDirectory(Services.DataDirectory);
        var notes = Path.Combine(Services.DataDirectory,
            NotesPrefix + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".txt");
        await File.WriteAllTextAsync(notes, Describe(adapters), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        var result = await Services.Repair.ResetNetworkAsync();
        switch (result)
        {
            case MachineResult.Done or MachineResult.Partly:
                _notes = notes;
                Raise(nameof(HasNotes));
                Shell.Toasts.Success(T[result == MachineResult.Done ? "Repair.Network.Done" : "Repair.Network.Partly"]);
                break;
            case MachineResult.Declined:
                File.Delete(notes);
                Shell.Toasts.Info(T["Error.MachineDeclined"]);
                break;
            default:
                Shell.Toasts.Error(T["Repair.Failed"]);
                break;
        }
    }

    private string Describe(IReadOnlyList<AdapterNote> adapters)
    {
        var text = new StringBuilder().AppendLine(T.Format("Repair.Notes.Title", Shell.History.Moment(DateTimeOffset.Now)));
        foreach (var adapter in adapters)
        {
            string Mark(bool manual) => manual ? $" ({T["Repair.Notes.Manual"]})" : string.Empty;
            text.AppendLine().AppendLine(adapter.Name)
                .AppendLine($"  IPv4: {string.Join(", ", adapter.Addresses)}{Mark(adapter.HasManualAddress)}")
                .AppendLine($"  {T["Network.Gateway"]}: {string.Join(", ", adapter.Gateways)}")
                .AppendLine($"  DNS: {string.Join(", ", adapter.DnsServers)}{Mark(adapter.HasManualServers)}");
        }

        return text.ToString();
    }
}

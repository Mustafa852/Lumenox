using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>One program or driver that has a newer version.</summary>
public sealed class UpdateLine : ObservableObject
{
    private readonly Action _changed;
    private bool _isSelected;
    private bool _isOpen;

    public UpdateLine(UpdateChoice choice, bool isOpen, bool isSelected, Action changed)
    {
        Choice = choice;
        _isOpen = isOpen;
        _isSelected = isSelected && CanSelect;
        _changed = changed;
    }

    public UpdateChoice Choice { get; }

    public string Title => Choice.Name;

    public required string Versions { get; set; }

    /// <summary>Why it is not ticked. Empty when nothing speaks against it.</summary>
    public required string Note { get; set; }

    /// <summary>One that failed can be tried again.</summary>
    public bool CanSelect => Choice.Caution != UpdateCaution.NotHere && (Result is null || Result is { IsFinal: true, IsSuccess: false });

    /// <summary>Nothing speaks against it and nothing of it can be lost right now.</summary>
    public bool IsRecommended => CanSelect && Choice.Caution == UpdateCaution.None && !IsOpen;

    public bool IsOpen
    {
        get => _isOpen;
        set => Set(ref _isOpen, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value && CanSelect))
            {
                _changed();
            }
        }
    }

    public UpdateResult? Result { get; private set; }

    public string State { get; private set; } = string.Empty;

    public string StateColor => Result switch
    {
        null or { IsFinal: false } => "Muted",
        { IsSuccess: true } => "Success",
        { Outcome: UpdateOutcome.Skipped or UpdateOutcome.NotAllowed or UpdateOutcome.Cancelled } => "Muted",
        _ => "Warning"
    };

    public bool IsWorking => Result is { Outcome: UpdateOutcome.Installing or UpdateOutcome.Downloading };

    public void Show(UpdateResult? result, string state)
    {
        Result = result;
        State = state;
        RaiseAll();
    }
}

/// <summary>Installs newer versions. Nothing starts before the user has seen the list and agreed.</summary>
public sealed class SoftwareUpdatesViewModel : PageViewModel
{
    private static readonly TimeSpan ListLifetime = TimeSpan.FromMinutes(10);
    private readonly UpdateRunner _runner;
    private CancellationTokenSource? _run;
    private IReadOnlyList<UpdateChoice> _choices = [];
    private UpdateLine[] _chosen = [];
    private DateTimeOffset _listedAt;
    private bool _isLoading;
    private bool _isShown;
    private bool _createRestorePoint = true;
    private string _outcome = string.Empty;

    public SoftwareUpdatesViewModel(Shell shell) : base(shell, "Updates", "ArrowSync24")
    {
        _runner = new UpdateRunner(Services.Installer);
        OpenCommand = Command(OpenAsync);
        CloseCommand = new RelayCommand(() => IsShown = false);
        RefreshCommand = Command(() => LoadAsync(askAgain: true));
        InstallCommand = Command(InstallAsync);
        StopCommand = new RelayCommand(() =>
        {
            _run?.Cancel();
            RaiseAll();
        });
        RecommendedCommand = new RelayCommand(() => SelectWhere(line => line.IsRecommended));
        NoneCommand = new RelayCommand(() => SelectWhere(_ => false));
    }

    public AsyncCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    public AsyncCommand RefreshCommand { get; }

    public AsyncCommand InstallCommand { get; }

    public RelayCommand StopCommand { get; }

    public RelayCommand RecommendedCommand { get; }

    public RelayCommand NoneCommand { get; }

    public ObservableCollection<UpdateLine> Lines { get; } = new();

    public bool IsShown
    {
        get => _isShown;
        private set => Set(ref _isShown, value);
    }

    public bool IsLoading => _isLoading;

    public bool IsRunning => _run is not null;

    public bool IsBusy => IsLoading || IsRunning;

    public bool IsIdle => !IsBusy;

    public bool CanStop => _run is { IsCancellationRequested: false };

    public bool CanInstall => IsIdle && Lines.Any(line => line.IsSelected);

    public string InstallText => T.Format("Updates.Install", Lines.Count(line => line.IsSelected));

    /// <summary>Only installs for the whole computer are worth a restore point; the others need no administrator.</summary>
    public bool CreateRestorePoint
    {
        get => _createRestorePoint;
        set => Set(ref _createRestorePoint, value);
    }

    public string Summary
    {
        get
        {
            if (IsLoading)
            {
                return T["Updates.Loading"];
            }

            if (IsRunning)
            {
                return CanStop
                    ? T.Format("Updates.Running", _chosen.Count(line => line.Result is { IsFinal: true }), _chosen.Length)
                    : T["Updates.Stopping"];
            }

            return _outcome.Length > 0 ? _outcome : Lines.Count == 0 ? T["Updates.Empty"] : T.Format("Updates.Count", Lines.Count);
        }
    }

    public override void OnLanguageChanged()
    {
        _outcome = string.Empty;
        foreach (var line in Lines)
        {
            (line.Versions, line.Note) = Words(line.Choice);
            line.Show(line.Result, line.Result is { } result ? Describe(result) : string.Empty);
        }

        base.OnLanguageChanged();
    }

    private async Task OpenAsync()
    {
        IsShown = true;
        if (!IsBusy)
        {
            // An old list would offer what is long installed, and older versions did not note who a program belongs to.
            await LoadAsync(DateTimeOffset.Now - _listedAt > ListLifetime);
        }
    }

    private async Task LoadAsync(bool askAgain)
    {
        if (IsBusy || !Services.Settings.Current.AllowOnlineChecks)
        {
            return;
        }

        _isLoading = true;
        _outcome = string.Empty;
        RaiseAll();
        try
        {
            if (askAgain)
            {
                await AskAsync();
            }

            var choices = UpdatePlan.Build(Services.Online.Answers, Shell.Computer.KnownFacts?.Graphics);
            Show(choices, await Services.Installer.FindOpenAsync(choices));
            if (Services.Online.Answers.Programs is null)
            {
                _outcome = T.Format("Computer.NoAnswer", "winget");
            }
        }
        finally
        {
            _isLoading = false;
            RaiseAll();
        }
    }

    private async Task AskAsync()
    {
        await Services.Online.CheckUpdatesAsync();
        _listedAt = DateTimeOffset.Now;
        Shell.Computer.OnUpdatesChecked();
    }

    /// <summary>Fills the list. Ticks the user set survive when the offer is still the same.</summary>
    public void Show(IReadOnlyList<UpdateChoice> choices, IReadOnlySet<string> open)
    {
        var before = Lines.Where(line => line.Result is null && line.IsOpen == open.Contains(line.Choice.Id))
            .ToDictionary(line => line.Choice, line => line.IsSelected);
        _choices = choices;
        IsShown = true;
        Replace(Lines, choices.Select(choice =>
        {
            var isOpen = open.Contains(choice.Id);
            return Create(choice, isOpen, before.TryGetValue(choice, out var selected) ? selected : choice.Caution == UpdateCaution.None && !isOpen);
        }));
        RaiseAll();
    }

    /// <summary>Shows how far one of the updates is.</summary>
    public void Report(string id, UpdateResult result)
    {
        if (Lines.FirstOrDefault(line => line.Choice.Id == id) is { } line)
        {
            line.Show(result, Describe(result));
            Raise(nameof(Summary));
        }
    }

    private async Task InstallAsync()
    {
        if (!CanInstall)
        {
            return;
        }

        // Something may have been opened since the list was made.
        var open = await Services.Installer.FindOpenAsync(_choices);
        foreach (var line in Lines)
        {
            line.IsOpen = open.Contains(line.Choice.Id);
        }

        var chosen = Lines.Where(line => line.IsSelected).ToArray();
        var message = T.Format("Updates.Confirm", chosen.Length);
        if (chosen.Any(line => line.Choice.NeedsAdministrator))
        {
            message += "\n\n" + T["Updates.ConfirmAdministrator"];
        }

        if (chosen.Where(line => line.IsOpen).Select(line => "• " + line.Title).ToArray() is { Length: > 0 } running)
        {
            message += "\n\n" + T.Format("Updates.ConfirmOpen", string.Join('\n', running));
        }

        // Always asked: it cannot be undone here, and it accepts licences in the user's name.
        if (!await Shell.Dialog.ConfirmAsync(T["Updates.ConfirmTitle"], message, InstallText) || IsBusy)
        {
            return;
        }

        _outcome = string.Empty;
        foreach (var line in chosen)
        {
            line.Show(null, string.Empty);
        }

        _chosen = chosen;
        using var run = new CancellationTokenSource();
        _run = run;
        MachineResult answer;
        try
        {
            RaiseAll();
            answer = await _runner.RunAsync(chosen.Select(line => line.Choice).ToArray(), CreateRestorePoint, Report, run.Token);
            if (answer == MachineResult.Done)
            {
                await VerifyAsync(chosen);
            }
        }
        finally
        {
            _run = null;
            RaiseAll();
        }

        if (answer != MachineResult.Done)
        {
            foreach (var line in chosen)
            {
                line.Show(null, string.Empty);
            }

            _outcome = T[answer == MachineResult.Busy ? "Updates.Busy" : "Updates.NoRestorePoint"];
            RaiseAll();
            Shell.Toasts.Error(_outcome);
            return;
        }

        foreach (var line in chosen)
        {
            line.IsSelected = false;
        }

        var results = chosen.Select(line => line.Result!).ToArray();
        var done = results.Count(result => result.IsSuccess);
        _outcome = T.Format("Updates.Finished", done, results.Length - done);
        if (results.Any(result => result.Outcome is UpdateOutcome.RestartNeeded or UpdateOutcome.RestartFirst))
        {
            _outcome += " " + T["Updates.RestartNote"];
        }

        RaiseAll();
        // The user may be on another page by now.
        if (done > 0)
        {
            Shell.Toasts.Success(_outcome);
        }
        else
        {
            Shell.Toasts.Info(_outcome);
        }
    }

    /// <summary>An installer may say "done" without doing it, so the list of installed programs has the last word.</summary>
    private async Task VerifyAsync(IReadOnlyList<UpdateLine> chosen)
    {
        if (!chosen.Any(line => line.Result is { IsSuccess: true }))
        {
            return;
        }

        await AskAsync();
        var offered = UpdatePlan.Build(Services.Online.Answers, Shell.Computer.KnownFacts?.Graphics);
        foreach (var line in chosen.Where(line => line.Result is { Outcome: UpdateOutcome.Done } && offered.Contains(line.Choice)))
        {
            Report(line.Choice.Id, new UpdateResult(UpdateOutcome.Unchanged));
        }
    }

    private void SelectWhere(Func<UpdateLine, bool> wanted)
    {
        foreach (var line in Lines)
        {
            line.IsSelected = wanted(line);
        }
    }

    private UpdateLine Create(UpdateChoice choice, bool isOpen, bool isSelected) => new(choice, isOpen, isSelected, () =>
    {
        Raise(nameof(CanInstall));
        Raise(nameof(InstallText));
    })
    {
        Versions = Words(choice).Versions,
        Note = Words(choice).Note
    };

    private (string Versions, string Note) Words(UpdateChoice choice) => (
        choice.Available.Length == 0 ? T["Updates.DriverSource"] : $"{choice.Installed} → {choice.Available}",
        choice.Caution == UpdateCaution.None ? string.Empty : T["Updates.Caution." + choice.Caution]);

    private string Describe(UpdateResult result) => result is { Outcome: UpdateOutcome.Downloading, Bytes: > 0 and var bytes }
        ? T.Format("Updates.DownloadingBytes", Formatting.Bytes(bytes))
        : result.Outcome == UpdateOutcome.Failed
        ? T.Format("Updates.State.Failed", $"0x{result.Code:X8}")
        : T["Updates.State." + result.Outcome];
}

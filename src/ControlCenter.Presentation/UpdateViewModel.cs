using ControlCenter.Core;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Updates;

namespace ControlCenter.Presentation;

/// <summary>Turns the update manager's state into the banner, the start-up countdown and settings text.</summary>
public sealed class UpdateViewModel : ObservableObject
{
    private const int CountdownSeconds = 8;
    private readonly Shell _shell;
    private readonly UpdateManager _manager;
    private bool _isCountingDown;
    private int _countdown;
    private bool _postponed;

    public UpdateViewModel(Shell shell)
    {
        _shell = shell;
        _manager = shell.Services.Updates;
        _manager.PropertyChanged += (_, _) => Refresh();
        CheckCommand = new AsyncCommand(CheckManuallyAsync, shell.Toasts.Error);
        PrimaryCommand = new AsyncCommand(RunPrimaryActionAsync, shell.Toasts.Error);
        InstallNowCommand = new RelayCommand(() => Install(RelaunchMode.Normal));
        PostponeCommand = new RelayCommand(() =>
        {
            _postponed = true;
            IsCountingDown = false;
            Refresh();
        });
        OpenReleaseCommand = new RelayCommand(() =>
        {
            if (_manager.Release is { } release)
            {
                shell.Services.Shell.Open(release.PageUrl.ToString());
            }
        });
    }

    private Localizer T => _shell.Services.Text;

    public AsyncCommand CheckCommand { get; }

    public AsyncCommand PrimaryCommand { get; }

    public RelayCommand InstallNowCommand { get; }

    public RelayCommand PostponeCommand { get; }

    public RelayCommand OpenReleaseCommand { get; }

    public string CurrentVersionText => "v" + VersionNumbers.Display(_manager.CurrentVersion);

    public string NewVersionText => _manager.Release is { } release ? "v" + VersionNumbers.Display(release.Version) : string.Empty;

    public double ProgressPercent => _manager.Progress * 100;

    public bool IsDownloading => _manager.State == UpdateState.Downloading;

    public bool IsBusy => _manager.State is UpdateState.Checking or UpdateState.Downloading or UpdateState.Installing;

    public bool IsBannerVisible => _manager.Release is not null &&
        _manager.State is UpdateState.Available or UpdateState.Downloading or UpdateState.Ready or UpdateState.Failed;

    public bool HasRelease => _manager.Release is not null;

    public string ReleaseNotes => _manager.Release is { } release ? PlainText(release.Notes) : string.Empty;

    public string PrimaryText => _manager.State switch
    {
        UpdateState.Ready => T["Update.InstallNow"],
        UpdateState.Failed => T["Update.Retry"],
        _ => T["Update.Download"]
    };

    public bool CanUsePrimary => _manager.State is UpdateState.Available or UpdateState.Ready or UpdateState.Failed;

    public string StatusText => _manager.State switch
    {
        UpdateState.Checking => T["Update.Checking"],
        UpdateState.UpToDate => T["Update.UpToDate"],
        UpdateState.Available => T.Format("Update.Available", NewVersionText),
        UpdateState.Downloading => T.Format("Update.Downloading", NewVersionText, Math.Round(ProgressPercent)),
        UpdateState.Ready => T.Format("Update.Ready", NewVersionText),
        UpdateState.Installing => T["Update.Installing"],
        UpdateState.Failed => T.Format("Update.Failed", _manager.Error),
        _ => T["Update.Idle"]
    };

    public bool IsCountingDown
    {
        get => _isCountingDown;
        private set => Set(ref _isCountingDown, value);
    }

    public string CountdownText => T.Format("Update.Countdown", NewVersionText, _countdown);

    public void Refresh() => RaiseAll();

    /// <summary>A restart of Lumenox would leave the remaining updates of other programs undone.</summary>
    private bool IsInstallingSoftware => _shell.Computer.Updates.IsRunning || _shell.Game.Crashes.IsFixing;

    /// <summary>
    /// The check made when Lumenox starts. In automatic mode a new release is installed right away,
    /// after a short countdown the user can postpone.
    /// </summary>
    public async Task RunStartupCheckAsync()
    {
        if (_shell.Services.Settings.Current.UpdateMode == Core.Settings.UpdateModes.Off)
        {
            return;
        }

        await _manager.CheckAsync();
        if (!_manager.ShouldInstallAutomatically)
        {
            return;
        }

        if (_shell.Services.Appearance.IsWindowHidden)
        {
            Install(RelaunchMode.Minimized);
            return;
        }

        // Nobody wants a restart in the middle of the welcome. The banner waits behind it.
        if (_shell.Welcome.IsOpen)
        {
            return;
        }

        _postponed = false;
        IsCountingDown = true;
        for (_countdown = CountdownSeconds; _countdown > 0 && !_postponed; _countdown--)
        {
            Raise(nameof(CountdownText));
            await Task.Delay(1000);
        }

        IsCountingDown = false;
        if (!_postponed && !IsInstallingSoftware)
        {
            Install(RelaunchMode.Normal);
        }
    }

    /// <summary>Runs every few hours. It only restarts on its own while the window is out of sight.</summary>
    public async Task RunPeriodicCheckAsync()
    {
        if (_shell.Services.Settings.Current.UpdateMode == Core.Settings.UpdateModes.Off || IsCountingDown)
        {
            return;
        }

        await _manager.CheckAsync();
        if (_manager.ShouldInstallAutomatically && _shell.Services.Appearance.IsWindowHidden && !_shell.Dialog.IsOpen && !IsInstallingSoftware)
        {
            Install(RelaunchMode.Minimized);
        }
    }

    /// <summary>Installs a downloaded update as the user closes Lumenox, without reopening it.</summary>
    public void InstallOnExit()
    {
        if (_manager.ShouldInstallAutomatically)
        {
            _manager.Install(RelaunchMode.None);
        }
    }

    private void Install(RelaunchMode relaunch)
    {
        IsCountingDown = false;
        if (_manager.Install(relaunch))
        {
            _shell.Services.Shell.RequestExit();
        }
        else if (_manager.State == UpdateState.Failed)
        {
            _shell.Toasts.Error(StatusText);
        }
    }

    private async Task CheckManuallyAsync()
    {
        await _manager.CheckAsync();
        if (_manager.State == UpdateState.UpToDate)
        {
            _shell.Toasts.Success(T["Update.UpToDate"]);
        }
        else if (_manager.State == UpdateState.Failed)
        {
            _shell.Toasts.Error(StatusText);
        }
    }

    private async Task RunPrimaryActionAsync()
    {
        if (_manager.State == UpdateState.Ready)
        {
            Install(RelaunchMode.Normal);
        }
        else if (_manager.Release is null)
        {
            // The check itself failed, so try that again.
            await CheckManuallyAsync();
        }
        else
        {
            await _manager.DownloadAsync();
        }
    }

    private static string PlainText(string markdown)
    {
        var lines = markdown.Replace("\r", string.Empty).Split('\n')
            .Select(line => line.TrimStart('#', ' ').Replace("**", string.Empty).Replace("`", string.Empty))
            .Select(line => line.StartsWith("- ", StringComparison.Ordinal) ? "• " + line[2..] : line);
        var text = string.Join('\n', lines).Trim();
        var hashes = text.IndexOf("SHA-256\n", StringComparison.Ordinal);
        return hashes > 0 ? text[..hashes].Trim() : text;
    }
}

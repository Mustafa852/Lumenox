using System.ComponentModel;
using System.Diagnostics;
using ControlCenter.Core.Settings;
using ControlCenter.Core.Localization;

namespace ControlCenter.Core.Updates;

public enum UpdateState
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    Ready,
    Installing,
    Failed
}

public enum RelaunchMode
{
    Normal,
    Minimized,
    None
}

public sealed record InstallEnvironment(
    Version CurrentVersion,
    UpdatePackageKind Kind,
    string ApplicationDirectory,
    string ExecutablePath,
    string DownloadDirectory);

/// <summary>Finds, downloads, verifies and installs new GitHub releases.</summary>
public sealed class UpdateManager : ObservableObject
{
    private readonly IReleaseClient _client;
    private readonly SettingsStore _settings;
    private readonly InstallEnvironment _environment;
    private readonly Func<ProcessStartInfo, bool> _launch;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private UpdateState _state;
    private ReleaseInfo? _release;
    private double _progress;
    private string? _error;
    private string? _packagePath;

    public UpdateManager(
        IReleaseClient client,
        SettingsStore settings,
        InstallEnvironment environment,
        Func<ProcessStartInfo, bool> launch)
    {
        _client = client;
        _settings = settings;
        _environment = environment;
        _launch = launch;
    }

    public UpdateState State
    {
        get => _state;
        private set => Set(ref _state, value);
    }

    public ReleaseInfo? Release
    {
        get => _release;
        private set => Set(ref _release, value);
    }

    public double Progress
    {
        get => _progress;
        private set => Set(ref _progress, value);
    }

    public string? Error
    {
        get => _error;
        private set => Set(ref _error, value);
    }

    public Version CurrentVersion => _environment.CurrentVersion;

    public UpdatePackageKind Kind => _environment.Kind;

    /// <summary>
    /// True when a verified package should be installed without asking. Development builds (0.x)
    /// and a version that already failed to stick are left for the user to start.
    /// </summary>
    public bool ShouldInstallAutomatically =>
        State == UpdateState.Ready &&
        _settings.Current.UpdateMode == UpdateModes.Automatic &&
        _environment.CurrentVersion.Major > 0 &&
        Release is not null &&
        _settings.Current.LastAttemptedUpdate != Release.Version.ToString();

    /// <summary>Checks for a newer release and, in automatic mode, downloads it.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            if (State is UpdateState.Installing)
            {
                return;
            }

            var previous = State;
            State = UpdateState.Checking;
            Error = null;
            var latest = await _client.GetLatestAsync(cancellationToken);
            // A release whose files are still uploading is not offered until it is complete.
            if (latest is null || latest.Version <= _environment.CurrentVersion ||
                !latest.Assets.ContainsKey(ReleaseAssets.For(_environment.Kind)) ||
                !latest.Assets.ContainsKey(ReleaseAssets.Checksums))
            {
                Release = null;
                _packagePath = null;
                State = UpdateState.UpToDate;
                return;
            }

            var alreadyDownloaded = previous == UpdateState.Ready && Release?.Version == latest.Version;
            Release = latest;
            if (alreadyDownloaded)
            {
                State = UpdateState.Ready;
                return;
            }

            _packagePath = null;
            State = UpdateState.Available;
            if (_settings.Current.UpdateMode == UpdateModes.Automatic)
            {
                await DownloadCoreAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Fail(exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task DownloadAsync(CancellationToken cancellationToken = default)
    {
        if (!await _gate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            if (Release is not null && State is UpdateState.Available or UpdateState.Failed)
            {
                await DownloadCoreAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Fail(exception);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Starts installation. Returns true when the caller must now exit so files can be replaced.
    /// </summary>
    public bool Install(RelaunchMode relaunch)
    {
        if (State != UpdateState.Ready || _packagePath is null || Release is null)
        {
            return false;
        }

        try
        {
            _settings.Current.LastAttemptedUpdate = Release.Version.ToString();
            _settings.Save();
            State = UpdateState.Installing;
            ProcessStartInfo? start = null;
            if (_environment.Kind == UpdatePackageKind.Installer)
            {
                start = new ProcessStartInfo(_packagePath) { UseShellExecute = true };
                foreach (var argument in new[] { "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/CLOSEAPPLICATIONS" })
                {
                    start.ArgumentList.Add(argument);
                }

                if (relaunch != RelaunchMode.None)
                {
                    start.ArgumentList.Add(relaunch == RelaunchMode.Minimized ? "/RELAUNCHMIN" : "/RELAUNCH");
                }
            }
            else
            {
                PortableInstaller.Apply(
                    _packagePath,
                    _environment.ApplicationDirectory,
                    Path.GetFileName(_environment.ExecutablePath));
                if (relaunch != RelaunchMode.None)
                {
                    start = new ProcessStartInfo(_environment.ExecutablePath) { UseShellExecute = false };
                    start.ArgumentList.Add("--wait-pid");
                    start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (relaunch == RelaunchMode.Minimized)
                    {
                        start.ArgumentList.Add("--minimized");
                    }
                }
            }

            if (start is not null && !_launch(start))
            {
                throw new InvalidOperationException(Localizer.Instance["Error.UpdateStart"]);
            }

            return true;
        }
        catch (Exception exception) when (IsExpected(exception))
        {
            Fail(exception);
            return false;
        }
    }

    private async Task DownloadCoreAsync(CancellationToken cancellationToken)
    {
        var release = Release!;
        State = UpdateState.Downloading;
        Progress = 0;
        Error = null;
        var directory = Path.Combine(_environment.DownloadDirectory, release.Version.ToString());
        _packagePath = await _client.DownloadAsync(
            release,
            ReleaseAssets.For(_environment.Kind),
            directory,
            new ImmediateProgress(value => Progress = value),
            cancellationToken);
        State = UpdateState.Ready;
    }

    private void Fail(Exception exception)
    {
        Error = exception.Message;
        State = UpdateState.Failed;
    }

    private static bool IsExpected(Exception exception) => exception is
        HttpRequestException or TaskCanceledException or IOException or InvalidDataException or
        UnauthorizedAccessException or InvalidOperationException or Win32Exception or
        System.Text.Json.JsonException;

    /// <summary>Reports on the calling thread; WPF bindings accept property changes from any thread.</summary>
    private sealed class ImmediateProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}

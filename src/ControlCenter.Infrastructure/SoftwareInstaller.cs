using System.ComponentModel;
using System.Diagnostics;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Tweaks;
using Microsoft.Win32;

namespace ControlCenter.Infrastructure;

/// <summary>The window's side: programs of this user are updated here, everything else by the elevated helper.</summary>
public sealed class SoftwareInstaller(MachineTweakClient helper) : ISoftwareInstaller, IDisposable
{
    private readonly EventWaitHandle _stop = new(false, EventResetMode.ManualReset, UpdateHost.StopName);

    public Task<IReadOnlySet<string>> FindOpenAsync(IReadOnlyList<UpdateChoice> choices, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        var folders = Folders();
        var running = new List<string>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                if (ProgramService.PathOf(process.Id) is { } path)
                {
                    running.Add(path);
                }
            }
        }

        return (IReadOnlySet<string>)choices
            .Where(choice => folders.TryGetValue(choice.Name, out var folder)
                && running.Any(path => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)))
            .Select(choice => choice.Id).ToHashSet();
    }, cancellationToken);

    public async Task<UpdateResult> InstallAsUserAsync(string id, Action<UpdateResult> report)
    {
        try
        {
            return UpdatePlan.IsProgramId(id)
                ? await Winget.UpgradeAsync(Winget.ForUser, id, report)
                : new UpdateResult(UpdateOutcome.Failed);
        }
        catch (Win32Exception)
        {
            return new UpdateResult(UpdateOutcome.NoWinget);
        }
    }

    public Task<MachineResult> InstallAsAdministratorAsync(IReadOnlyList<string> ids, bool createRestorePoint)
    {
        _stop.Reset();
        return helper.RunAsync(MachineRequest.Update(ids, createRestorePoint));
    }

    public UpdateProgress? ReadAdministratorProgress() => StatusFile.Read<UpdateProgress>(UpdateHost.StatusPath);

    public void StopAdministrator() => _stop.Set();

    public void Dispose() => _stop.Dispose();

    /// <summary>winget shows programs under the name their installer registered.</summary>
    private static Dictionary<string, string> Folders()
    {
        const string uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
        var folders = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (hive, view) in new[]
        {
            (RegistryHive.LocalMachine, RegistryView.Registry64), (RegistryHive.LocalMachine, RegistryView.Registry32),
            (RegistryHive.CurrentUser, RegistryView.Default)
        })
        {
            using var root = RegistryKey.OpenBaseKey(hive, view);
            using var list = root.OpenSubKey(uninstall);
            foreach (var name in list?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var entry = list!.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is string title
                        && InstallFolder.Find(entry.GetValue("InstallLocation") as string, entry.GetValue("DisplayIcon") as string) is { } folder)
                    {
                        folders.TryAdd(title.Trim(), folder);
                    }
                }
                catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
                {
                    // That program is then not recognised as open.
                }
            }
        }

        return folders;
    }
}

/// <summary>The elevated side. It gets ids only; programs and arguments are written in <see cref="Winget"/>.</summary>
internal static class UpdateHost
{
    /// <summary>Made by the window. The worst another program can do with it is to end the run early.</summary>
    public const string StopName = @"Local\Lumenox.StopUpdates";

    public static string StatusPath => Path.Combine(MachineTweakHelper.Folder, "updates.json");

    public static MachineResult Run(IReadOnlyList<string> ids, bool restorePoint, Func<bool> createRestorePoint)
    {
        using var mutex = new Mutex(false, @"Global\Lumenox.Updates");
        if (!RepairRunner.Acquire(mutex))
        {
            return MachineResult.Busy;
        }

        try
        {
            if (restorePoint && !createRestorePoint())
            {
                return MachineResult.RestorePointFailed;
            }

            var progress = new UpdateProgress { StartedAt = DateTimeOffset.Now };
            var gate = new object();
            void Report(string id, UpdateResult result)
            {
                // Several downloads report at once.
                lock (gate)
                {
                    progress.Results[id] = result;
                    StatusFile.Write(StatusPath, progress, isFinal: result.IsFinal);
                }
            }

            var winget = Winget.ForAdministrator();
            var drivers = ids.Where(UpdatePlan.IsDriverId).ToArray();
            var installer = new WindowsUpdateInstaller();
            foreach (var id in drivers)
            {
                Report(id, new UpdateResult(UpdateOutcome.Downloading));
            }

            // Waited for here, because the mutex belongs to this thread. Task.Run keeps the answers from needing it.
            var fetching = Task.Run(() => installer.Download(drivers));
            Task.Run(() => UpdateQueue.RunAsync(ids.Except(drivers).ToArray(), UpdateQueue.Lanes, IsStopped,
                (id, stage) => winget is null ? Task.FromResult(new UpdateResult(UpdateOutcome.NoWinget)) : Winget.UpgradeAsync(winget, id, stage),
                Report)).GetAwaiter().GetResult();

            Exception? failure = null;
            try
            {
                fetching.GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                failure = exception;
            }

            // Drivers come last and one by one, when no other installer runs any more.
            foreach (var id in drivers)
            {
                if (IsStopped())
                {
                    break;
                }

                try
                {
                    Report(id, new UpdateResult(UpdateOutcome.Installing));
                    Report(id, failure is null ? Task.Run(() => installer.Install(id)).GetAwaiter().GetResult() : new UpdateResult(UpdateOutcome.Failed, failure.HResult));
                }
                catch (Exception exception)
                {
                    // One that fails does not hold up the others.
                    Report(id, new UpdateResult(UpdateOutcome.Failed, exception.HResult));
                }
            }

            return MachineResult.Done;
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private static bool IsStopped()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(StopName, out var stop))
            {
                using (stop)
                {
                    return stop.WaitOne(0);
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Another account answered the prompt; then the run cannot be stopped early.
        }

        return false;
    }
}

/// <summary>Installs drivers Windows Update offers for this computer. Firmware is never touched.</summary>
internal sealed class WindowsUpdateInstaller
{
    private const int Succeeded = 2;
    private readonly Dictionary<string, dynamic> _ready = new(StringComparer.OrdinalIgnoreCase);
    private dynamic? _session;

    /// <summary>Fetches all of them in one go, which Windows does side by side.</summary>
    public void Download(IReadOnlyList<string> ids)
    {
        if (ids.Count == 0)
        {
            return;
        }

        _session = WindowsUpdateDrivers.Connect();
        dynamic wanted = NewList();
        foreach (dynamic update in WindowsUpdateDrivers.Find(_session))
        {
            var id = (string)update.Identity.UpdateID;
            if (!ids.Contains(id, StringComparer.OrdinalIgnoreCase)
                || new OfferedDriver((string)update.Title, (string?)update.DriverClass ?? string.Empty, id) is { CanInstall: false })
            {
                continue;
            }

            if (!(bool)update.EulaAccepted)
            {
                update.AcceptEula();
            }

            _ready[id] = update;
            wanted.Add(update);
        }

        if (_ready.Count > 0)
        {
            dynamic downloader = _session.CreateUpdateDownloader();
            downloader.Updates = wanted;
            downloader.Download();
        }
    }

    public UpdateResult Install(string id)
    {
        if (!_ready.TryGetValue(id, out var update))
        {
            return new UpdateResult(UpdateOutcome.NotApplicable);
        }

        dynamic one = NewList();
        one.Add(update);
        if (!(bool)update.IsDownloaded)
        {
            // It did not arrive with the others; asked for alone, Windows says why.
            dynamic downloader = _session!.CreateUpdateDownloader();
            downloader.Updates = one;
            dynamic download = downloader.Download();
            if ((int)download.ResultCode != Succeeded)
            {
                return new UpdateResult(UpdateOutcome.Failed, (int)download.HResult);
            }
        }

        dynamic installer = _session!.CreateUpdateInstaller();
        installer.Updates = one;
        dynamic result = installer.Install();
        return (int)result.ResultCode != Succeeded ? new UpdateResult(UpdateOutcome.Failed, (int)result.HResult)
            : new UpdateResult((bool)result.RebootRequired ? UpdateOutcome.RestartNeeded : UpdateOutcome.Done);
    }

    private static dynamic NewList() => Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", throwOnError: true)!)!;
}

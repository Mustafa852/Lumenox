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

    public async Task<UpdateResult> InstallAsUserAsync(string id)
    {
        try
        {
            return UpdatePlan.IsProgramId(id)
                ? UpdateResult.FromWinget(await Winget.UpgradeAsync(Winget.ForUser, id))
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
            var winget = Winget.ForAdministrator();
            var drivers = new WindowsUpdateInstaller();
            foreach (var id in ids)
            {
                if (IsStopped())
                {
                    break;
                }

                progress.Results[id] = new UpdateResult(UpdateOutcome.Installing);
                StatusFile.Write(StatusPath, progress, isFinal: false);
                try
                {
                    // Waited for here, because the mutex belongs to this thread. Task.Run keeps the answer from needing it.
                    progress.Results[id] = UpdatePlan.IsDriverId(id) ? drivers.Install(id)
                        : winget is null ? new UpdateResult(UpdateOutcome.NoWinget)
                        : UpdateResult.FromWinget(Task.Run(() => Winget.UpgradeAsync(winget, id)).GetAwaiter().GetResult());
                }
                catch (Exception exception)
                {
                    // One that fails does not hold up the others.
                    progress.Results[id] = new UpdateResult(UpdateOutcome.Failed, exception.HResult);
                }

                StatusFile.Write(StatusPath, progress, isFinal: true);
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
    private dynamic? _session;
    private dynamic? _offers;

    public UpdateResult Install(string id)
    {
        _session ??= WindowsUpdateDrivers.Connect();
        _offers ??= WindowsUpdateDrivers.Find(_session);
        foreach (dynamic update in _offers)
        {
            if (!string.Equals((string)update.Identity.UpdateID, id, StringComparison.OrdinalIgnoreCase)
                || new OfferedDriver((string)update.Title, (string?)update.DriverClass ?? string.Empty, id) is { CanInstall: false })
            {
                continue;
            }

            if (!(bool)update.EulaAccepted)
            {
                update.AcceptEula();
            }

            dynamic one = Activator.CreateInstance(Type.GetTypeFromProgID("Microsoft.Update.UpdateColl", throwOnError: true)!)!;
            one.Add(update);
            dynamic downloader = _session.CreateUpdateDownloader();
            downloader.Updates = one;
            dynamic download = downloader.Download();
            if ((int)download.ResultCode != Succeeded)
            {
                return new UpdateResult(UpdateOutcome.Failed, (int)download.HResult);
            }

            dynamic installer = _session.CreateUpdateInstaller();
            installer.Updates = one;
            dynamic result = installer.Install();
            return (int)result.ResultCode != Succeeded ? new UpdateResult(UpdateOutcome.Failed, (int)result.HResult)
                : new UpdateResult((bool)result.RebootRequired ? UpdateOutcome.RestartNeeded : UpdateOutcome.Done);
        }

        return new UpdateResult(UpdateOutcome.NotApplicable);
    }
}

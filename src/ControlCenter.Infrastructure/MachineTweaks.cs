using System.ComponentModel;
using System.Diagnostics;
using System.Management;
using System.Security.Principal;
using System.Text.Json;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Infrastructure;

/// <summary>Starts a second, elevated copy of Lumenox for one request. The window itself stays unelevated.</summary>
public sealed class MachineTweakClient(string executable) : IMachineTweaks
{
    private const int UserDeclined = 1223;

    public BackupDocument Read()
    {
        try
        {
            return File.Exists(MachineTweakHelper.HistoryPath)
                ? JsonSerializer.Deserialize<BackupDocument>(File.ReadAllText(MachineTweakHelper.HistoryPath)) ?? new()
                : new();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new();
        }
    }

    // Starting with "runas" blocks until the permission prompt is answered.
    public Task<MachineResult> RunAsync(MachineRequest request, CancellationToken cancellationToken = default) => Task.Run(async () =>
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = true, Verb = "runas" };
        foreach (var argument in request.ToArguments())
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start);
            if (process is null)
            {
                return MachineResult.Failed;
            }

            await process.WaitForExitAsync(cancellationToken);
            var result = (MachineResult)process.ExitCode;
            return Enum.IsDefined(result) ? result : MachineResult.Failed;
        }
        catch (Win32Exception exception)
        {
            return exception.NativeErrorCode == UserDeclined ? MachineResult.Declined : MachineResult.Failed;
        }
    }, cancellationToken);
}

/// <summary>What the elevated copy does: one request, then it exits. It never opens a window.</summary>
public static class MachineTweakHelper
{
    internal static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Lumenox");

    public static string HistoryPath => Path.Combine(Folder, "machine-tweaks.json");

    public static MachineResult Run(IReadOnlyList<string> arguments)
    {
        if (MachineRequest.Parse(arguments) is not { } request)
        {
            return MachineResult.Invalid;
        }

        using (var identity = WindowsIdentity.GetCurrent())
        {
            if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            {
                return MachineResult.NotElevated;
            }
        }

        try
        {
            ProtectedFolder.Prepare(Folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return MachineResult.StorageNotTrusted;
        }

        if (request.Action is MachineAction.Repair or MachineAction.ResetNetwork or MachineAction.Tool or MachineAction.Update)
        {
            try
            {
                return request.Action switch
                {
                    MachineAction.Repair => RepairRunner.Repair(),
                    MachineAction.ResetNetwork => RepairRunner.ResetNetwork(),
                    MachineAction.Tool => RepairToolRunner.Run(request.Ids[0]),
                    _ => UpdateHost.Run(request.Ids, request.CreateRestorePoint, CreateRestorePoint)
                };
            }
            catch (Exception exception)
            {
                Report(exception);
                return MachineResult.Failed;
            }
        }

        // Two signed-in users must not write the history at the same time.
        using var mutex = new Mutex(false, @"Global\Lumenox.MachineTweaks");
        var owned = false;
        try
        {
            try
            {
                owned = mutex.WaitOne(TimeSpan.FromSeconds(30));
            }
            catch (AbandonedMutexException)
            {
                owned = true;
            }

            return owned
                ? MachineTweakHost.Run(
                    request,
                    ChangeJournal.Open(new WindowsRegistryStore(), RegistryRoot.LocalMachine, HistoryPath),
                    CreateRestorePoint,
                    (adapter, isIPv6, servers) => DnsApply.Now(new(adapter, isIPv6, servers)))
                : MachineResult.Failed;
        }
        catch (Exception exception)
        {
            Report(exception);
            return exception is UnauthorizedAccessException or System.Security.SecurityException ? MachineResult.Blocked : MachineResult.Failed;
        }
        finally
        {
            if (owned)
            {
                mutex.ReleaseMutex();
            }
        }
    }

    private static void Report(Exception exception) =>
        File.WriteAllText(Path.Combine(Folder, "last-error.txt"), $"{DateTime.Now:s} {exception}");

    private static bool CreateRestorePoint()
    {
        const int modifySettings = 12;
        const int beginSystemChange = 100;
        try
        {
            using var restore = new ManagementClass(@"\\.\root\default", "SystemRestore", new ObjectGetOptions());
            using var parameters = restore.GetMethodParameters("CreateRestorePoint");
            parameters["Description"] = "Lumenox";
            parameters["RestorePointType"] = modifySettings;
            parameters["EventType"] = beginSystemChange;
            using var result = restore.InvokeMethod("CreateRestorePoint", parameters, new InvokeMethodOptions());
            return Convert.ToInt64(result["ReturnValue"]) == 0;
        }
        catch (Exception exception) when (exception is ManagementException or UnauthorizedAccessException
            or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }
}

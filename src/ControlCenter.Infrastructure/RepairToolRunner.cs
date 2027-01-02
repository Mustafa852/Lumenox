using System.Diagnostics;
using System.Runtime.InteropServices;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Infrastructure;

/// <summary>The elevated side of the single tools. Every service, folder and argument is written here.</summary>
internal static class RepairToolRunner
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public static string DiskScanPath => Path.Combine(MachineTweakHelper.Folder, "disk-scan.json");

    public static MachineResult Run(string id)
    {
        using var mutex = new Mutex(false, @"Global\Lumenox.Repair");
        if (!RepairRunner.Acquire(mutex))
        {
            return MachineResult.Busy;
        }

        try
        {
            return id switch
            {
                RepairTools.Audio => Restart(["Audiosrv", "AudioEndpointBuilder"]),
                RepairTools.Bluetooth => Restart(["bthserv"]),
                RepairTools.Xbox => Restart(["GamingServices", "GamingServicesNet", "XblAuthManager", "XblGameSave", "XboxNetApiSvc"]),
                RepairTools.PrintQueue => Restart(["Spooler"], EmptyPrintQueue),
                RepairTools.WindowsUpdate => RepairWindowsUpdate(),
                RepairTools.Search => Restart(["WSearch"], RebuildSearch),
                RepairTools.Clock => SetClock(),
                RepairTools.DiskScan => ScanDisk(),
                _ => MachineResult.Invalid
            };
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    /// <summary>
    /// Stops the services and whatever depends on them, does the work in between, and starts all that ran before.
    /// The work in between never keeps them from starting again.
    /// </summary>
    /// <param name="wakesUp">Windows starts the services again within moments, so the work is done the instant they let go.</param>
    private static MachineResult Restart(string[] names, Action? between = null, bool wakesUp = false)
    {
        var present = names.Where(name => State(name) is not null).ToArray();
        if (present.Length == 0)
        {
            return MachineResult.Invalid;
        }

        var running = present.SelectMany(Dependents).Concat(present).Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(SystemChecker.IsRunning).ToArray();
        void Stop()
        {
            foreach (var name in present.Where(SystemChecker.IsRunning))
            {
                RepairRunner.Run("net.exe", ["stop", name, "/y"]);
            }
        }

        bool worked;
        if (wakesUp)
        {
            worked = Insist(() => WhileStopping(Stop, between!));
        }
        else
        {
            Stop();
            worked = between is null || Insist(between, Stop);
        }

        // What these services are for starts again even if it was off: that is why the user is here.
        // One that wakes up by itself needs no help.
        var wanted = wakesUp ? running : running.Union(present.Take(1), StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var name in wanted)
        {
            if (!SystemChecker.IsRunning(name))
            {
                // One that is just being stopped or started refuses for a moment.
                for (var attempt = 0; attempt < Attempts && RepairRunner.Run("net.exe", ["start", name]) != 0 && !SystemChecker.IsRunning(name); attempt++)
                {
                    Thread.Sleep(1000);
                }
            }
        }

        return worked && wanted.All(SystemChecker.IsRunning) ? MachineResult.Done : MachineResult.Failed;
    }

    /// <summary>
    /// net.exe only looks every 2.5 seconds whether a service has stopped. Until it says so, Windows may have started the
    /// service again, so the work is tried all the time meanwhile. It fails without harm as long as the files are held.
    /// </summary>
    private static void WhileStopping(Action stop, Action work)
    {
        var stopping = Task.Run(stop);
        try
        {
            while (true)
            {
                var last = stopping.IsCompleted;
                try
                {
                    work();
                    return;
                }
                catch (Exception exception) when (!last && exception is (IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(20);
                }
            }
        }
        finally
        {
            stopping.Wait();
        }
    }

    private const int Attempts = 4;

    /// <summary>Does something with files that another program may still hold for a moment.</summary>
    private static bool Insist(Action work, Action? beforeNext = null)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                work();
                return true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                if (attempt == Attempts)
                {
                    return false;
                }

                Thread.Sleep(1000);
                beforeNext?.Invoke();
            }
        }
    }

    private static string? State(string service) =>
        SystemChecker.Query($"SELECT State FROM Win32_Service WHERE Name = '{service}'", item => item["State"] as string).FirstOrDefault();

    private static List<string> Dependents(string service) => SystemChecker.Query(
        $"ASSOCIATORS OF {{Win32_Service.Name='{service}'}} WHERE AssocClass=Win32_DependentService Role=Antecedent",
        item => (string)item["Name"]);

    private static void EmptyPrintQueue()
    {
        foreach (var file in Directory.GetFiles(Path.Combine(Windows, @"System32\spool\PRINTERS")))
        {
            File.Delete(file);
        }
    }

    /// <summary>Windows builds its list of files anew in the background.</summary>
    private static void RebuildSearch()
    {
        using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Search", writable: true);
        key?.SetValue("SetupCompletedSuccessfully", 0, Microsoft.Win32.RegistryValueKind.DWord);
    }

    /// <summary>Puts the download folder aside, so Windows makes a new one. Only then the old one is removed.</summary>
    private static MachineResult RepairWindowsUpdate()
    {
        var folder = Path.Combine(Windows, "SoftwareDistribution");
        var aside = folder + ".lumenox";
        // UsoSvc is what wakes Windows Update up, so it goes first.
        var result = Restart(["UsoSvc", "BITS", "wuauserv"], () =>
        {
            Remove(aside);
            if (Directory.Exists(folder))
            {
                Directory.Move(folder, aside);
            }
        }, wakesUp: true);

        if (result == MachineResult.Done)
        {
            // Windows Update works again either way. What cannot be removed now goes with the next repair.
            Insist(() => Remove(aside));
        }

        return result;
    }

    private static void Remove(string folder)
    {
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static MachineResult SetClock()
    {
        if (!SystemChecker.IsRunning("W32Time"))
        {
            RepairRunner.Run("net.exe", ["start", "W32Time"]);
        }

        // A computer that was off for long needs a second question before it believes the answer.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (RepairRunner.Run("w32tm.exe", ["/resync", "/force"]) == 0)
            {
                return MachineResult.Done;
            }

            Thread.Sleep(1500);
        }

        return MachineResult.Failed;
    }

    /// <summary>Looks over the Windows drive while it is in use. What it finds Windows repairs at the next start.</summary>
    private static MachineResult ScanDisk()
    {
        var status = new DiskScanStatus(Environment.ProcessId, DateTimeOffset.Now, 0);
        StatusFile.Write(DiskScanPath, status, isFinal: false);
        var code = RepairRunner.Run("chkdsk.exe", [Path.GetPathRoot(Windows)!.TrimEnd('\\'), "/scan"],
            percent => StatusFile.Write(DiskScanPath, status = status with { Percent = percent }, isFinal: false));
        StatusFile.Write(DiskScanPath, status with { Percent = 100, FinishedAt = DateTimeOffset.Now, Code = code }, isFinal: true);
        return MachineResult.Done;
    }
}

/// <summary>Tools that need no permission, because they only touch what belongs to the signed-in user.</summary>
internal static class UserRepairs
{
    public static async Task<MachineResult> RunAsync(string id)
    {
        switch (id)
        {
            case RepairTools.Taskbar:
                return await RestartExplorerAsync(() => { });

            case RepairTools.Icons:
                return await RestartExplorerAsync(DeleteIconCache);

            case RepairTools.Store:
                Start("wsreset.exe");
                return MachineResult.Done;

            case RepairTools.MemoryTest:
                Start("mdsched.exe");
                return MachineResult.Done;

            case RepairTools.Display:
                return RestartDisplayDriver() ? MachineResult.Done : MachineResult.Failed;

            default:
                return MachineResult.Invalid;
        }
    }

    private static void Start(string program) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, program)) { UseShellExecute = true })?.Dispose();

    private static async Task<MachineResult> RestartExplorerAsync(Action between)
    {
        using var self = Process.GetCurrentProcess();
        bool Runs() => Process.GetProcessesByName("explorer").Any(process => process.SessionId == self.SessionId);
        foreach (var explorer in Process.GetProcessesByName("explorer").Where(process => process.SessionId == self.SessionId))
        {
            using (explorer)
            {
                explorer.Kill();
                await explorer.WaitForExitAsync();
            }
        }

        try
        {
            between();
        }
        finally
        {
            // Windows usually brings the desktop back by itself.
            for (var i = 0; i < 20 && !Runs(); i++)
            {
                await Task.Delay(200);
            }

            if (!Runs())
            {
                Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")))?.Dispose();
                await Task.Delay(1000);
            }
        }

        return Runs() ? MachineResult.Done : MachineResult.Failed;
    }

    /// <summary>Only the files Windows draws anew. One that is in use stays.</summary>
    private static void DeleteIconCache()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var folder = Path.Combine(local, @"Microsoft\Windows\Explorer");
        foreach (var file in Directory.GetFiles(folder, "iconcache_*.db").Append(Path.Combine(local, "IconCache.db")))
        {
            try
            {
                File.Delete(file);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Presses Windows+Ctrl+Shift+B, which is how Windows lets a user restart the graphics driver.</summary>
    private static bool RestartDisplayDriver()
    {
        ushort[] keys = [0x5B, 0x11, 0x10, 0x42];
        const uint keyUp = 2;
        var inputs = keys.Select(key => new Input { Kind = 1, Key = key })
            .Concat(keys.Reverse().Select(key => new Input { Kind = 1, Key = key, Flags = keyUp })).ToArray();
        return SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>()) == inputs.Length;
    }

    /// <summary>INPUT with its keyboard part, on 64-bit Windows.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct Input
    {
        [FieldOffset(0)] public uint Kind;
        [FieldOffset(8)] public ushort Key;
        [FieldOffset(12)] public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern uint SendInput(uint count, Input[] inputs, int size);
}

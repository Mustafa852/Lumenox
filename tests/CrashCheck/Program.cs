using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Runtime.InteropServices;
using ControlCenter.Core.Games;
using ControlCenter.Infrastructure;

// Lets a program crash for real and expects the watcher to call and the report to name it.
if (args is ["crash"])
{
    // Build servers start programs in a mode in which Windows ignores their crashes. Games are not started like that.
    Console.WriteLine($"error mode was {SetErrorMode(0):X}");
    RaiseFailFastException(0, 0, 0);
}

if (Environment.GetEnvironmentVariable("CI") != "true")
{
    Console.WriteLine("Only for CI: this crashes a program on purpose.");
    return 2;
}

var folder = Directory.CreateTempSubdirectory("lumenox-crash").FullName;
var told = new TaskCompletionSource();
using var watcher = new CrashWatcher(folder, () => told.TrySetResult());
await Task.Delay(1000);
using (var game = Process.Start(Environment.ProcessPath!, "crash"))
{
    if (!game.WaitForExit(30000))
    {
        game.Kill();
        Console.WriteLine("The program did not end.");
        return 1;
    }

    Console.WriteLine($"ended with {game.ExitCode:X8}");
}

var wasTold = await Task.WhenAny(told.Task, Task.Delay(TimeSpan.FromSeconds(45))) == told.Task;
var records = await new CrashReader(new WindowsRegistryStore(), folder).ReadAsync(TimeSpan.FromMinutes(5));
Console.WriteLine($"told: {wasTold}, recording: {records.IsRecording}, page file by Windows: {records.WindowsManagesPageFile}");
foreach (var crash in records.Crashes ?? [])
{
    Console.WriteLine($"{crash.Program} | {crash.ProgramPath} | {crash.Module} | {crash.Code:X8}");
}

var found = CrashReport.Build(records).Games.SingleOrDefault(game => game.Name == "Check");
Console.WriteLine(found is null ? "The crash was not found." : $"{found.Name}: {found.Cause}, times: {found.Count}");
if (wasTold && found is { Count: 1 })
{
    return 0;
}

// What Windows wrote instead.
using (var log = new EventLogReader(new EventLogQuery("Application", PathType.LogName, "*[System[TimeCreated[timediff(@SystemTime) <= 180000]]]")))
{
    while (log.ReadEvent() is { } record)
    {
        using (record)
        {
            Console.WriteLine($"{record.TimeCreated:T} {record.ProviderName} {record.Id} {string.Join(" | ", record.Properties.Take(4).Select(item => item.Value))}");
        }
    }
}

return 1;

[DllImport("kernel32.dll")]
static extern uint SetErrorMode(uint mode);

[DllImport("kernel32.dll")]
static extern void RaiseFailFastException(nint record, nint context, uint flags);

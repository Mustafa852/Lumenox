using System.Diagnostics;
using System.Runtime.InteropServices;
using ControlCenter.Core.Games;
using ControlCenter.Infrastructure;

// Lets a program crash for real and expects the watcher to call and the report to name it.
if (args is ["crash"])
{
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
return wasTold && found is { Count: 1 } ? 0 : 1;

[DllImport("kernel32.dll")]
static extern void RaiseFailFastException(nint record, nint context, uint flags);

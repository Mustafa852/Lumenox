using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ControlCenter.Core.Computer;

namespace ControlCenter.Infrastructure;

/// <summary>Asks Windows Update which drivers it has for this computer. Nothing is downloaded or installed.</summary>
public sealed class WindowsUpdateDrivers : IWindowsUpdateDrivers
{
    public Task<IReadOnlyList<OfferedDriver>> SearchAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<OfferedDriver>>(() =>
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session")
            ?? throw new PlatformNotSupportedException("Windows Update is not available.");
        dynamic session = Activator.CreateInstance(type)!;
        session.ClientApplicationID = "Lumenox";
        dynamic found = session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Driver'");
        const int succeeded = 2;
        if ((int)found.ResultCode != succeeded)
        {
            throw new InvalidOperationException("Windows Update did not finish the search.");
        }

        var drivers = new List<OfferedDriver>();
        foreach (dynamic update in found.Updates)
        {
            drivers.Add(new OfferedDriver((string)update.Title, (string?)update.DriverClass ?? string.Empty));
        }

        return drivers;
    }, cancellationToken);
}

/// <summary>Lists newer versions through Windows' own package manager. Nothing is installed and no terms are accepted.</summary>
public sealed class WingetPrograms : IProgramUpdates
{
    public async Task<IReadOnlyList<ProgramUpdate>> ListAsync(CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        foreach (var argument in new[] { "list", "--upgrade-available", "--source", "winget", "--disable-interactivity" })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("winget could not be started.");
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            const int nothingFound = unchecked((int)0x8A150014);
            if (process.ExitCode == nothingFound)
            {
                return [];
            }

            // A table that cannot be read must not look like "everything is up to date".
            return process.ExitCode == 0 && WingetTable.Parse(output) is { Count: > 0 } programs
                ? programs
                : throw new InvalidOperationException($"winget exited with code {process.ExitCode}.");
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill();
            }
            catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
            {
                // It ended on its own.
            }

            throw;
        }
    }
}

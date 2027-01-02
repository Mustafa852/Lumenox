using ControlCenter.Core.Computer;

namespace ControlCenter.Infrastructure;

/// <summary>Asks Windows Update which drivers it has for this computer. Nothing is downloaded or installed.</summary>
public sealed class WindowsUpdateDrivers : IWindowsUpdateDrivers
{
    private const int Succeeded = 2;

    public Task<IReadOnlyList<OfferedDriver>> SearchAsync(CancellationToken cancellationToken = default) => Task.Run<IReadOnlyList<OfferedDriver>>(() =>
    {
        var drivers = new List<OfferedDriver>();
        foreach (dynamic update in Find(Connect()))
        {
            drivers.Add(new OfferedDriver((string)update.Title, (string?)update.DriverClass ?? string.Empty, (string)update.Identity.UpdateID)
            {
                Date = DateOnly.FromDateTime((DateTime)update.DriverVerDate), HardwareId = (string?)update.DriverHardwareID
            });
        }

        return drivers;
    }, cancellationToken);

    internal static dynamic Connect()
    {
        var type = Type.GetTypeFromProgID("Microsoft.Update.Session")
            ?? throw new PlatformNotSupportedException("Windows Update is not available.");
        dynamic session = Activator.CreateInstance(type)!;
        session.ClientApplicationID = "Lumenox";
        return session;
    }

    internal static dynamic Find(dynamic session)
    {
        dynamic found = session.CreateUpdateSearcher().Search("IsInstalled=0 and IsHidden=0 and Type='Driver'");
        return (int)found.ResultCode == Succeeded
            ? found.Updates
            : throw new InvalidOperationException("Windows Update did not finish the search.");
    }
}

/// <summary>Lists newer versions through Windows' own package manager. Nothing is installed and no terms are accepted.</summary>
public sealed class WingetPrograms : IProgramUpdates
{
    public async Task<IReadOnlyList<ProgramUpdate>> ListAsync(CancellationToken cancellationToken = default)
    {
        // Both lists at once: each takes winget several seconds.
        var machine = ListAsync(["--scope", "machine"], cancellationToken);
        IReadOnlyList<ProgramUpdate> all;
        try
        {
            all = await ListAsync([], cancellationToken);
        }
        catch
        {
            _ = machine.ContinueWith(task => task.Exception, TaskScheduler.Default);
            throw;
        }

        try
        {
            var everyone = (await machine).Select(program => program.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            return all.Select(program => program with { MachineWide = everyone.Contains(program.Id) }).ToArray();
        }
        catch (InvalidOperationException)
        {
            // Then an installer that needs permission asks for it itself.
            return all;
        }
    }

    private static async Task<IReadOnlyList<ProgramUpdate>> ListAsync(string[] filter, CancellationToken cancellationToken)
    {
        var (code, output) = await Winget.RunAsync(Winget.ForUser,
            ["list", "--upgrade-available", "--source", "winget", "--disable-interactivity", .. filter], cancellationToken);
        const int nothingFound = unchecked((int)0x8A150014);
        if (code == nothingFound)
        {
            return [];
        }

        // A table that cannot be read must not look like "everything is up to date".
        return code == 0 && WingetTable.Parse(output) is { Count: > 0 } programs
            ? programs
            : throw new InvalidOperationException($"winget exited with code {code}.");
    }
}

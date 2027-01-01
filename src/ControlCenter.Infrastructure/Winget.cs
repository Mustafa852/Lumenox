using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using ControlCenter.Core.Computer;

namespace ControlCenter.Infrastructure;

/// <summary>Windows' own package manager.</summary>
internal static class Winget
{
    private const string Family = "Microsoft.DesktopAppInstaller_8wekyb3d8bbwe";

    /// <summary>What a user types as "winget". It lives in a folder every program of this user can write to.</summary>
    public static string ForUser => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");

    /// <summary>The file itself, in the folder only Windows can write to. Nothing else may run as administrator.</summary>
    public static string? ForAdministrator()
    {
        uint count = 0;
        uint length = 0;
        const int moreData = 122;
        if (GetPackagesByPackageFamily(Family, ref count, 0, ref length, 0) != moreData || count == 0)
        {
            return null;
        }

        var names = Marshal.AllocHGlobal((int)count * nint.Size);
        var buffer = Marshal.AllocHGlobal((int)length * sizeof(char));
        try
        {
            if (GetPackagesByPackageFamily(Family, ref count, names, ref length, buffer) != 0)
            {
                return null;
            }

            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"WindowsApps\Microsoft.DesktopAppInstaller_");
            for (var index = 0; index < count; index++)
            {
                var path = new StringBuilder(1024);
                var size = (uint)path.Capacity;
                if (GetPackagePathByFullName(Marshal.PtrToStringUni(Marshal.ReadIntPtr(names, index * nint.Size))!, ref size, path) != 0)
                {
                    continue;
                }

                var file = Path.GetFullPath(Path.Combine(path.ToString(), "winget.exe"));
                if (file.StartsWith(root, StringComparison.OrdinalIgnoreCase) && File.Exists(file))
                {
                    return file;
                }
            }

            return null;
        }
        finally
        {
            Marshal.FreeHGlobal(names);
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>Checks of the downloaded file stay on, and no installer is allowed to restart the computer.</summary>
    public static async Task<UpdateResult> UpgradeAsync(string executable, string id, Action<UpdateResult> report)
    {
        using var process = Start(executable,
        [
            "upgrade", "--id", id, "--exact", "--source", "winget", "--silent", "--disable-interactivity",
            "--accept-package-agreements", "--accept-source-agreements"
        ]);
        var arrived = false;
        using var timer = new Timer(_ =>
        {
            if (!Volatile.Read(ref arrived) && Arrived(id) is > 0 and var bytes)
            {
                report(new UpdateResult(UpdateOutcome.Downloading, Bytes: bytes));
            }
        }, null, 1000, 1000);
        var isDownloading = false;
        while (await process.StandardOutput.ReadLineAsync() is { } line)
        {
            // The words are in the language of Windows, but only the line about the download names an address.
            if (line.Contains("://", StringComparison.Ordinal) && !line.Contains('('))
            {
                // An address in the licence may have come first and looked the same.
                if (Volatile.Read(ref arrived))
                {
                    Volatile.Write(ref arrived, false);
                    report(new UpdateResult(UpdateOutcome.Downloading));
                }

                isDownloading = true;
            }
            else if (isDownloading && line.Count(char.IsLetter) > 8)
            {
                // The next sentence says that the file is the one its maker registered.
                isDownloading = false;
                Volatile.Write(ref arrived, true);
                report(new UpdateResult(UpdateOutcome.Installing));
            }
        }

        await process.WaitForExitAsync();
        return UpdateResult.FromWinget(process.ExitCode);
    }

    /// <summary>How much of an installer is on the drive, or null when it cannot be seen.</summary>
    private static long? Arrived(string id)
    {
        try
        {
            return new DirectoryInfo(Path.Combine(Path.GetTempPath(), "WinGet")).EnumerateDirectories(id + ".*", SearchOption.AllDirectories)
                .SelectMany(folder => folder.EnumerateFiles()).Where(file => file.LastWriteTimeUtc > DateTime.UtcNow.AddMinutes(-2))
                .Select(file => (long?)file.Length).Max();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Process Start(string executable, string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            WorkingDirectory = Environment.SystemDirectory
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        return Process.Start(start) ?? throw new InvalidOperationException("winget could not be started.");
    }

    public static async Task<(int Code, string Output)> RunAsync(string executable, string[] arguments, CancellationToken cancellationToken = default)
    {
        using var process = Start(executable, arguments);
        try
        {
            var output = await process.StandardOutput.ReadToEndAsync(cancellationToken);
            await process.WaitForExitAsync(cancellationToken);
            return (process.ExitCode, output);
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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagesByPackageFamily(string family, ref uint count, nint names, ref uint length, nint buffer);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetPackagePathByFullName(string name, ref uint length, StringBuilder path);
}

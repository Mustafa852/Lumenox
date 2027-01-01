using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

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
    public static async Task<int> UpgradeAsync(string executable, string id) => (await RunAsync(executable,
    [
        "upgrade", "--id", id, "--exact", "--source", "winget", "--silent", "--disable-interactivity",
        "--accept-package-agreements", "--accept-source-agreements"
    ])).Code;

    public static async Task<(int Code, string Output)> RunAsync(string executable, string[] arguments, CancellationToken cancellationToken = default)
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

        using var process = Process.Start(start) ?? throw new InvalidOperationException("winget could not be started.");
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

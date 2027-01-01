using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Management;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.SystemTools;
using Microsoft.Win32;

namespace ControlCenter.Infrastructure;

/// <summary>Looks for trouble without changing anything and without administrator rights.</summary>
public sealed class SystemChecker(HttpClient http) : ISystemChecker
{
    public async Task<CheckFinding> RunAsync(SystemCheck check, CancellationToken cancellationToken = default)
    {
        try
        {
            return check switch
            {
                SystemCheck.Internet => await InternetAsync(cancellationToken),
                SystemCheck.Clock => await ClockAsync(cancellationToken),
                _ => await Task.Run(() => Look(check), cancellationToken).WaitAsync(TimeSpan.FromSeconds(20), cancellationToken)
            };
        }
        catch (Exception exception) when (exception is ManagementException or EventLogException or UnauthorizedAccessException or IOException
            or System.Security.SecurityException or TimeoutException or InvalidOperationException or FormatException
            or System.Runtime.InteropServices.COMException)
        {
            return new CheckFinding(check, FindingState.Unknown);
        }
    }

    private async Task<DateTimeOffset?> AskServerAsync(CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        using var response = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=0", limit.Token);
        return response.Headers.Date;
    }

    private async Task<CheckFinding> InternetAsync(CancellationToken cancellationToken)
    {
        try
        {
            await AskServerAsync(cancellationToken);
            return new CheckFinding(SystemCheck.Internet, FindingState.Fine);
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // A clock that is years off breaks secure connections too, so this alone is no proof.
            return new CheckFinding(SystemCheck.Internet, FindingState.Problem);
        }
    }

    private async Task<CheckFinding> ClockAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await AskServerAsync(cancellationToken) is not { } real)
            {
                return new CheckFinding(SystemCheck.Clock, FindingState.Unknown);
            }

            var off = Math.Abs((DateTimeOffset.UtcNow - real).TotalSeconds);
            return off < 60 ? new CheckFinding(SystemCheck.Clock, FindingState.Fine)
                : new CheckFinding(SystemCheck.Clock, FindingState.Problem, Math.Round(off / 60).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when (exception is HttpRequestException || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new CheckFinding(SystemCheck.Clock, FindingState.Unknown);
        }
    }

    private static CheckFinding Look(SystemCheck check)
    {
        switch (check)
        {
            case SystemCheck.Audio:
                return Judge(check, !IsRunning("Audiosrv") || !HasSpeaker());

            case SystemCheck.PrintQueue:
                // One that is being printed right now is not stuck.
                var stuck = Query("SELECT TimeSubmitted FROM Win32_PrintJob", item => item["TimeSubmitted"] is string time
                    && ManagementDateTimeConverter.ToDateTime(time) < DateTime.Now.AddMinutes(-10)).Count(isOld => isOld);
                return Judge(check, stuck > 0, stuck);

            case SystemCheck.HardwareErrors:
                return Count(check, "Provider[@Name='Microsoft-Windows-WHEA-Logger'] and (Level=1 or Level=2)");

            case SystemCheck.GraphicsResets:
                return Count(check, "Provider[@Name='Display'] and EventID=4101");

            case SystemCheck.MemoryExhausted:
                return Count(check, "Provider[@Name='Microsoft-Windows-Resource-Exhaustion-Detector'] and EventID=2004");

            case SystemCheck.DiskErrors:
                // 7 bad block, 11 controller error, 51 error while paging, 55 damaged file system, 153 repeated request.
                return Count(check, "(Provider[@Name='disk'] and (EventID=7 or EventID=11 or EventID=51 or EventID=153)) or (Provider[@Name='Ntfs' or @Name='Microsoft-Windows-Ntfs'] and EventID=55)");

            case SystemCheck.Devices:
                // 22 and 45: switched off by the user, and not plugged in any more.
                var broken = Query("SELECT Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ConfigManagerErrorCode <> 0 AND ConfigManagerErrorCode <> 22 AND ConfigManagerErrorCode <> 45",
                    item => item["Name"] as string ?? "—");
                return new CheckFinding(check, broken.Count > 0 ? FindingState.Problem : FindingState.Fine, string.Join(", ", broken.Distinct().Take(2)));

            case SystemCheck.Services:
                var off = Query("SELECT DisplayName FROM Win32_Service WHERE StartMode = 'Disabled' AND (Name = 'wuauserv' OR Name = 'BITS' OR Name = 'CryptSvc' OR Name = 'TrustedInstaller')",
                    item => item["DisplayName"] as string ?? "—");
                return new CheckFinding(check, off.Count > 0 ? FindingState.Problem : FindingState.Fine, string.Join(", ", off));

            case SystemCheck.DiskHealth:
                var disks = Query("SELECT FriendlyName, HealthStatus FROM MSFT_PhysicalDisk",
                    item => (Name: item["FriendlyName"] as string ?? "—", Health: item["HealthStatus"] is { } health ? Convert.ToInt32(health, CultureInfo.InvariantCulture) : -1),
                    @"root\Microsoft\Windows\Storage");
                var ill = disks.Where(disk => disk.Health is 1 or 2).Select(disk => disk.Name).ToArray();
                return ill.Length > 0 ? new CheckFinding(check, FindingState.Problem, string.Join(", ", ill))
                    : new CheckFinding(check, disks.Count > 0 && disks.All(disk => disk.Health == 0) ? FindingState.Fine : FindingState.Unknown);

            default:
                var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
                var free = drive.AvailableFreeSpace * 100d / drive.TotalSize;
                return Judge(SystemCheck.DiskSpace, free < SystemChecks.LeastFreePercent, (int)free);
        }
    }

    private static CheckFinding Judge(SystemCheck check, bool isProblem, int? count = null) =>
        new(check, isProblem ? FindingState.Problem : FindingState.Fine, count?.ToString(CultureInfo.InvariantCulture) ?? string.Empty);

    private static CheckFinding Count(SystemCheck check, string what)
    {
        var age = TimeSpan.FromDays(SystemChecks.Days).TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture);
        using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, $"*[System[({what}) and TimeCreated[timediff(@SystemTime) <= {age}]]]"));
        var count = 0;
        while (count < 1000 && reader.ReadEvent() is { } entry)
        {
            entry.Dispose();
            count++;
        }

        return Judge(check, count > 0, count);
    }

    internal static bool IsRunning(string service) =>
        Query($"SELECT State FROM Win32_Service WHERE Name = '{service}'", item => item["State"] as string).FirstOrDefault() == "Running";

    /// <summary>At least one thing to hear sound from is plugged in and switched on.</summary>
    private static bool HasSpeaker()
    {
        const int active = 1;
        using var list = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render");
        return list?.GetSubKeyNames().Any(name =>
        {
            using var device = list.OpenSubKey(name);
            return device?.GetValue("DeviceState") is active;
        }) == true;
    }

    internal static List<T> Query<T>(string query, Func<ManagementBaseObject, T> read, string scope = @"root\cimv2")
    {
        using var searcher = new ManagementObjectSearcher(scope, query);
        using var results = searcher.Get();
        var items = new List<T>();
        foreach (var result in results)
        {
            using (result)
            {
                items.Add(read(result));
            }
        }

        return items;
    }
}

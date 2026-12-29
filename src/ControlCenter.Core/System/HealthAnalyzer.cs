namespace ControlCenter.Core.SystemTools;

public enum HealthAction
{
    None,
    RelieveMemory,
    OpenCleaner,
    OpenHardware,
    OpenMonitors,
    OpenStartup,
    OpenTweaks
}

/// <summary>Null values mean "not measured" and never cost points.</summary>
public sealed record HealthInput(
    double? MemoryPercent = null,
    double? SystemDriveFreePercent = null,
    double? CpuTemperature = null,
    double? GpuTemperature = null,
    int DisplaysBelowMaximumRefresh = 0,
    int EnabledStartupEntries = 0,
    TimeSpan? Uptime = null,
    bool GameModeOff = false);

public sealed record HealthFinding(string MessageKey, object[] Arguments, HealthAction Action, int Penalty);

public sealed record HealthReport(int Score, string RatingKey, IReadOnlyList<HealthFinding> Findings);

/// <summary>A transparent score: each point lost is shown to the user with its reason.</summary>
public static class HealthAnalyzer
{
    public static HealthReport Analyze(HealthInput input)
    {
        var findings = new List<HealthFinding>();

        void Add(string key, HealthAction action, int penalty, params object[] arguments) =>
            findings.Add(new HealthFinding(key, arguments, action, penalty));

        if (input.MemoryPercent is >= 90)
        {
            Add("Health.MemoryCritical", HealthAction.RelieveMemory, 20, Math.Round(input.MemoryPercent.Value));
        }
        else if (input.MemoryPercent is >= 80)
        {
            Add("Health.MemoryHigh", HealthAction.RelieveMemory, 8, Math.Round(input.MemoryPercent.Value));
        }

        if (input.SystemDriveFreePercent is < 8)
        {
            Add("Health.DiskCritical", HealthAction.OpenCleaner, 25, Math.Round(input.SystemDriveFreePercent.Value));
        }
        else if (input.SystemDriveFreePercent is < 15)
        {
            Add("Health.DiskLow", HealthAction.OpenCleaner, 12, Math.Round(input.SystemDriveFreePercent.Value));
        }

        if (input.CpuTemperature is >= 90)
        {
            Add("Health.CpuHot", HealthAction.OpenHardware, 20, Math.Round(input.CpuTemperature.Value));
        }
        else if (input.CpuTemperature is >= 80)
        {
            Add("Health.CpuWarm", HealthAction.OpenHardware, 8, Math.Round(input.CpuTemperature.Value));
        }

        if (input.GpuTemperature is >= 90)
        {
            Add("Health.GpuHot", HealthAction.OpenHardware, 15, Math.Round(input.GpuTemperature.Value));
        }
        else if (input.GpuTemperature is >= 83)
        {
            Add("Health.GpuWarm", HealthAction.OpenHardware, 6, Math.Round(input.GpuTemperature.Value));
        }

        if (input.DisplaysBelowMaximumRefresh > 0)
        {
            Add("Health.Refresh", HealthAction.OpenMonitors, Math.Min(12, input.DisplaysBelowMaximumRefresh * 6), input.DisplaysBelowMaximumRefresh);
        }

        if (input.EnabledStartupEntries > 12)
        {
            Add("Health.StartupMany", HealthAction.OpenStartup, 10, input.EnabledStartupEntries);
        }
        else if (input.EnabledStartupEntries > 8)
        {
            Add("Health.StartupSome", HealthAction.OpenStartup, 4, input.EnabledStartupEntries);
        }

        if (input.Uptime is { TotalDays: > 14 })
        {
            Add("Health.Uptime", HealthAction.None, 5, (int)input.Uptime.Value.TotalDays);
        }

        if (input.GameModeOff)
        {
            Add("Health.GameMode", HealthAction.OpenTweaks, 4);
        }

        var score = Math.Clamp(100 - findings.Sum(finding => finding.Penalty), 0, 100);
        var rating = score >= 85 ? "Health.Rating.Great" : score >= 65 ? "Health.Rating.Good" : "Health.Rating.Attention";
        return new HealthReport(score, rating, findings.OrderByDescending(finding => finding.Penalty).ToArray());
    }
}

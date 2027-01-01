using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Localization;

namespace ControlCenter.Infrastructure;

/// <summary>Power plans through powercfg.exe, which works without elevation for the current user.</summary>
public sealed partial class PowerPlanService : IPowerPlanService
{
    private const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    private const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    private const string UltimatePerformance = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    // Ids for the copies we add when Windows does not list a plan, so the next time finds the copy.
    private const string BalancedCopy = "4c756d65-6e6f-7801-8000-000000000001";
    private const string HighPerformanceCopy = "4c756d65-6e6f-7801-8000-000000000002";
    private const string UltimatePerformanceCopy = "4c756d65-6e6f-7801-8000-000000000003";

    public Task<IReadOnlyList<PowerPlan>> ListAsync(CancellationToken cancellationToken = default) =>
        ListCoreAsync(cancellationToken);

    public async Task ActivateAsync(string planId, CancellationToken cancellationToken = default) =>
        await RunAsync(cancellationToken, "/setactive", Validate(planId));

    public async Task DeleteAsync(string planId, CancellationToken cancellationToken = default) =>
        await RunAsync(cancellationToken, "/delete", Validate(planId));

    public async Task<PowerPlanActivation> ActivateWellKnownAsync(WellKnownPowerPlan plan, CancellationToken cancellationToken = default)
    {
        var (template, copy) = plan switch
        {
            WellKnownPowerPlan.HighPerformance => (HighPerformance, HighPerformanceCopy),
            WellKnownPowerPlan.UltimatePerformance => (UltimatePerformance, UltimatePerformanceCopy),
            _ => (Balanced, BalancedCopy)
        };

        var plans = await ListCoreAsync(cancellationToken);
        var previous = plans.FirstOrDefault(item => item.IsActive)?.Id
            ?? throw new InvalidOperationException(Localizer.Instance["Error.PowerPlanRead"]);

        var existing = plans.FirstOrDefault(item => item.Id.Equals(template, StringComparison.OrdinalIgnoreCase))
            ?? plans.FirstOrDefault(item => item.Id.Equals(copy, StringComparison.OrdinalIgnoreCase));
        string? created = null;
        var target = existing?.Id;
        if (target is null)
        {
            await RunAsync(cancellationToken, "/duplicatescheme", template, copy);
            target = created = copy;
        }

        await RunAsync(cancellationToken, "/setactive", target);
        return new PowerPlanActivation(previous, target, created);
    }

    private static async Task<IReadOnlyList<PowerPlan>> ListCoreAsync(CancellationToken cancellationToken)
    {
        var output = await RunAsync(cancellationToken, "/list");
        var plans = new List<PowerPlan>();
        foreach (var line in output.Split('\n'))
        {
            var match = GuidPattern().Match(line);
            if (!match.Success)
            {
                continue;
            }

            var open = line.IndexOf('(', match.Index);
            var close = line.LastIndexOf(')');
            var name = open >= 0 && close > open ? line[(open + 1)..close].Trim() : match.Value;
            // powercfg marks the active plan with a trailing asterisk in every language.
            plans.Add(new PowerPlan(match.Value, name, line.TrimEnd().EndsWith('*')));
        }

        return plans;
    }

    private static string Validate(string planId) => Guid.TryParse(planId, out var guid)
        ? guid.ToString()
        : throw new ArgumentException("Not a power plan identifier.", nameof(planId));

    private static async Task<string> RunAsync(CancellationToken cancellationToken, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "powercfg.exe"))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            // powercfg writes plan names in the console code page.
            StandardOutputEncoding = ConsoleEncoding()
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(start)
                ?? throw new InvalidOperationException(Localizer.Instance["Error.PowerUtility"]);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                process.Kill(entireProcessTree: true);
                throw new InvalidOperationException(Localizer.Instance["Error.PowerUtilityTimeout"]);
            }

            var text = await output;
            var problem = await error;
            if (process.ExitCode != 0)
            {
                var message = string.IsNullOrWhiteSpace(problem) ? text : problem;
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(message)
                    ? $"powercfg exited with code {process.ExitCode}."
                    : message.Trim());
            }

            return text;
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(Localizer.Instance["Error.PowerUtility"], exception);
        }
    }

    private static Encoding? ConsoleEncoding()
    {
        try
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex("[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}")]
    private static partial Regex GuidPattern();
}

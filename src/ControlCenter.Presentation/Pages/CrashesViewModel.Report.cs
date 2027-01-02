using System.Globalization;
using System.Text;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.Updates;

namespace ControlCenter.Presentation.Pages;

/// <summary>Everything this section found, as a text the user can send to somebody who helps.</summary>
public sealed partial class CrashesViewModel
{
    /// <summary>Saves a file where the user chooses. Nothing is sent.</summary>
    public AsyncCommand ReportCommand { get; }

    private async Task SaveReportAsync()
    {
        if (await BuildReportAsync() is { } text && Services.Shell.SaveTextFile($"lumenox-crashes-{DateTime.Now:yyyyMMdd-HHmm}.txt", text))
        {
            Shell.Toasts.Success(T["Hardware.ReportSaved"]);
        }
    }

    /// <summary>The report without the name of the user. Null while another look is still running.</summary>
    internal async Task<string?> BuildReportAsync()
    {
        await ScanAsync();
        await LookAtGraphicsAsync();
        // Another look was still running; its result is not here yet.
        if (_summary is null || _graphics is not { } graphics)
        {
            return null;
        }

        return PrivateText.WithoutNames(
            ReportText(await Shell.Computer.GetFactsAsync(false), graphics), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
    }

    private string ReportText(ComputerFacts facts, GraphicsFindings graphics)
    {
        var report = new StringBuilder();
        void Title(string title) => report.AppendLine().AppendLine(title).AppendLine(new string('-', title.Length));
        void Lines(string text)
        {
            if (text.Length > 0)
            {
                report.AppendLine(text);
            }
        }

        report.AppendLine($"Lumenox {VersionNumbers.Display(Services.Updates.CurrentVersion)}: {T["Crash.Report.Title"]}");
        report.AppendLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        report.AppendLine(T["Crash.Report.Private"]);

        Title(T["Crash.Report.Computer"]);
        report.AppendLine($"{T["System.Os"]}: {Services.System.OperatingSystem}");
        report.AppendLine($"{T["System.Processor"]}: {facts.Processor?.Name ?? "—"}");
        foreach (var card in facts.Graphics ?? [])
        {
            report.AppendLine($"{T["System.Graphics"]}: {card.Name}, {card.DriverVersion}");
        }

        report.AppendLine($"{T["System.Memory"]}: {(facts.Memory is { Count: > 0 } memory ? Formatting.Bytes(memory.Sum(module => module.Bytes)) : "—")}");

        Title(T["Graphics.Title"]);
        Lines(GraphicsCause);
        Lines(GraphicsEvidence);
        foreach (var at in graphics.Crashes)
        {
            report.AppendLine("  " + at.LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
        }

        foreach (var step in GraphicsSteps.Where(step => step.Result.Length > 0))
        {
            report.AppendLine($"{step.Title}: {step.Result}");
        }

        Title(Summary);
        foreach (var card in Cards)
        {
            report.AppendLine().AppendLine($"{card.Title} ({card.When})");
            Lines(card.Cause);
            Lines(card.Evidence);
            Lines(card.AfterFix);
        }

        if (Notes.Length > 0)
        {
            Title(T["Crash.Notes"]);
            report.AppendLine(Notes);
        }

        return report.ToString();
    }
}

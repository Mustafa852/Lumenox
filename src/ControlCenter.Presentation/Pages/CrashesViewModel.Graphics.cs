using System.Collections.ObjectModel;
using System.Text.Json;
using ControlCenter.Core;
using ControlCenter.Core.Games;

namespace ControlCenter.Presentation.Pages;

/// <param name="Skipped">The user did not want to do it now.</param>
public sealed record TriedStep(GraphicsStep Step, DateTimeOffset At, bool Skipped);

/// <summary>One thing to try against a graphics card that crashes.</summary>
public sealed class GraphicsStepCard(GraphicsStep step)
{
    public GraphicsStep Step { get; } = step;
    public required string Title { get; init; }

    /// <summary>What to do and why. Only the step whose turn it is shows it.</summary>
    public required string Text { get; init; }

    /// <summary>What happened since it was tried. Empty before.</summary>
    public required string Result { get; init; }
    public required bool IsCurrent { get; init; }
    public required string ActionText { get; init; }
    public required AsyncCommand ActionCommand { get; init; }
    public required AsyncCommand DoneCommand { get; init; }
    public required AsyncCommand SkipCommand { get; init; }
}

/// <summary>Why the graphics card keeps crashing, and what to try, one step at a time.</summary>
public sealed partial class CrashesViewModel
{
    /// <summary>Longer than for games, to see whether it began with a driver.</summary>
    private static readonly TimeSpan GraphicsPeriod = TimeSpan.FromDays(90);
    private GraphicsFindings? _graphics;
    private bool _isLaptop;
    private List<TriedStep>? _tried;
    private bool _isLooking;

    /// <summary>Looks at the records, the driver and the programs that are open. Changes nothing.</summary>
    public AsyncCommand GraphicsCommand { get; }

    /// <summary>Forgets what was tried.</summary>
    public AsyncCommand GraphicsAgainCommand { get; }

    public bool IsLooking
    {
        get => _isLooking;
        private set => Set(ref _isLooking, value);
    }

    public bool HasGraphics => _graphics is not null;
    public string GraphicsCause => _graphics is null ? string.Empty : T[$"Graphics.Suspect.{_graphics.Suspect}.Title"];
    public string GraphicsText => _graphics is null ? string.Empty : T[$"Graphics.Suspect.{_graphics.Suspect}.Body"];
    public string GraphicsEvidence => _graphics is null ? string.Empty : string.Join('\n', _graphics.Evidence.Select(phrase => "• " + Write(phrase)));

    /// <summary>What to do now: play and wait, or go on with the next step.</summary>
    public string GraphicsNext { get; private set; } = string.Empty;

    public ObservableCollection<GraphicsStepCard> GraphicsSteps { get; } = new();

    public bool HasTried => Tried.Count > 0;

    private string TriedPath => Path.Combine(Services.DataDirectory, "graphics-steps.json");

    private List<TriedStep> Tried => _tried ??= LoadTried(TriedPath);

    public void Show(GraphicsFindings findings, bool isLaptop)
    {
        _graphics = findings;
        _isLaptop = isLaptop;
        BuildGraphics();
    }

    private async Task LookAtGraphicsAsync()
    {
        if (IsLooking)
        {
            return;
        }

        IsLooking = true;
        try
        {
            var records = Services.Heat.Mark(await Services.Crashes.ReadAsync(GraphicsPeriod));
            var facts = await Shell.Computer.GetFactsAsync(false);
            var tuning = GraphicsCheck.TuningAmong((await Services.Programs.ListAsync()).Select(program => program.Name));
            Show(GraphicsCheck.Build(records, facts, tuning, DateTimeOffset.Now), facts.IsLaptop);
        }
        finally
        {
            IsLooking = false;
        }
    }

    private void BuildGraphics()
    {
        if (_graphics is { } findings)
        {
            var current = findings.Steps.Where(step => Tried.All(item => item.Step != step)).Cast<GraphicsStep?>().FirstOrDefault();
            Replace(GraphicsSteps, findings.Steps.Select((step, index) => StepCard(findings, step, index + 1, step == current)));
            var last = Tried.Where(item => !item.Skipped).MaxBy(item => item.At);
            GraphicsNext = T[current is null ? "Graphics.Next.End"
                : last is null ? "Graphics.Next.Start"
                : findings.CountSince(last.At) == 0 ? "Graphics.Next.Wait"
                : "Graphics.Next.Again"];
        }

        foreach (var name in new[] { nameof(HasGraphics), nameof(GraphicsCause), nameof(GraphicsText), nameof(GraphicsEvidence), nameof(GraphicsNext), nameof(HasTried) })
        {
            Raise(name);
        }
    }

    private GraphicsStepCard StepCard(GraphicsFindings findings, GraphicsStep step, int number, bool isCurrent)
    {
        var tried = Tried.FirstOrDefault(item => item.Step == step);
        // What happened after the next step was tried says nothing about this one.
        var next = tried is null ? null : Tried.Where(item => !item.Skipped && item.At > tried.At).MinBy(item => item.At);
        var since = tried is null ? 0 : findings.CountSince(tried.At) - (next is null ? 0 : findings.CountSince(next.At));
        var day = tried?.At.LocalDateTime.ToString("d MMMM", Culture);
        var key = step == GraphicsStep.Power && _isLaptop ? "PowerLaptop" : step.ToString();
        var action = step is GraphicsStep.GameFiles or GraphicsStep.ShaderCache or GraphicsStep.Driver or GraphicsStep.DriverBack or GraphicsStep.Heat;
        return new GraphicsStepCard(step)
        {
            Title = T.Format("Graphics.Step.Number", number, T[$"Graphics.Step.{key}.Title"]),
            Text = T[$"Graphics.Step.{key}.Body"],
            Result = tried is null ? string.Empty
                : tried.Skipped ? T["Graphics.Skipped"]
                : since == 0 ? T.Format("Graphics.Quiet", day!) : T.Format("Graphics.NotQuiet", day!, since),
            IsCurrent = isCurrent,
            ActionText = action ? T[$"Graphics.Step.{step}.Action"] : string.Empty,
            ActionCommand = Command(() => ActAsync(findings, step)),
            DoneCommand = Command(() => TryAsync(step, false)),
            SkipCommand = Command(() => TryAsync(step, true))
        };
    }

    private async Task ActAsync(GraphicsFindings findings, GraphicsStep step)
    {
        switch (step)
        {
            case GraphicsStep.Driver:
                await Shell.NavigateAsync(Shell.Computer);
                break;
            case GraphicsStep.Heat:
                await Shell.NavigateAsync(Shell.Hardware);
                break;
            case GraphicsStep.DriverBack:
                Services.Shell.Open("devmgmt.msc");
                break;
            case GraphicsStep.ShaderCache:
                await RunStepAsync(step, new CrashFix(CrashFixKind.ShaderCache, true), T["Graphics.Title"]);
                break;
            case GraphicsStep.GameFiles when findings.Game is { SteamId: { } id } game:
                await RunStepAsync(step, new CrashFix(CrashFixKind.VerifyFiles, true, id), game.Name);
                break;
        }
    }

    private async Task RunStepAsync(GraphicsStep step, CrashFix fix, string name)
    {
        if (IsFixing || !await Shell.Dialog.ConfirmAsync(T.Format("Crash.Confirm.Title", name),
                $"{T[$"Crash.Fix.{fix.Kind}.Title"]}\n{T[$"Crash.Fix.{fix.Kind}.Body"]}", T["Crash.Confirm.Accept"]))
        {
            return;
        }

        IsFixing = true;
        try
        {
            if (await RunAsync(fix, name))
            {
                await TryAsync(step, false);
            }
        }
        finally
        {
            IsFixing = false;
        }
    }

    private Task StartOverAsync()
    {
        SaveTried([]);
        BuildGraphics();
        return Task.CompletedTask;
    }

    private Task TryAsync(GraphicsStep step, bool skipped)
    {
        SaveTried(Tried.Where(item => item.Step != step).Append(new TriedStep(step, DateTimeOffset.Now, skipped)).ToList());
        BuildGraphics();
        return Task.CompletedTask;
    }

    private void SaveTried(List<TriedStep> tried)
    {
        AtomicFile.WriteAllText(TriedPath, JsonSerializer.Serialize(tried));
        _tried = tried;
    }

    private static List<TriedStep> LoadTried(string path)
    {
        try
        {
            return File.Exists(path)
                ? (JsonSerializer.Deserialize<List<TriedStep>>(File.ReadAllText(path)) ?? []).Where(item => item is not null && Enum.IsDefined(item.Step)).ToList()
                : [];
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}

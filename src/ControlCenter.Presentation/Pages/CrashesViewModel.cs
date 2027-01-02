using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Games;
using ControlCenter.Core.SystemTools;
using ControlCenter.Core.Tweaks;

namespace ControlCenter.Presentation.Pages;

/// <summary>Something Lumenox can do about a crash. Runs only after the user saw what it does and agreed.</summary>
public sealed class CrashFixLine(CrashFix fix, string title, string text, Action changed) : ObservableObject
{
    private bool _isSelected = fix.Recommended;

    public CrashFix Fix { get; } = fix;
    public string Title { get; } = title;

    /// <summary>What happens, what it costs and whether it can be undone.</summary>
    public string Text { get; } = text;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Set(ref _isSelected, value))
            {
                changed();
            }
        }
    }
}

public sealed class CrashCard(GameCrash source) : ObservableObject
{
    public GameCrash Source { get; } = source;
    public string Title => Source.Name;
    public required string When { get; init; }
    public required string Cause { get; init; }
    public required string Explanation { get; init; }
    public required string Evidence { get; init; }
    public required string Advice { get; init; }

    /// <summary>What became of the last fix. Empty when there was none.</summary>
    public required string AfterFix { get; init; }
    public required string LinkText { get; init; }
    public required AsyncCommand LinkCommand { get; init; }
    public required AsyncCommand FixCommand { get; init; }
    public required string FixText { get; init; }
    public IReadOnlyList<CrashFixLine> Fixes { get; private set; } = [];
    public bool HasFixes => Fixes.Count > 0;
    public bool CanFix => Fixes.Any(line => line.IsSelected);

    public void Offer(IReadOnlyList<CrashFixLine> fixes) => Fixes = fixes;

    public void OnSelectionChanged() => Raise(nameof(CanFix));
}

/// <summary>Settings of a game that were put aside and can come back.</summary>
public sealed record PutAside(string Title, AsyncCommand RestoreCommand);

/// <summary>Which games closed by themselves, the likely reason, and what can be done about it.</summary>
public sealed partial class CrashesViewModel : GameSection
{
    public static readonly TimeSpan Period = TimeSpan.FromDays(30);
    private static readonly string[] RuntimePackages = ["Microsoft.VCRedist.2015+.x64", "Microsoft.VCRedist.2015+.x86"];
    private readonly string _path;
    private readonly Dictionary<string, DateTimeOffset> _fixed;
    private DateTimeOffset _seen = DateTimeOffset.Now;
    private CrashRecords? _records;
    private CrashSummary? _summary;
    private InstalledGame? _switchGame;
    private IReadOnlyList<InstalledGame> _switchGames = [];
    private IReadOnlyList<string> _overlays = [];
    private bool _isSwitchShown;
    private bool _isScanning;
    private bool _isFixing;

    public CrashesViewModel(Shell shell) : base(shell, "Crashes", "Bug24")
    {
        _path = Path.Combine(Services.DataDirectory, "crash-fixes.json");
        _fixed = Load(_path);
        ScanCommand = Command(ScanAsync);
        RecordCommand = Command(RecordAsync);
        SwitchCommand = Command(ShowSwitchAsync);
        GraphicsCommand = Command(LookAtGraphicsAsync);
        GraphicsAgainCommand = Command(StartOverAsync);
        ReportCommand = Command(SaveReportAsync);
    }

    /// <summary>A game crashed while Lumenox was open. Carries a sentence about the likely reason.</summary>
    public event Action<string>? Found;

    public AsyncCommand ScanCommand { get; }

    /// <summary>Lets Windows write crashes down again.</summary>
    public AsyncCommand RecordCommand { get; }

    /// <summary>Crashes may be missing from the list, which has to be said before anything else.</summary>
    public bool IsRecordingOff => _summary?.IsRecordingOff == true;

    public ObservableCollection<CrashCard> Cards { get; } = new();

    /// <summary>What is known about the game that closes with Alt+Tab. Empty until the user asked.</summary>
    public ObservableCollection<CrashCard> SwitchCards { get; } = new();

    /// <summary>The games on this computer, the ones that crashed first.</summary>
    public IReadOnlyList<InstalledGame> SwitchGames
    {
        get => _switchGames;
        private set => Set(ref _switchGames, value);
    }

    public InstalledGame? SwitchGame
    {
        get => _switchGame;
        set
        {
            if (Set(ref _switchGame, value))
            {
                Raise(nameof(CanSwitch));
                _isSwitchShown = false;
                SwitchCards.Clear();
            }
        }
    }

    public bool CanSwitch => SwitchGame is not null;

    public AsyncCommand SwitchCommand { get; }

    public ObservableCollection<PutAside> Aside { get; } = new();

    public bool HasAside => Aside.Count > 0;

    /// <summary>The switches for running in the background live on the settings page too.</summary>
    public SettingsViewModel Settings => Shell.Settings;

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                Raise(nameof(Summary));
            }
        }
    }

    public bool IsFixing
    {
        get => _isFixing;
        private set => Set(ref _isFixing, value);
    }

    public string Summary => _summary is null || IsScanning ? T["Crash.Scanning"]
        : _summary.Games.Count > 0 ? T.Format("Crash.Count", _summary.Games.Count)
        : T[_summary.IsComplete ? "Crash.None" : _summary.IsRecordingOff ? "Crash.NotRecorded" : "Crash.Unknown"];

    /// <summary>What happened to the whole computer in the same time.</summary>
    public string Notes => _summary is null ? string.Empty : string.Join('\n', _summary.Notes.Select(Write));

    public override Task ActivateAsync() => ScanAsync();

    public override void OnLanguageChanged()
    {
        Build();
        BuildGraphics();
        base.OnLanguageChanged();
    }

    /// <summary>Called after Windows or a game wrote down a crash. Programs that are no games stay unmentioned.</summary>
    public async Task CheckAsync()
    {
        var since = _seen;
        var records = await ReadAsync();
        var summary = CrashReport.Build(records);
        var news = summary.Games.Where(game => game.Last > since).ToArray();
        if (news.Length == 0)
        {
            return;
        }

        _seen = news.Max(game => game.Last);
        Show(records);
        var game = news[0];
        Found?.Invoke(T.Format("Crash.Found", game.Name, T[$"Crash.Cause.{game.Cause}.Title"]));
    }

    public void Show(CrashRecords records)
    {
        _records = records;
        _summary = CrashReport.Build(records);
        var crashed = _summary.Games.Select(game => game.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var chosen = SwitchGame?.Name;
        var games = records.Games.DistinctBy(game => game.Name.ToUpperInvariant())
            .OrderByDescending(game => crashed.Contains(game.Name)).ThenBy(game => game.IsGuess).ThenBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
        var shown = _isSwitchShown;
        SwitchGames = games;
        SwitchGame = games.FirstOrDefault(game => game.Name == chosen) ?? games.FirstOrDefault();
        _isSwitchShown = shown && SwitchGame?.Name == chosen;
        Build();
    }

    private async Task<CrashRecords> ReadAsync() => Services.Heat.Mark(Services.Switches.Mark(await Services.Crashes.ReadAsync(Period)));

    private async Task ShowSwitchAsync()
    {
        if (SwitchGame is null)
        {
            return;
        }

        _overlays = CrashReport.OverlaysAmong((await Services.Programs.ListAsync()).Select(program => program.Name));
        _isSwitchShown = true;
        Build();
    }

    private async Task ScanAsync()
    {
        if (IsScanning)
        {
            return;
        }

        IsScanning = true;
        try
        {
            Show(await ReadAsync());
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void Build()
    {
        if (_summary is not null)
        {
            Replace(Cards, _summary.Games.Select(Card));
        }

        if (_isSwitchShown && _records is not null && SwitchGame is { } game)
        {
            var mode = CrashReport.ProjectIn(game) is { } project ? Services.GameScreen.ModeOf(project) : null;
            Replace(SwitchCards, [Card(CrashReport.ForSwitching(game, _records, mode, _overlays))]);
        }

        Replace(Aside, Services.GameSettings.Projects().Select(project => new PutAside(
                T.Format("Crash.Aside.Restore", project), Command(() => RestoreAsync(project))))
            .Concat(Services.GameScreen.Changes.Select(change => new PutAside(
                T.Format($"Crash.Undo.{change.Kind}", change.Title), Command(() => UndoScreenAsync(change))))));
        Raise(nameof(HasAside));
        Raise(nameof(Summary));
        Raise(nameof(Notes));
        Raise(nameof(IsRecordingOff));
    }

    private CrashCard Card(GameCrash game)
    {
        CrashCard? card = null;
        var last = game.Last.LocalDateTime.ToString("d MMMM HH:mm", Culture);
        var fixedAt = _fixed.TryGetValue(game.Name, out var at) ? at : (DateTimeOffset?)null;
        card = new CrashCard(game)
        {
            When = game.Count == 0 ? T["AltTab.NoRecord.Short"] : game.Count == 1 ? T.Format("Crash.Once", last) : T.Format("Crash.Times", game.Count, last),
            Cause = T.Format("Crash.Likely", T[$"Crash.Cause.{game.Cause}.Title"]),
            Explanation = T[$"Crash.Cause.{game.Cause}.Body"],
            Evidence = string.Join('\n', game.Evidence.Select(phrase => "• " + Write(phrase))),
            Advice = string.Join('\n', game.Advice.Select(phrase => "• " + Write(phrase))),
            AfterFix = fixedAt is not { } time ? string.Empty
                : game.Cause == CrashCause.AltTab && game.Last <= time ? T["AltTab.Fixed"]
                : T.Format(game.Last > time ? "Crash.Fixed.Again" : "Crash.Fixed.Quiet", time.LocalDateTime.ToString("d MMMM HH:mm", Culture)),
            LinkText = game.Link is null ? string.Empty : T[game.Link.TextKey],
            LinkCommand = Command(() => OpenAsync(game.Link)),
            FixText = T["Crash.Fix"],
            FixCommand = Command(() => FixAsync(card!))
        };
        card.Offer(game.Fixes.Where(CanOffer).Select(fix => new CrashFixLine(
            fix, T[$"Crash.Fix.{fix.Kind}.Title"], T[$"Crash.Fix.{fix.Kind}.Body"], card.OnSelectionChanged)).ToArray());
        return card;
    }

    private bool CanOffer(CrashFix fix) => fix.Kind switch
    {
        CrashFixKind.GameSettings => fix.Target is { } project && Services.GameSettings.CanReset(project),
        CrashFixKind.Borderless or CrashFixKind.FullscreenLayer => fix.Target is { } target && Services.GameScreen.CanChange(fix.Kind, target),
        _ => true
    };

    private async Task FixAsync(CrashCard card)
    {
        var chosen = card.Fixes.Where(line => line.IsSelected).ToArray();
        if (chosen.Length == 0 || IsFixing)
        {
            return;
        }

        // Always asked, even when the user turned other questions off: a game is somebody's evening.
        if (!await Shell.Dialog.ConfirmAsync(T.Format("Crash.Confirm.Title", card.Title),
                T.Format("Crash.Confirm.Body", string.Join("\n\n", chosen.Select(line => $"• {line.Title}\n{line.Text}"))), T["Crash.Confirm.Accept"]))
        {
            return;
        }

        IsFixing = true;
        var done = 0;
        try
        {
            // Steam comes last because it takes the user to another window.
            foreach (var line in chosen.OrderBy(line => line.Fix.Kind == CrashFixKind.VerifyFiles))
            {
                try
                {
                    done += await RunAsync(line.Fix, card.Title) ? 1 : 0;
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
                {
                    Shell.Toasts.Error($"{line.Title}: {exception.Message}");
                }
            }
        }
        finally
        {
            IsFixing = false;
        }

        if (done > 0)
        {
            _fixed[card.Title] = DateTimeOffset.Now;
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_fixed));
        }

        Build();
    }

    /// <returns>False when nothing was changed; the user has been told why.</returns>
    private async Task<bool> RunAsync(CrashFix fix, string game)
    {
        switch (fix.Kind)
        {
            case CrashFixKind.VerifyFiles when fix.Target is { } id && SteamFiles.IsId(id):
                Services.Shell.Open($"steam://validate/{id}");
                Shell.Toasts.Info(T["Crash.Fix.VerifyFiles.Done"]);
                return true;

            case CrashFixKind.ShaderCache:
                var result = await Services.Cleanup.CleanAsync([await Services.Cleanup.ScanAsync(CleanupCategoryKind.ShaderCache)]);
                Shell.Toasts.Success(T.Format("Crash.Fix.ShaderCache.Done", Formatting.Bytes(result.ReclaimedBytes), result.SkippedFiles));
                return true;

            case CrashFixKind.Borderless when fix.Target is { } project:
                if (await IsOpenAsync(project))
                {
                    Shell.Toasts.Error(T.Format("AltTab.GameOpen", game));
                    return false;
                }

                Services.GameScreen.Change(fix.Kind, game, project);
                Shell.Toasts.Success(T["Crash.Fix.Borderless.Done"]);
                return true;

            case CrashFixKind.FullscreenLayer when fix.Target is { } program:
                Services.GameScreen.Change(fix.Kind, game, program);
                Shell.Toasts.Success(T["Crash.Fix.FullscreenLayer.Done"]);
                return true;

            case CrashFixKind.GameSettings when fix.Target is { } project:
                Services.GameSettings.Reset(project);
                Shell.Toasts.Success(T["Crash.Fix.GameSettings.Done"]);
                return true;

            case CrashFixKind.Runtime:
                return await UpdateRuntimeAsync();

            default:
                return false;
        }
    }

    /// <summary>Also offered on the repair page.</summary>
    internal async Task<bool> UpdateRuntimeAsync()
    {
        if (Shell.Computer.Updates.IsRunning)
        {
            Shell.Toasts.Error(T["Updates.Busy"]);
            return false;
        }

        Shell.Toasts.Info(T["Crash.Fix.Runtime.Running"]);
        var results = new Dictionary<string, UpdateResult>();
        var answer = await new UpdateRunner(Services.Installer).RunAsync(
            RuntimePackages.Select(id => new UpdateChoice(id, id, string.Empty, string.Empty, true, UpdateCaution.None)).ToArray(),
            createRestorePoint: false, (id, result) => results[id] = result, CancellationToken.None);
        if (answer != MachineResult.Done)
        {
            Shell.Toasts.Error(T["Updates.Busy"]);
            return false;
        }

        if (results.Values.FirstOrDefault(result => result.IsSuccess) is { } success)
        {
            Shell.Toasts.Success(T["Updates.State." + success.Outcome]);
            return true;
        }

        var failure = results.Values.Select(result => result.Outcome).Order().FirstOrDefault(UpdateOutcome.Failed);
        Shell.Toasts.Info(failure == UpdateOutcome.NotApplicable ? T["Crash.Fix.Runtime.Current"] : T["Updates.State." + failure]);
        return false;
    }

    private async Task RecordAsync()
    {
        const string id = TweakCatalog.CrashRecordsId;
        var title = T[$"Tweak.{id}.Title"];
        if (!await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], T.Format("Tweaks.ConfirmOn", title,
                $"{T[$"Tweak.{id}.Body"]}\n\n{T.Format("SideEffect.Label", T[$"Tweak.{id}.SideEffect"])}")))
        {
            return;
        }

        try
        {
            var change = await Services.Tweaks.SetAsync(id, true);
            Shell.History.Announce(Shell.History.WithFollowUp(T.Format("Tweaks.Applied", title), TweakCatalog.Find(id)!), change);
        }
        catch (ElevationDeclinedException exception)
        {
            Shell.Toasts.Info(exception.Message);
        }

        await ScanAsync();
    }

    private async Task RestoreAsync(string project)
    {
        if (await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], T.Format("Crash.Aside.Confirm", project)))
        {
            Services.GameSettings.Restore(project);
            Shell.Toasts.Success(T["Crash.Aside.Done"]);
            Build();
        }
    }

    /// <summary>A game that is open writes its settings again when it closes, and the change would be lost.</summary>
    private async Task<bool> IsOpenAsync(string project) =>
        (await Services.Programs.ListAsync()).Any(program => program.Path.Contains($@"\{project}\Binaries\", StringComparison.OrdinalIgnoreCase));

    private async Task UndoScreenAsync(ScreenChange change)
    {
        if (!await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], T.Format($"Crash.Undo.{change.Kind}.Confirm", change.Title)))
        {
            return;
        }

        if (change.Kind == CrashFixKind.Borderless && await IsOpenAsync(change.Target))
        {
            Shell.Toasts.Error(T.Format("AltTab.GameOpen", change.Title));
            return;
        }

        Services.GameScreen.Undo(change);
        Shell.Toasts.Success(T["Crash.Undo.Done"]);
        Build();
    }

    private static Dictionary<string, DateTimeOffset> Load(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return new();
        }
    }
}

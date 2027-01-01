using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Computer;

namespace ControlCenter.Presentation.Pages;

/// <summary>One tab of the game page. Its texts live under "Game.".</summary>
public abstract class GameSection(Shell shell, string key, string icon) : PageViewModel(shell, "Game." + key, icon)
{
    public string Hint => T[$"{Key}.Hint"];
}

/// <summary>What holds games back, sets of settings, why games crash, closing programs before a game, and measuring the result.</summary>
public sealed class GameViewModel : PageViewModel
{
    private GameSection _current;

    public GameViewModel(Shell shell) : base(shell, "Game", "Games24")
    {
        Bottlenecks = new BottlenecksViewModel(shell);
        Packages = new PackagesViewModel(shell);
        Crashes = new CrashesViewModel(shell);
        Prepare = new PrepareViewModel(shell);
        Measure = new MeasureViewModel(shell);
        Sections = [Bottlenecks, Packages, Crashes, Prepare, Measure];
        _current = Bottlenecks;
        _current.IsSelected = true;
        SelectCommand = Command(parameter => parameter is GameSection section ? SelectAsync(section) : Task.CompletedTask);
    }

    public BottlenecksViewModel Bottlenecks { get; }

    public PackagesViewModel Packages { get; }

    public CrashesViewModel Crashes { get; }

    public PrepareViewModel Prepare { get; }

    public MeasureViewModel Measure { get; }

    public IReadOnlyList<GameSection> Sections { get; }

    public AsyncCommand SelectCommand { get; }

    public GameSection Current
    {
        get => _current;
        private set => Set(ref _current, value);
    }

    public async Task SelectAsync(GameSection section)
    {
        if (section != Current)
        {
            Current.IsSelected = false;
            section.IsSelected = true;
            Current = section;
        }

        await section.ActivateAsync();
    }

    public override Task ActivateAsync() => Current.ActivateAsync();

    public override Task TickAsync() => Current.TickAsync();

    public override void OnLanguageChanged()
    {
        foreach (var section in Sections)
        {
            section.OnLanguageChanged();
        }

        base.OnLanguageChanged();
    }
}

public sealed record BottleneckItem(
    Bottleneck Source, string Icon, string Title, string State, string Text, string Advice, string LinkText, AsyncCommand LinkCommand)
{
    public string StateColor => Source.State switch
    {
        BottleneckState.Found => "Warning",
        BottleneckState.Fine => "Success",
        _ => "Muted"
    };
}

public sealed class BottlenecksViewModel : GameSection
{
    private IReadOnlyList<Bottleneck>? _found;
    private bool _isScanning;

    public BottlenecksViewModel(Shell shell) : base(shell, "Bottlenecks", "TopSpeed24")
    {
        ScanCommand = Command(() => ScanAsync(true));
    }

    public AsyncCommand ScanCommand { get; }

    public ObservableCollection<BottleneckItem> Items { get; } = new();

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

    public string Summary
    {
        get
        {
            if (_found is null || IsScanning)
            {
                return T["Game.Bottlenecks.Scanning"];
            }

            var count = _found.Count(item => item.State == BottleneckState.Found);
            return count > 0 ? T.Format("Game.Bottlenecks.Count", count)
                : T[_found.Any(item => item.State == BottleneckState.Unknown) ? "Game.Bottlenecks.NoneKnown" : "Game.Bottlenecks.None"];
        }
    }

    public override Task ActivateAsync() => ScanAsync(false);

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    private async Task ScanAsync(bool readAgain)
    {
        IsScanning = true;
        try
        {
            var facts = Shell.Computer.GetFactsAsync(readAgain);
            // The refresh rate may have been changed on the monitors page a moment ago, so this is never remembered.
            var displays = Services.Displays.DiscoverAsync();
            _found = BottleneckScan.Run(await facts, await displays, Services.Scheduling);
        }
        finally
        {
            IsScanning = false;
        }

        Build();
    }

    private void Build()
    {
        if (_found is null)
        {
            return;
        }

        Replace(Items, _found.Select(item => new BottleneckItem(
            item,
            item.Kind switch
            {
                BottleneckKind.MemorySpeed or BottleneckKind.MemoryModules => "Ram20",
                BottleneckKind.RefreshRate => "Desktop24",
                BottleneckKind.WindowsDisk or BottleneckKind.DiskSpace => "HardDrive20",
                BottleneckKind.CoreLimit => "TopSpeed24",
                _ => "DeveloperBoard24"
            },
            T[$"Game.{item.Kind}.Title"],
            T["Game.State." + item.State],
            Write(item.Text),
            item.Advice is null ? string.Empty : Write(item.Advice),
            item.Link is null ? string.Empty : T[item.Link.TextKey],
            Command(() => OpenAsync(item.Link)))));
        Raise(nameof(Summary));
    }
}

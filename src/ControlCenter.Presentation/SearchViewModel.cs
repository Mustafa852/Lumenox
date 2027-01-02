using ControlCenter.Core;
using ControlCenter.Core.Localization;
using ControlCenter.Core.SystemTools;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.Presentation;

/// <param name="Place">The page it is on.</param>
public sealed record SearchItem(string Icon, string Title, string Place, string Body, Func<Task> Open);

/// <summary>Finds every page, setting and tool by name. Opens with Ctrl+K.</summary>
public sealed class SearchViewModel : ObservableObject
{
    private const int MaximumResults = 9;
    private readonly Shell _shell;
    private IReadOnlyList<SearchItem> _all = [];
    private string _typed = string.Empty;
    private SearchItem? _selected;
    private bool _isOpen;

    public SearchViewModel(Shell shell)
    {
        _shell = shell;
        OpenCommand = new RelayCommand(Open);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        RunCommand = new AsyncCommand(async parameter =>
        {
            if ((parameter as SearchItem ?? Selected) is { } item)
            {
                IsOpen = false;
                await item.Open();
            }
        }, shell.Toasts.Error);
    }

    private Localizer T => _shell.Services.Text;

    public RelayCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    /// <summary>Takes a result, or uses the one that is marked.</summary>
    public AsyncCommand RunCommand { get; }

    public IReadOnlyList<SearchItem> Results { get; private set; } = [];

    public bool NoMatch => Results.Count == 0;

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public string Typed
    {
        get => _typed;
        set
        {
            if (Set(ref _typed, value ?? string.Empty))
            {
                Find();
            }
        }
    }

    public SearchItem? Selected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    /// <summary>Moves the mark up or down and stops at the ends.</summary>
    public void Move(int steps)
    {
        if (Results.Count > 0)
        {
            var at = Selected is null ? -1 : Results.ToList().IndexOf(Selected);
            Selected = Results[Math.Clamp(at + steps, 0, Results.Count - 1)];
        }
    }

    private void Open()
    {
        if (_shell.Dialog.IsOpen || _shell.Welcome.IsOpen || _shell.Feedback.IsOpen)
        {
            return;
        }

        // Built each time: the language may have changed, and not every setting exists on every Windows.
        _all = Build().ToArray();
        _typed = string.Empty;
        Raise(nameof(Typed));
        Find();
        IsOpen = true;
    }

    private void Find()
    {
        Results = (Typed.Trim().Length == 0
            ? _all.Take(MaximumResults)
            : _all.Select((item, index) => (item, index, score: SearchText.Score(Typed, item.Title, item.Body + " " + item.Place)))
                .Where(entry => entry.score > 0)
                .OrderByDescending(entry => entry.score).ThenBy(entry => entry.index)
                .Take(MaximumResults).Select(entry => entry.item)).ToArray();
        Selected = Results.FirstOrDefault();
        Raise(nameof(Results));
        Raise(nameof(NoMatch));
    }

    private IEnumerable<SearchItem> Build()
    {
        foreach (var page in _shell.Pages.Append(_shell.Settings))
        {
            yield return new SearchItem(page.Icon, page.Title, T["Search.Page"], page.Subtitle, () => _shell.NavigateAsync(page));
        }

        yield return new SearchItem("PersonFeedback24", T["Feedback.Title"], T["Search.Page"], T["Feedback.Search"], () => _shell.Feedback.OpenCommand.ExecuteAsync());

        foreach (var section in _shell.Game.Sections)
        {
            yield return new SearchItem(section.Icon, section.Title, _shell.Game.Title, section.Hint, async () =>
            {
                await _shell.NavigateAsync(_shell.Game);
                await _shell.Game.SelectAsync(section);
            });
        }

        foreach (var topic in new[] { "AltTab", "Graphics" })
        {
            yield return new SearchItem(_shell.Game.Crashes.Icon, T[$"{topic}.Title"], _shell.Game.Title, T[$"{topic}.Body"], async () =>
            {
                await _shell.NavigateAsync(_shell.Game);
                await _shell.Game.SelectAsync(_shell.Game.Crashes);
            });
        }

        foreach (var tool in RepairTools.All)
        {
            yield return new SearchItem(tool.Icon, T[$"Repair.Tool.{tool.Id}.Title"], _shell.Repair.Title, T[$"Repair.Tool.{tool.Id}.When"], async () =>
            {
                await _shell.NavigateAsync(_shell.Repair);
                _shell.Repair.ShowAll();
                if (_shell.Repair.Groups.SelectMany(group => group.Tools).FirstOrDefault(item => item.Tool.Id == tool.Id) is { } found)
                {
                    found.IsOpen = true;
                    _shell.Point(found);
                }
            });
        }

        foreach (var name in new[] { "SpeedTest", "Dns.Title", "Programs" })
        {
            var body = T[name == "Dns.Title" ? "Network.Dns.Body" : name == "SpeedTest" ? "Network.SpeedBody" : "Network.ProgramsBody"];
            yield return new SearchItem(_shell.Network.Icon, T["Network." + name], _shell.Network.Title, body, async () =>
            {
                await _shell.NavigateAsync(_shell.Network);
                if (name == "Dns.Title")
                {
                    _shell.Network.ShowAll();
                }

                _shell.Point(name);
            });
        }

        foreach (var tweak in _shell.Services.Tweaks.Available)
        {
            yield return new SearchItem(tweak.Icon, T[$"Tweak.{tweak.Id}.Title"], _shell.Tweaks.Title, T[$"Tweak.{tweak.Id}.Body"], async () =>
            {
                _shell.Tweaks.Search = string.Empty;
                await _shell.NavigateAsync(_shell.Tweaks);
                if (tweak.IsExpert)
                {
                    _shell.Tweaks.ShowAll();
                }

                if (_shell.Tweaks.Sections.SelectMany(section => section.Items).FirstOrDefault(item => item.Definition.Id == tweak.Id) is { } found)
                {
                    _shell.Point(found);
                }
            });
        }

        foreach (var name in new[] { "View", "Theme", "Accent", "Animations", "Language", "StartWithWindows", "MinimizeToTray", "CloseToTray", "ConfirmChanges", "RestorePoint", "OnlineChecks", "UpdateMode", "NotifyCrashes" }
            .Concat(_shell.Statistics.IsOffered ? ["Statistics"] : []))
        {
            var body = name is "Theme" or "Accent" or "Language" or "UpdateMode" ? string.Empty : T[$"Settings.{name}Body"];
            yield return new SearchItem("Settings24", T["Settings." + name], _shell.Settings.Title, body, () => _shell.NavigateAsync(_shell.Settings));
        }
    }
}

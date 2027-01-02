using System.Collections.ObjectModel;
using System.Globalization;
using ControlCenter.Core;
using ControlCenter.Core.Computer;

namespace ControlCenter.Presentation.Pages;

/// <summary>One part of the computer. Long lists start folded.</summary>
public sealed class ComputerCardItem : ObservableObject
{
    private const int FoldedLines = 5;
    private readonly string _showLess;
    private readonly string _showAll;
    private bool _isOpen;

    public ComputerCardItem(PartCard card, string icon, string part, string state, string title, IReadOnlyList<string> lines,
        string note, string linkText, AsyncCommand linkCommand, string showAll, string showLess, bool isOpen)
    {
        Card = card;
        Icon = icon;
        Part = part;
        State = state;
        Title = title;
        Lines = lines;
        Note = note;
        LinkText = linkText;
        LinkCommand = linkCommand;
        _showAll = showAll;
        _showLess = showLess;
        _isOpen = isOpen;
        ToggleCommand = new RelayCommand(() =>
        {
            _isOpen = !_isOpen;
            RaiseAll();
        });
    }

    public PartCard Card { get; }

    public bool CanInstall => Card.CanInstall;

    public string Icon { get; }

    /// <summary>The kind of part. Empty when the title already says it.</summary>
    public string Part { get; }

    /// <summary>Written out, so the colour is never the only sign.</summary>
    public string State { get; }

    public string StateColor => Card.State switch
    {
        PartState.Problem => "Danger",
        PartState.UpdateAvailable or PartState.Attention => "Warning",
        PartState.UpToDate or PartState.Good => "Success",
        _ => "Muted"
    };

    public string Title { get; }

    public IReadOnlyList<string> Lines { get; }

    public IReadOnlyList<string> VisibleLines => _isOpen ? Lines : Lines.Take(FoldedLines).ToArray();

    public bool CanFold => Lines.Count > FoldedLines;

    public bool IsOpen => _isOpen;

    public string FoldText => _isOpen ? _showLess : _showAll;

    public string Note { get; }

    public string LinkText { get; }

    public AsyncCommand LinkCommand { get; }

    public RelayCommand ToggleCommand { get; }
}

/// <summary>What is in this computer, what has a newer version and what does not work.</summary>
public sealed class ComputerViewModel : PageViewModel
{
    private static readonly TimeSpan FactsLifetime = TimeSpan.FromMinutes(5);
    private ComputerFacts? _facts;
    private DateTimeOffset _readAt;
    private bool _isReading;
    private bool _isChecking;

    public ComputerViewModel(Shell shell) : base(shell, "Computer", "DesktopCheckmark24")
    {
        AllowCommand = Command(AllowAsync);
        CheckCommand = Command(CheckAsync);
        Updates = new SoftwareUpdatesViewModel(shell);
    }

    public SoftwareUpdatesViewModel Updates { get; }

    public AsyncCommand AllowCommand { get; }

    public AsyncCommand CheckCommand { get; }

    public ObservableCollection<ComputerCardItem> Left { get; } = new();

    public ObservableCollection<ComputerCardItem> Right { get; } = new();

    /// <summary>All cards, the ones that need the user first.</summary>
    public IEnumerable<ComputerCardItem> Items =>
        Enumerable.Range(0, Left.Count + Right.Count).Select(index => index % 2 == 0 ? Left[index / 2] : Right[index / 2]);

    private bool IsAllowed => Services.Settings.Current.AllowOnlineChecks;

    public bool NeedsConsent => !IsAllowed;

    public bool CanCheck => IsAllowed;

    public bool IsReading
    {
        get => _isReading;
        private set => Set(ref _isReading, value);
    }

    public bool IsChecking
    {
        get => _isChecking;
        private set
        {
            if (Set(ref _isChecking, value))
            {
                Raise(nameof(StatusText));
            }
        }
    }

    public string StatusText => IsChecking ? T["Computer.Checking"]
        : !IsAllowed ? T["Computer.Hint"]
        : Services.Online.Answers.CheckedAt is { } time
            ? T.Format(Services.Online.Answers.IsComplete ? "Computer.LastCheck" : "Computer.LastCheckPartly", time.ToLocalTime().ToString("d MMMM HH:mm", Culture))
            : T["Computer.NeverChecked"];

    public override async Task ActivateAsync()
    {
        Raise(nameof(NeedsConsent));
        Raise(nameof(CanCheck));
        if (NeedsReading)
        {
            await ReadAsync();
        }
        else
        {
            Build();
        }

        if (IsAllowed && Services.Online.IsDue(DateTimeOffset.Now, _facts))
        {
            // Runs on while the page can already be used.
            CheckCommand.Execute(null);
        }
    }

    /// <summary>The list of updates asked the sources again.</summary>
    internal void OnUpdatesChecked() => Build();

    public override void OnLanguageChanged()
    {
        Updates.OnLanguageChanged();
        Build();
        base.OnLanguageChanged();
    }

    private bool NeedsReading => _facts is null || DateTimeOffset.Now - _readAt > FactsLifetime;

    /// <summary>What was read last. Null before the first time.</summary>
    public ComputerFacts? KnownFacts => _facts;

    /// <summary>For other pages that need the same facts, so they are not read twice.</summary>
    public async Task<ComputerFacts> GetFactsAsync(bool readAgain)
    {
        if (readAgain || NeedsReading)
        {
            await ReadAsync();
        }

        return _facts!;
    }

    private async Task AllowAsync()
    {
        Services.Settings.Current.AllowOnlineChecks = true;
        Services.Settings.Save();
        Raise(nameof(NeedsConsent));
        Raise(nameof(CanCheck));
        await CheckCommand.ExecuteAsync();
    }

    private async Task CheckAsync()
    {
        if (!IsAllowed)
        {
            return;
        }

        if (Updates.IsRunning)
        {
            // winget and Windows Update are at work; the list is read again when they are done.
            return;
        }

        IsChecking = true;
        try
        {
            // A driver may have been installed since the page was opened.
            await ReadAsync();
            await Services.Online.CheckAsync(_facts!);
        }
        finally
        {
            IsChecking = false;
            Build();
        }
    }

    private async Task ReadAsync()
    {
        IsReading = _facts is null;
        try
        {
            _facts = await Services.Computer.ReadAsync();
            _readAt = DateTimeOffset.Now;
        }
        finally
        {
            IsReading = false;
        }

        Build();
    }

    private void Build()
    {
        if (_facts is null)
        {
            return;
        }

        var open = Items.Where(item => item.IsOpen).Select(item => item.Card.Part).ToHashSet();
        var items = ComputerReport.Build(_facts, IsAllowed ? Services.Online.Answers : null)
            .Select(card => Create(card, open.Contains(card.Part))).ToArray();
        Replace(Left, items.Where((_, index) => index % 2 == 0));
        Replace(Right, items.Where((_, index) => index % 2 == 1));
        Raise(nameof(StatusText));
    }

    private ComputerCardItem Create(PartCard card, bool isOpen)
    {
        var part = T["Computer.Part." + card.Part];
        var title = Write(card.Title);
        return new ComputerCardItem(
            card,
            card.Part switch
            {
                ComputerPart.Graphics => "VideoClip24",
                ComputerPart.Chipset => "DeveloperBoard24",
                ComputerPart.Bios => "Settings24",
                ComputerPart.Processor => "TopSpeed24",
                ComputerPart.Memory => "Ram20",
                ComputerPart.Disks => "HardDrive20",
                ComputerPart.Drivers => "Router24",
                ComputerPart.Security => "ShieldCheckmark24",
                ComputerPart.Devices => "UsbPlug24",
                _ => "AppsList24"
            },
            part == title ? string.Empty : part,
            T["Computer.State." + card.State],
            title,
            card.Lines.Select(Write).ToArray(),
            card.Note is null ? string.Empty : Write(card.Note),
            card.Link is null ? string.Empty : T[card.Link.TextKey],
            Command(() => OpenAsync(card.Link)),
            T.Format("Computer.ShowAll", card.Lines.Count),
            T["Computer.ShowLess"],
            isOpen);
    }
}

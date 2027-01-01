using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Models;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.Presentation;

public enum WelcomeStep
{
    Look,
    Scan,
    Findings
}

public enum CheckState
{
    Running,
    Done,
    Failed
}

/// <summary>One line of the scan. The state is written out, so the colour is never the only sign.</summary>
public sealed record CheckLine(string Key, string Title, string Body, CheckState State, string StateText)
{
    public bool IsRunning => State == CheckState.Running;

    public string StateColor => State switch
    {
        CheckState.Done => "Success",
        CheckState.Failed => "Warning",
        _ => "Muted"
    };
}

public sealed record WelcomeFinding(
    Finding Source, string Icon, string Title, string Text, string Advice, string LinkText, AsyncCommand LinkCommand);

/// <summary>
/// The first start in three steps: language and look, a local scan, and the most important things it found.
/// It changes nothing in Windows and asks nothing online.
/// </summary>
public sealed class WelcomeViewModel : PageViewModel
{
    private static readonly string[] CheckKeys = ["Computer", "Displays", "Startup"];
    private readonly CheckState[] _states = new CheckState[CheckKeys.Length];
    private FirstLookResult? _result;
    private WelcomeStep _step;
    private bool _isOpen;
    private bool _isScanning;

    public WelcomeViewModel(Shell shell) : base(shell, "Welcome", "Sparkle24")
    {
        NextCommand = Command(NextAsync);
        BackCommand = new RelayCommand(() => Step--);
        SkipCommand = new RelayCommand(Finish);
    }

    public SettingsViewModel Settings => Shell.Settings;

    public AsyncCommand NextCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand SkipCommand { get; }

    public ObservableCollection<CheckLine> Checks { get; } = new();

    public ObservableCollection<WelcomeFinding> Findings { get; } = new();

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public WelcomeStep Step
    {
        get => _step;
        private set
        {
            if (Set(ref _step, value))
            {
                RaiseStep();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            if (Set(ref _isScanning, value))
            {
                RaiseStep();
            }
        }
    }

    public bool IsLook => Step == WelcomeStep.Look;

    public bool IsScan => Step == WelcomeStep.Scan;

    public bool IsFindings => Step == WelcomeStep.Findings;

    public bool IsPastLook => Step > WelcomeStep.Look;

    public bool CanGoBack => IsPastLook && !IsScanning;

    public bool CanSkip => !IsFindings;

    public string StepText => T.Format("Welcome.Step", (int)Step + 1, Enum.GetValues<WelcomeStep>().Length);

    public string StepTitle => Step == WelcomeStep.Findings && _result is { } result
        ? result.Findings.Count > 0 ? T["Welcome.Findings.Title"]
            : T[result.Unread > 0 ? "Welcome.Findings.NoneKnown" : "Welcome.Findings.None"]
        : T[IsLook ? "Welcome.Look.Title" : IsScanning || _result is null ? "Welcome.Scan.Title" : "Welcome.Scan.Finished"];

    public string StepBody => T[$"Welcome.{Step}.Body"];

    public string NextText => T[$"Welcome.{Step}.Next"];

    /// <summary>What the list leaves out: further findings and checks without an answer.</summary>
    public string MoreText => _result is not { } result ? string.Empty : string.Join(" ", new[]
    {
        result.Findings.Count > FirstLook.Shown ? T.Format("Welcome.More", result.Findings.Count - FirstLook.Shown) : string.Empty,
        result.Unread > 0 ? T.Format("Welcome.Unread", result.Unread) : string.Empty
    }.Where(text => text.Length > 0));

    /// <summary>Opens the welcome for somebody who has not been through it yet.</summary>
    public void OpenOnFirstStart()
    {
        if (Services.Settings.Current.WelcomeDone != true)
        {
            Open();
        }
    }

    public void Open()
    {
        _result = null;
        Findings.Clear();
        Step = WelcomeStep.Look;
        IsOpen = true;
    }

    public override void OnLanguageChanged()
    {
        Build();
        base.OnLanguageChanged();
    }

    private async Task NextAsync()
    {
        switch (Step)
        {
            case WelcomeStep.Look:
                Step = WelcomeStep.Scan;
                if (_result is null)
                {
                    await ScanAsync();
                }

                break;
            case WelcomeStep.Scan:
                Step = WelcomeStep.Findings;
                break;
            default:
                Finish();
                break;
        }
    }

    private void Finish()
    {
        Services.Settings.Current.WelcomeDone = true;
        Services.Settings.Save();
        IsOpen = false;
    }

    private async Task ScanAsync()
    {
        Array.Fill(_states, CheckState.Running);
        IsScanning = true;
        Build();
        try
        {
            var facts = CheckAsync<ComputerFacts?>(0, async () => await Shell.Computer.GetFactsAsync(true));
            var displays = CheckAsync<IReadOnlyList<DisplayDescriptor>?>(1, async () => await Services.Displays.DiscoverAsync());
            var startup = CheckAsync<int?>(2, () => Task.Run<int?>(() => Services.Startup.List().Count(entry => entry.Enabled)));
            await Task.WhenAll(facts, displays, startup);
            var bottlenecks = BottleneckScan.Run(await facts ?? new ComputerFacts(), await displays ?? [], Services.Scheduling);
            _result = FirstLook.Build(await facts, bottlenecks, await startup);
        }
        finally
        {
            IsScanning = false;
        }

        Build();
        RaiseStep();
    }

    /// <summary>One check that fails is shown as unread; the others still count.</summary>
    private async Task<TResult?> CheckAsync<TResult>(int index, Func<Task<TResult?>> read)
    {
        TResult? result = default;
        try
        {
            result = await read();
        }
        catch (Exception)
        {
            // Said on the line itself and in the result.
        }

        _states[index] = result is null ? CheckState.Failed : CheckState.Done;
        Checks[index] = Line(index);
        return result;
    }

    private CheckLine Line(int index)
    {
        var key = CheckKeys[index];
        return new CheckLine(key, T[$"Welcome.Check.{key}.Title"], T[$"Welcome.Check.{key}.Body"], _states[index],
            T["Welcome.Check." + _states[index]]);
    }

    private void Build()
    {
        Replace(Checks, Enumerable.Range(0, CheckKeys.Length).Select(Line));
        if (_result is null)
        {
            return;
        }

        Replace(Findings, _result.Findings.Take(FirstLook.Shown).Select(finding => new WelcomeFinding(
            finding,
            finding.Kind switch
            {
                FindingKind.DiskHealth or FindingKind.DiskSpace or FindingKind.WindowsDisk => "HardDrive20",
                FindingKind.MemorySpeed or FindingKind.MemoryModules => "Ram20",
                FindingKind.RefreshRate => "Desktop24",
                FindingKind.CoreLimit => "TopSpeed24",
                FindingKind.Devices => "UsbPlug24",
                FindingKind.Security => "ShieldCheckmark24",
                _ => "Rocket24"
            },
            Write(finding.Title),
            string.Join(Environment.NewLine, finding.Lines.Take(2).Select(Write)),
            finding.Advice is null ? string.Empty : Write(finding.Advice),
            T[finding.Link.TextKey],
            Command(async () =>
            {
                Finish();
                await OpenAsync(finding.Link);
            }))));
    }

    private void RaiseStep()
    {
        foreach (var name in new[]
        {
            nameof(IsLook), nameof(IsScan), nameof(IsFindings), nameof(IsPastLook), nameof(CanGoBack), nameof(CanSkip),
            nameof(StepText), nameof(StepTitle), nameof(StepBody), nameof(NextText), nameof(MoreText)
        })
        {
            Raise(name);
        }
    }
}

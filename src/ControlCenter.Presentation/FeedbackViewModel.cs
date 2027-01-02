using System.Runtime.InteropServices;
using System.Text;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Feedback;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Updates;

namespace ControlCenter.Presentation;

/// <summary>
/// "Fikrini söyle": a bug, a wish or an opinion. Shows exactly what would be handed over, and hands it over only by
/// opening the filled-in page on GitHub or by copying it. Lumenox itself sends nothing.
/// </summary>
public sealed class FeedbackViewModel : ObservableObject
{
    private readonly Shell _shell;
    private FeedbackKind _kind;
    private string _message = string.Empty;
    private string _computer = string.Empty;
    private string _crashes = string.Empty;
    private bool _addComputer = true;
    private bool _addCrashes;
    private bool _isReading;
    private bool _isOpen;

    public FeedbackViewModel(Shell shell)
    {
        _shell = shell;
        OpenCommand = new AsyncCommand(_ => OpenAsync(), shell.Toasts.Error);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        SendCommand = new RelayCommand(Send);
        CopyCommand = new RelayCommand(() => Copy("Feedback.Copied"));
    }

    private Localizer T => _shell.Services.Text;

    public AsyncCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    /// <summary>Opens the page on GitHub, where the user sees everything again and decides.</summary>
    public RelayCommand SendCommand { get; }

    public RelayCommand CopyCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public bool IsBug
    {
        get => _kind == FeedbackKind.Bug;
        set => Choose(FeedbackKind.Bug, value);
    }

    public bool IsIdea
    {
        get => _kind == FeedbackKind.Idea;
        set => Choose(FeedbackKind.Idea, value);
    }

    public bool IsOpinion
    {
        get => _kind == FeedbackKind.Opinion;
        set => Choose(FeedbackKind.Opinion, value);
    }

    public string Question => T[$"Feedback.{_kind}.Question"];

    public string Message
    {
        get => _message;
        set
        {
            if (Set(ref _message, value ?? string.Empty))
            {
                RaiseText();
            }
        }
    }

    public bool AddComputer
    {
        get => _addComputer;
        set
        {
            if (Set(ref _addComputer, value))
            {
                RaiseText();
            }
        }
    }

    public bool AddCrashes
    {
        get => _addCrashes;
        set
        {
            if (Set(ref _addCrashes, value))
            {
                RaiseText();
                if (value && _crashes.Length == 0)
                {
                    _ = ReadCrashesAsync();
                }
            }
        }
    }

    /// <summary>The crash records are still being read, so the text below is not complete yet.</summary>
    public bool IsReading
    {
        get => _isReading;
        private set
        {
            if (Set(ref _isReading, value))
            {
                RaiseText();
            }
        }
    }

    public bool CanSend => Message.Trim().Length > 0 && !IsReading;

    /// <summary>Word for word what leaves this computer if the user goes on.</summary>
    public string Preview
    {
        get
        {
            var text = new StringBuilder(Message.Trim());
            foreach (var part in new[] { AddComputer ? _computer : string.Empty, AddCrashes ? _crashes : string.Empty }.Where(part => part.Length > 0))
            {
                text.AppendLine().AppendLine().Append(part.Trim());
            }

            return PrivateText.WithoutNames(text.ToString().Trim(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        }
    }

    public void OnLanguageChanged()
    {
        (_computer, _crashes) = (string.Empty, string.Empty);
        Raise(nameof(Question));
    }

    private async Task OpenAsync()
    {
        if (_shell.Dialog.IsOpen || _shell.Welcome.IsOpen)
        {
            return;
        }

        // What was written stays until it has been handed over, but nobody adds a crash report without noticing.
        _crashes = string.Empty;
        AddCrashes = false;
        IsOpen = true;
        _computer = Describe(await _shell.Computer.GetFactsAsync(false));
        RaiseText();
    }

    private string Describe(ComputerFacts facts)
    {
        var lines = new List<string>
        {
            $"Lumenox {VersionNumbers.Display(_shell.Services.Updates.CurrentVersion)}",
            _shell.Services.System.OperatingSystem,
            $"{T["System.Processor"]}: {facts.Processor?.Name ?? "—"}"
        };
        lines.AddRange((facts.Graphics ?? []).OrderByDescending(card => HardwareNames.GraphicsRank(card.Name))
            .Select(card => $"{T["System.Graphics"]}: {card.Name}, {card.DriverVersion}"));
        return string.Join(Environment.NewLine, lines);
    }

    private async Task ReadCrashesAsync()
    {
        IsReading = true;
        try
        {
            _crashes = await _shell.Game.Crashes.BuildReportAsync() ?? string.Empty;
            if (_crashes.Length == 0)
            {
                AddCrashes = false;
            }
        }
        catch (Exception exception)
        {
            AddCrashes = false;
            _shell.Toasts.Error(exception);
        }
        finally
        {
            IsReading = false;
        }
    }

    private void Send()
    {
        var (text, title) = (Preview, FeedbackText.Title(PrivateText.WithoutNames(Message, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))));
        var (address, mustPaste) = FeedbackText.For(_kind, title, text, T["Feedback.PasteHere"]);
        // Without the text the page would be useless, so it stays closed if copying did not work.
        if (mustPaste && !Copy("Feedback.Paste"))
        {
            return;
        }

        try
        {
            _shell.Services.Shell.Open(address);
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _shell.Toasts.Error(exception);
            return;
        }

        IsOpen = false;
        Message = string.Empty;
    }

    private bool Copy(string said)
    {
        try
        {
            _shell.Services.Shell.CopyText(Preview);
        }
        catch (ExternalException)
        {
            // Another program is using the clipboard right now.
            _shell.Toasts.Error(T["Feedback.CopyFailed"]);
            return false;
        }

        _shell.Toasts.Success(T[said]);
        return true;
    }

    private void Choose(FeedbackKind kind, bool chosen)
    {
        if (chosen && Set(ref _kind, kind, nameof(Question)))
        {
            Raise(nameof(IsBug));
            Raise(nameof(IsIdea));
            Raise(nameof(IsOpinion));
        }
    }

    private void RaiseText()
    {
        Raise(nameof(Preview));
        Raise(nameof(CanSend));
    }
}

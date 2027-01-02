using System.Runtime.InteropServices;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
using ControlCenter.Core.Feedback;
using ControlCenter.Core.Games;
using ControlCenter.Core.Localization;
using ControlCenter.Core.Updates;

namespace ControlCenter.Presentation;

/// <summary>
/// "Fikrini söyle": a bug, a wish or an opinion. Shows exactly what would be sent, and sends it to the developer only
/// when the user presses the button. Who wants to can open the filled-in page on GitHub or copy the text instead.
/// </summary>
public sealed class FeedbackViewModel : ObservableObject
{
    private readonly Shell _shell;
    private FeedbackKind _kind;
    private string _message = string.Empty;
    private string _contact = string.Empty;
    private string _computer = string.Empty;
    private string _crashes = string.Empty;
    private bool _addComputer = true;
    private bool _addCrashes;
    private bool _isReading;
    private bool _isSending;
    private bool _isOpen;

    public FeedbackViewModel(Shell shell)
    {
        _shell = shell;
        OpenCommand = new AsyncCommand(_ => OpenAsync(), shell.Toasts.Error);
        CloseCommand = new RelayCommand(() => IsOpen = false);
        SendCommand = new AsyncCommand(_ => SendAsync(), shell.Toasts.Error);
        GitHubCommand = new RelayCommand(OpenGitHub);
        CopyCommand = new RelayCommand(() => Copy("Feedback.Copied"));
    }

    private Localizer T => _shell.Services.Text;

    public AsyncCommand OpenCommand { get; }

    public RelayCommand CloseCommand { get; }

    /// <summary>Sends it to the developer. Needs no account.</summary>
    public AsyncCommand SendCommand { get; }

    /// <summary>Opens the page on GitHub, where the user sees everything again and decides.</summary>
    public RelayCommand GitHubCommand { get; }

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

    /// <summary>Where an answer may go. Left empty, nobody knows who wrote.</summary>
    public string Contact
    {
        get => _contact;
        set
        {
            if (Set(ref _contact, value ?? string.Empty))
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

    public bool IsSending
    {
        get => _isSending;
        private set
        {
            if (Set(ref _isSending, value))
            {
                Raise(nameof(CanSend));
                Raise(nameof(CanWrite));
            }
        }
    }

    /// <summary>False while sending: what was shown is what arrives.</summary>
    public bool CanWrite => !IsSending;

    public bool CanSend => Message.Trim().Length > 0 && !IsReading && !IsSending;

    /// <summary>Without a server GitHub and copying remain.</summary>
    public bool HasServer => _shell.Services.Feedback.Exists;

    /// <summary>Word for word what leaves this computer if the user goes on.</summary>
    public string Preview
    {
        get
        {
            var message = Read();
            var contact = message.Contact.Length > 0 ? $"{T["Feedback.Contact.Shown"]}: {message.Contact}" : string.Empty;
            return string.Join(Environment.NewLine + Environment.NewLine,
                new[] { message.Text, contact, message.Computer, message.Crashes }.Where(part => part.Length > 0));
        }
    }

    private FeedbackMessage Read() => new(
        _kind,
        Part(Message, FeedbackMessage.LongestText),
        Part(Contact, FeedbackMessage.LongestContact),
        AddComputer ? Part(_computer, FeedbackMessage.LongestComputer) : string.Empty,
        AddCrashes ? Part(_crashes, FeedbackMessage.LongestCrashes) : string.Empty);

    private static string Part(string text, int longest)
    {
        var part = PrivateText.WithoutNames(text.Trim(), Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return part.Length <= longest ? part : part[..(longest - 1)] + "…";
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

    private async Task SendAsync()
    {
        if (!CanSend)
        {
            return;
        }

        IsSending = true;
        try
        {
            if (await _shell.Services.Feedback.SendAsync(Read()) == FeedbackAnswer.TooMany)
            {
                _shell.Toasts.Error(T["Feedback.TooMany"]);
                return;
            }
        }
        catch (HttpRequestException)
        {
            // The window stays open with everything in it.
            _shell.Toasts.Error(T["Feedback.Failed"]);
            return;
        }
        finally
        {
            IsSending = false;
        }

        Done();
        _shell.Toasts.Success(T["Feedback.Sent"]);
    }

    private void Done()
    {
        IsOpen = false;
        (Message, Contact) = (string.Empty, string.Empty);
    }

    private void OpenGitHub()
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

        Done();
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

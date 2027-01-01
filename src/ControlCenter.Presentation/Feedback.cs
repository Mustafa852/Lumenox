using System.Collections.ObjectModel;
using System.Windows.Input;
using ControlCenter.Core;
using ControlCenter.Core.Localization;

namespace ControlCenter.Presentation;

/// <summary>The in-window confirmation dialog. Only one question is open at a time.</summary>
public sealed class DialogViewModel : ObservableObject
{
    private readonly Localizer _text;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private TaskCompletionSource<bool>? _answer;
    private bool _isOpen;
    private string _title = string.Empty;
    private string _message = string.Empty;
    private string _acceptText = string.Empty;
    private string _cancelText = string.Empty;
    private bool _isDanger;

    public DialogViewModel(Localizer text)
    {
        _text = text;
        AcceptCommand = new RelayCommand(() => _answer?.TrySetResult(true));
        CancelCommand = new RelayCommand(() => _answer?.TrySetResult(false));
    }

    public RelayCommand AcceptCommand { get; }

    public RelayCommand CancelCommand { get; }

    public bool IsOpen
    {
        get => _isOpen;
        private set => Set(ref _isOpen, value);
    }

    public string Title
    {
        get => _title;
        private set => Set(ref _title, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public string AcceptText
    {
        get => _acceptText;
        private set => Set(ref _acceptText, value);
    }

    public string CancelText
    {
        get => _cancelText;
        private set => Set(ref _cancelText, value);
    }

    public bool IsDanger
    {
        get => _isDanger;
        private set => Set(ref _isDanger, value);
    }

    /// <summary>
    /// Asks a yes/no question. With <paramref name="timeoutSeconds"/> the answer becomes "no" when the
    /// countdown ends, which protects against display changes that leave the screen unreadable.
    /// </summary>
    public async Task<bool> ConfirmAsync(
        string title,
        string message,
        string? acceptText = null,
        bool isDanger = false,
        int timeoutSeconds = 0,
        string? cancelText = null)
    {
        await _gate.WaitAsync();
        try
        {
            _answer = new TaskCompletionSource<bool>();
            Title = title;
            Message = message;
            AcceptText = acceptText ?? _text["Common.Continue"];
            var cancel = CancelText = cancelText ?? _text["Common.Cancel"];
            IsDanger = isDanger;
            IsOpen = true;

            for (var remaining = timeoutSeconds; remaining > 0 && !_answer.Task.IsCompleted; remaining--)
            {
                CancelText = $"{cancel} ({remaining})";
                await Task.WhenAny(_answer.Task, Task.Delay(1000));
            }

            if (timeoutSeconds > 0)
            {
                _answer.TrySetResult(false);
            }

            return await _answer.Task;
        }
        finally
        {
            IsOpen = false;
            _gate.Release();
        }
    }
}

public enum ToastKind
{
    Info,
    Success,
    Error
}

public sealed record Toast(string Message, ToastKind Kind, string? ActionText = null, ICommand? ActionCommand = null)
{
    public bool HasAction => ActionCommand is not null;

    public string Icon => Kind switch
    {
        ToastKind.Success => "CheckmarkCircle24",
        ToastKind.Error => "ErrorCircle24",
        _ => "Info24"
    };
}

public sealed class ToastViewModel
{
    public ObservableCollection<Toast> Items { get; } = new();

    public void Info(string message) => Show(new Toast(message, ToastKind.Info));

    public void Success(string message) => Show(new Toast(message, ToastKind.Success));

    /// <summary>Stays longer, because there is something to press.</summary>
    public void Success(string message, string actionText, AsyncCommand action)
    {
        Toast? toast = null;
        toast = new Toast(message, ToastKind.Success, actionText, new RelayCommand(() =>
        {
            Items.Remove(toast!);
            action.Execute(null);
        }));
        Show(toast);
    }

    public void Error(string message) => Show(new Toast(message, ToastKind.Error));

    public void Error(Exception exception) => Error(exception.Message);

    private async void Show(Toast toast)
    {
        Items.Add(toast);
        while (Items.Count > 4)
        {
            Items.RemoveAt(0);
        }

        // Resumes on the UI thread because it is started there.
        await Task.Delay(toast.HasAction ? 10000 : toast.Kind == ToastKind.Error ? 7000 : 4000);
        Items.Remove(toast);
    }
}

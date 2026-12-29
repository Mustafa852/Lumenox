using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.Localization;

namespace ControlCenter.Presentation;

public abstract class PageViewModel : ObservableObject
{
    protected PageViewModel(Shell shell, string key, string icon)
    {
        Shell = shell;
        Key = key;
        Icon = icon;
    }

    protected Shell Shell { get; }

    protected AppServices Services => Shell.Services;

    protected Localizer T => Services.Text;

    public string Key { get; }

    public string Icon { get; }

    public string Title => T["Nav." + Key];

    public string Subtitle => T["Subtitle." + Key];

    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>Called each time the page becomes visible.</summary>
    public virtual Task ActivateAsync() => Task.CompletedTask;

    /// <summary>Called every two seconds while the page is visible.</summary>
    public virtual Task TickAsync() => Task.CompletedTask;

    /// <summary>Rebuilds any text produced in code after the language changes.</summary>
    public virtual void OnLanguageChanged() => RaiseAll();

    protected AsyncCommand Command(Func<Task> execute) => new(execute, Shell.Toasts.Error);

    protected AsyncCommand Command(Func<object?, Task> execute) => new(execute, Shell.Toasts.Error);

    /// <summary>Asks before a system change unless the user turned confirmations off.</summary>
    protected async Task<bool> ConfirmChangeAsync(string message) =>
        !Services.Settings.Current.ConfirmChanges ||
        await Shell.Dialog.ConfirmAsync(T["Confirm.Title"], message);

    protected static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}

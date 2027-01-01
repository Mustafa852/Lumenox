using System.Collections.ObjectModel;
using System.Globalization;
using ControlCenter.Core;
using ControlCenter.Core.Computer;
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

    /// <summary>The large line above the page. Some pages say there what they found.</summary>
    public virtual string Heading => Title;

    public virtual string Lead => Subtitle;

    /// <summary>The one thing most people come to this page for, or null.</summary>
    public virtual string? MainText => null;

    public virtual AsyncCommand? MainCommand => null;

    public virtual bool CanRunMain => true;

    /// <summary>What the computer behind the page shows.</summary>
    public virtual StageScene Scene => StageScene.None;

    protected void RaiseHeader()
    {
        Raise(nameof(Heading));
        Raise(nameof(Lead));
        Raise(nameof(MainText));
        Raise(nameof(CanRunMain));
    }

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

    protected CultureInfo Culture => CultureInfo.GetCultureInfo(T.Language);

    /// <summary>Opens a web address, a Windows tool or another Lumenox page.</summary>
    protected async Task OpenAsync(PartLink? link)
    {
        const string page = "page:";
        if (link is null)
        {
            return;
        }

        if (link.Address.StartsWith(page, StringComparison.Ordinal))
        {
            await Shell.NavigateAsync(Shell.Pages.Single(item => item.Key == link.Address[page.Length..]));
        }
        else
        {
            Services.Shell.Open(link.Address);
        }
    }

    /// <summary>Puts a text and its values into words of the current language.</summary>
    protected string Write(Phrase phrase) => T.Format(phrase.Key, phrase.Arguments.Select(argument => argument switch
    {
        Phrase inner => Write(inner),
        DateOnly date => date.ToString("d MMMM yyyy", Culture),
        _ => argument
    }).ToArray()).TrimEnd(' ', '·');

    protected static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}

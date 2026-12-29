using System.Collections.ObjectModel;
using ControlCenter.Core;
using ControlCenter.Core.SystemTools;

namespace ControlCenter.Presentation.Pages;

public sealed class StartupItem : ObservableObject
{
    private readonly Action<StartupItem, bool> _change;
    private bool _isEnabled;

    public StartupItem(StartupEntry entry, Action<StartupItem, bool> change)
    {
        Entry = entry;
        _isEnabled = entry.Enabled;
        _change = change;
    }

    public StartupEntry Entry { get; }
    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public required string Source { get; init; }
    public required bool CanChange { get; init; }

    public bool IsEnabled
    {
        get => _isEnabled;
        set
        {
            if (Set(ref _isEnabled, value))
            {
                _change(this, value);
            }
        }
    }

    public void Revert()
    {
        _isEnabled = !_isEnabled;
        Raise(nameof(IsEnabled));
    }
}

public sealed class StartupViewModel : PageViewModel
{
    public StartupViewModel(Shell shell) : base(shell, "Startup", "Rocket24")
    {
        RefreshCommand = Command(LoadAsync);
    }

    public AsyncCommand RefreshCommand { get; }

    public ObservableCollection<StartupItem> Items { get; } = new();

    public string Summary { get; private set; } = string.Empty;

    public bool NeedsAdministrator => !Services.Shell.IsAdministrator && Items.Any(item => !item.CanChange);

    public override Task ActivateAsync() => LoadAsync();

    public override void OnLanguageChanged()
    {
        base.OnLanguageChanged();
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        var entries = await Task.Run(Services.Startup.List);
        Replace(Items, entries.Select(entry => new StartupItem(entry, Change)
        {
            Source = T["Startup.Source." + entry.Source],
            CanChange = !entry.IsMachineWide || Services.Shell.IsAdministrator
        }));
        UpdateSummary();
        Raise(nameof(NeedsAdministrator));
    }

    private void Change(StartupItem item, bool enabled)
    {
        try
        {
            Services.Startup.SetEnabled(item.Entry, enabled);
            UpdateSummary();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            item.Revert();
            Shell.Toasts.Error(exception);
        }
    }

    private void UpdateSummary()
    {
        Summary = T.Format("Startup.Summary", Items.Count(item => item.IsEnabled), Items.Count);
        Raise(nameof(Summary));
    }
}

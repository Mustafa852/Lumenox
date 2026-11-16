using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.IO;
using ControlCenter.App.Services;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using WpfMessageBox = System.Windows.MessageBox;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;

namespace ControlCenter.App.Views.Pages;

public partial class CustomizationPage : UserControl
{
    private readonly IWindowsTweakService _tweaks;
    private bool _busy;

    public CustomizationPage(IWindowsTweakService tweaks)
    {
        _tweaks = tweaks;
        InitializeComponent();
        BuildCards();
        Loaded += (_, _) => RefreshBackupStatus();
    }

    private void BuildCards()
    {
        TweakCards.Children.Clear();
        AddCard("Customization.Acrylic.Title", "Customization.Acrylic.Body", WindowsTweakService.AcrylicId,
            new ActionButton("Customization.Acrylic.Button", "Customization.Acrylic.Confirm", WindowsTweakService.AcrylicId,
                () => _tweaks.ApplyTaskbarAcrylicAsync(), IsEnabled: _tweaks.IsAcrylicSupported));
        AddCard("Customization.Search.Title", "Customization.Search.Body", WindowsTweakService.SearchId,
            new ActionButton("Customization.Search.Button", "Customization.Search.Confirm", WindowsTweakService.SearchId, () => _tweaks.HideTaskbarSearchAsync()));
        AddCard("Customization.ContextMenu.Title", "Customization.ContextMenu.Body", WindowsTweakService.ContextMenuId,
            new ActionButton("Customization.ContextMenu.Button", "Customization.ContextMenu.Confirm", WindowsTweakService.ContextMenuId, () => _tweaks.ApplyClassicContextMenuAsync()));
        AddCard("Customization.Explorer.Title", "Customization.Explorer.Body", WindowsTweakService.ExplorerId,
            new ActionButton("Customization.Explorer.Button", "Customization.Explorer.Confirm", WindowsTweakService.ExplorerId, () => _tweaks.ShowExplorerExtensionsAndHiddenFilesAsync()));
        AddCard("Customization.GameMode.Title", "Customization.GameMode.Body", WindowsTweakService.GameModeId,
            new ActionButton("Customization.GameMode.Button", "Customization.GameMode.Confirm", WindowsTweakService.GameModeId, () => _tweaks.EnableGameModeAsync()),
            new ActionButton("Customization.Power.High.Button", "Customization.Power.High.Confirm", WindowsTweakService.PowerPlanId,
                () => _tweaks.ActivatePowerPlanAsync(PowerPlanChoice.HighPerformance)),
            new ActionButton("Customization.Power.Ultimate.Button", "Customization.Power.Ultimate.Confirm", WindowsTweakService.PowerPlanId,
                () => _tweaks.ActivatePowerPlanAsync(PowerPlanChoice.UltimatePerformance)));
    }

    private void AddCard(string titleKey, string bodyKey, string backupId, params ActionButton[] actions)
    {
        var card = new Border
        {
            Style = (Style)FindResource("CardBorder"),
            Margin = new Thickness(0, 0, 0, 12)
        };
        var content = new StackPanel();
        card.Child = content;
        content.Children.Add(CreateText(GetText(titleKey), 16, true));
        content.Children.Add(CreateText(GetText(bodyKey), 12));

        var status = CreateText(string.Empty, 11);
        status.Tag = backupId;
        status.Name = "BackupStatus";
        content.Children.Add(status);

        var buttons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var action in actions)
        {
            var button = new Button
            {
                Content = GetText(action.ButtonKey),
                Tag = action,
                IsEnabled = action.IsEnabled,
                Margin = new Thickness(0, 0, 8, 6),
                Padding = new Thickness(14, 5, 14, 5)
            };
            button.Click += Action_Click;
            buttons.Children.Add(button);
        }

        content.Children.Add(buttons);
        TweakCards.Children.Add(card);
    }

    private async void Action_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button { Tag: ActionButton action })
        {
            return;
        }

        if (!action.IsEnabled)
        {
            StatusText.Text = GetText("Customization.Acrylic.Unsupported");
            return;
        }

        if (WpfMessageBox.Show(
                GetText(action.ConfirmKey),
                GetText("Customization.Confirm.Title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        await RunActionAsync(action.Action);
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !HasAnyBackup())
        {
            return;
        }

        if (WpfMessageBox.Show(
                GetText("Customization.Restore.Confirm"),
                GetText("Customization.Restore.Title"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        await RunActionAsync(() => _tweaks.RestoreAllAsync());
    }

    private async Task RunActionAsync(Func<Task> action)
    {
        _busy = true;
        SetActionButtonsEnabled(false);
        StatusText.Text = GetText("Customization.Status.Working");
        try
        {
            await action();
            StatusText.Text = GetText("Customization.Status.Success");
            RefreshBackupStatus();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or UnauthorizedAccessException or IOException or System.ComponentModel.Win32Exception or TimeoutException or System.Security.SecurityException)
        {
            StatusText.Text = string.Format(GetText("Customization.Status.Error"), exception.Message);
        }
        finally
        {
            _busy = false;
            SetActionButtonsEnabled(true);
        }
    }

    private void RefreshBackupStatus()
    {
        RestoreButton.IsEnabled = HasAnyBackup();
        foreach (var child in TweakCards.Children.OfType<Border>())
        {
            if (child.Child is not StackPanel panel)
            {
                continue;
            }

            var status = panel.Children.OfType<TextBlock>().FirstOrDefault(text => text.Name == "BackupStatus");
            if (status?.Tag is string tweakId)
            {
                status.Text = _tweaks.HasBackup(tweakId)
                    ? GetText("Customization.Backup.Saved")
                    : GetText("Customization.Backup.None");
            }
        }
    }

    private bool HasAnyBackup() => new[]
    {
        WindowsTweakService.AcrylicId,
        WindowsTweakService.SearchId,
        WindowsTweakService.ContextMenuId,
        WindowsTweakService.ExplorerId,
        WindowsTweakService.GameModeId,
        WindowsTweakService.PowerPlanId
    }.Any(_tweaks.HasBackup);

    private void SetActionButtonsEnabled(bool enabled)
    {
        foreach (var button in TweakCards.Children.OfType<Border>()
                     .SelectMany(border => border.Child is StackPanel panel ? panel.Children.OfType<WrapPanel>() : Enumerable.Empty<WrapPanel>())
                     .SelectMany(panel => panel.Children.OfType<Button>()))
        {
            if (button.Tag is ActionButton action)
            {
                button.IsEnabled = enabled && action.IsEnabled;
            }
        }

        RestoreButton.IsEnabled = enabled && HasAnyBackup();
    }

    private TextBlock CreateText(string text, double size, bool semibold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = (Brush)FindResource("App.Foreground"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 3)
    };

    private string GetText(string key) => Application.Current.TryFindResource(key) as string ?? key;

    private sealed record ActionButton(string ButtonKey, string ConfirmKey, string BackupId, Func<Task> Action, bool IsEnabled = true);
}

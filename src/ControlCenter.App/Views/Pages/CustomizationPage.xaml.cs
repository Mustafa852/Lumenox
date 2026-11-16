using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ControlCenter.App.Services;
using Wpf.Ui.Controls;
using Application = System.Windows.Application;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;
using Brush = System.Windows.Media.Brush;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using UserControl = System.Windows.Controls.UserControl;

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
        Loaded += async (_, _) => await RefreshBackupStatusAsync();
    }

    private void BuildCards()
    {
        TweakCards.Children.Clear();
        AddCard("Customization.Acrylic.Title", "Customization.Acrylic.Body", WindowsTweakService.AcrylicId, "Color24",
            new ActionButton("Customization.Acrylic.Button", "Customization.Acrylic.Confirm", WindowsTweakService.AcrylicId,
                () => _tweaks.ApplyTaskbarAcrylicAsync(),
                IsEnabled: _tweaks.IsAcrylicSupported,
                AlternateButtonKey: "Customization.Acrylic.Restore.Button",
                AlternateConfirmKey: "Customization.Acrylic.Restore.Confirm"));
        AddCard("Customization.Search.Title", "Customization.Search.Body", WindowsTweakService.SearchId, "Search24",
            new ActionButton("Customization.Search.Button", "Customization.Search.Confirm", WindowsTweakService.SearchId, () => _tweaks.HideTaskbarSearchAsync()));
        AddCard("Customization.ContextMenu.Title", "Customization.ContextMenu.Body", WindowsTweakService.ContextMenuId, "AppsListDetail24",
            new ActionButton("Customization.ContextMenu.Button", "Customization.ContextMenu.Confirm", WindowsTweakService.ContextMenuId, () => _tweaks.ApplyClassicContextMenuAsync()));
        AddCard("Customization.Explorer.Title", "Customization.Explorer.Body", WindowsTweakService.ExplorerId, "Folder24",
            new ActionButton("Customization.Explorer.Button", "Customization.Explorer.Confirm", WindowsTweakService.ExplorerId, () => _tweaks.ShowExplorerExtensionsAndHiddenFilesAsync()));
        AddCard("Customization.GameMode.Title", "Customization.GameMode.Body", WindowsTweakService.GameModeId, "Games24",
            new ActionButton("Customization.GameMode.Button", "Customization.GameMode.Confirm", WindowsTweakService.GameModeId, () => _tweaks.EnableGameModeAsync()),
            new ActionButton("Customization.Power.High.Button", "Customization.Power.High.Confirm", WindowsTweakService.PowerPlanId,
                () => _tweaks.ActivatePowerPlanAsync(PowerPlanChoice.HighPerformance)),
            new ActionButton("Customization.Power.Ultimate.Button", "Customization.Power.Ultimate.Confirm", WindowsTweakService.PowerPlanId,
                () => _tweaks.ActivatePowerPlanAsync(PowerPlanChoice.UltimatePerformance)));
    }

    private void AddCard(string titleKey, string bodyKey, string tweakId, string iconName, params ActionButton[] actions)
    {
        var card = new Border
        {
            Style = (Style)FindResource("CardBorder"),
            Margin = new Thickness(6),
            MinHeight = 208
        };
        var content = new StackPanel();
        card.Child = content;

        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new Border
        {
            Width = 38,
            Height = 38,
            CornerRadius = new CornerRadius(12),
            Background = (Brush)FindResource("App.AccentGlow"),
            Child = new SymbolIcon
            {
                Symbol = Enum.Parse<SymbolRegular>(iconName),
                Width = 20,
                Height = 20,
                Foreground = (Brush)FindResource("App.Accent"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            },
            Margin = new Thickness(0, 0, 11, 0)
        });

        var title = CreateText(GetText(titleKey), 15, true);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.Margin = new Thickness(0, 0, 10, 0);
        Grid.SetColumn(title, 1);
        header.Children.Add(title);

        var stateBadge = CreateBadge(tweakId);
        Grid.SetColumn(stateBadge, 2);
        header.Children.Add(stateBadge);
        content.Children.Add(header);

        content.Children.Add(CreateText(GetText(bodyKey), 12));
        var backupStatus = CreateText(string.Empty, 10);
        backupStatus.Tag = tweakId;
        backupStatus.Name = "BackupStatus";
        backupStatus.Margin = new Thickness(0, 8, 0, 0);
        content.Children.Add(backupStatus);

        var buttons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        foreach (var action in actions)
        {
            var button = new Button
            {
                Content = GetText(action.ButtonKey),
                Tag = action,
                Style = (Style)FindResource("AccentButton"),
                IsEnabled = action.IsEnabled,
                Margin = new Thickness(0, 0, 8, 6),
                Padding = new Thickness(12, 6, 12, 6)
            };
            button.Click += Action_Click;
            buttons.Children.Add(button);
        }

        content.Children.Add(buttons);
        TweakCards.Children.Add(card);
    }

    private Border CreateBadge(string tweakId)
    {
        var text = new TextBlock
        {
            Text = GetText("Customization.State.Inactive"),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("App.SecondaryForeground")
        };
        return new Border
        {
            Name = "StateBadge",
            Tag = tweakId,
            Background = (Brush)FindResource("App.CardHover"),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(9, 5, 9, 5),
            VerticalAlignment = VerticalAlignment.Top,
            Child = text
        };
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

        WindowsOptimizationStatus optimizationStatus;
        try
        {
            optimizationStatus = await _tweaks.GetOptimizationStatusAsync();
        }
        catch
        {
            optimizationStatus = new WindowsOptimizationStatus(false, false);
        }
        var restoring = _tweaks.HasBackup(action.BackupId) && IsActionActive(action, optimizationStatus);
        var confirmKey = restoring
            ? action.AlternateConfirmKey ?? "Customization.Restore.One.Confirm"
            : action.ConfirmKey;
        if (!FluentDialog.Confirm(Window.GetWindow(this), GetText("Customization.Confirm.Title"), GetText(confirmKey)))
        {
            return;
        }

        await RunActionAsync(restoring
            ? () => _tweaks.RestoreTweakAsync(action.BackupId)
            : action.Action);
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || !HasAnyBackup())
        {
            return;
        }

        if (!FluentDialog.Confirm(Window.GetWindow(this), GetText("Customization.Restore.Title"), GetText("Customization.Restore.Confirm")))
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
            await RefreshBackupStatusAsync();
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

    private async Task RefreshBackupStatusAsync()
    {
        WindowsOptimizationStatus optimizationStatus;
        try
        {
            optimizationStatus = await _tweaks.GetOptimizationStatusAsync();
        }
        catch
        {
            optimizationStatus = new WindowsOptimizationStatus(false, false);
        }

        RestoreButton.IsEnabled = HasAnyBackup();
        foreach (var card in TweakCards.Children.OfType<Border>())
        {
            if (card.Child is not StackPanel panel)
            {
                continue;
            }

            var header = panel.Children.OfType<Grid>().FirstOrDefault();
            var badge = header?.Children.OfType<Border>().FirstOrDefault(border => border.Name == "StateBadge");
            if (badge?.Tag is string tweakId && badge.Child is TextBlock stateText)
            {
                var active = tweakId switch
                {
                    WindowsTweakService.GameModeId => optimizationStatus.GameModeEnabled || optimizationStatus.PerformancePlanActive,
                    WindowsTweakService.PowerPlanId => optimizationStatus.PerformancePlanActive,
                    _ => _tweaks.IsTweakActive(tweakId)
                };
                stateText.Text = GetText(active ? "Customization.State.Active" : "Customization.State.Inactive");
                stateText.Foreground = (Brush)FindResource(active ? "App.Accent" : "App.SecondaryForeground");
                badge.Background = (Brush)FindResource(active ? "App.AccentGlow" : "App.CardHover");
            }

            var backupStatus = panel.Children.OfType<TextBlock>().FirstOrDefault(text => text.Name == "BackupStatus");
            if (backupStatus?.Tag is string backupId)
            {
                backupStatus.Text = _tweaks.HasBackup(backupId)
                    ? GetText("Customization.Backup.Saved")
                    : GetText("Customization.Backup.None");
            }

            var buttons = panel.Children.OfType<WrapPanel>().FirstOrDefault()?.Children.OfType<Button>() ?? Enumerable.Empty<Button>();
            foreach (var button in buttons)
            {
                if (button.Tag is not ActionButton action)
                {
                    continue;
                }

                var active = IsActionActive(action, optimizationStatus);
                var canRestore = active && _tweaks.HasBackup(action.BackupId);
                button.Content = canRestore
                    ? GetText(action.AlternateButtonKey ?? "Customization.Acrylic.Restore.Button")
                    : GetText(action.ButtonKey);
            }
        }
    }

    private bool IsActionActive(ActionButton action, WindowsOptimizationStatus optimizationStatus) => action.BackupId switch
    {
        WindowsTweakService.GameModeId => optimizationStatus.GameModeEnabled,
        WindowsTweakService.PowerPlanId => optimizationStatus.PerformancePlanActive,
        _ => _tweaks.IsTweakActive(action.BackupId)
    };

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
                     .SelectMany(card => card.Child is StackPanel panel
                         ? panel.Children.OfType<WrapPanel>().SelectMany(wrap => wrap.Children.OfType<Button>())
                         : Enumerable.Empty<Button>()))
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

    private sealed record ActionButton(
        string ButtonKey,
        string ConfirmKey,
        string BackupId,
        Func<Task> Action,
        bool IsEnabled = true,
        string? AlternateButtonKey = null,
        string? AlternateConfirmKey = null);
}

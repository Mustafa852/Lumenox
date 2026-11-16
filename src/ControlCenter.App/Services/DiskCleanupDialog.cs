using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Application = System.Windows.Application;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Orientation = System.Windows.Controls.Orientation;
using SystemFonts = System.Windows.SystemFonts;

namespace ControlCenter.App.Services;

public static class DiskCleanupDialog
{
    public static IReadOnlySet<CleanupCategoryKind>? Show(
        Window? owner,
        DiskCleanupScanResult scan,
        Func<string, string> getText)
    {
        Window? scrim = null;
        if (owner is not null)
        {
            scrim = new Window
            {
                Width = owner.ActualWidth,
                Height = owner.ActualHeight,
                Left = owner.Left,
                Top = owner.Top,
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                AllowsTransparency = true,
                Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
                ShowInTaskbar = false,
                ShowActivated = true,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Owner = owner
            };
            scrim.Show();
        }

        var selected = new Dictionary<CleanupCategoryKind, CheckBox>();
        var dialogOwner = scrim ?? owner;
        var content = BuildContent(scan, getText, selected, out var cleanButton, out var cancelButton);
        content.Measure(new System.Windows.Size(600, double.PositiveInfinity));
        var contentHeight = Math.Min(content.DesiredSize.Height, Math.Max(360, (dialogOwner?.ActualHeight ?? SystemParameters.WorkArea.Height) - 60));
        var dialog = new Window
        {
            Title = getText("Cleanup.Title"),
            Width = 600,
            Height = contentHeight,
            MinWidth = 500,
            MaxWidth = 680,
            MinHeight = 0,
            MaxHeight = contentHeight,
            SizeToContent = SizeToContent.Manual,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = true,
            WindowStartupLocation = dialogOwner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = dialogOwner,
            Content = content,
            FontFamily = SystemFonts.MessageFontFamily,
            Foreground = GetBrush("App.Foreground", Brushes.White)
        };

        cleanButton.IsEnabled = selected.Values.Any(static checkBox => checkBox.IsChecked == true && checkBox.IsEnabled);
        foreach (var checkBox in selected.Values)
        {
            checkBox.Checked += (_, _) => cleanButton.IsEnabled = selected.Values.Any(static item => item.IsChecked == true && item.IsEnabled);
            checkBox.Unchecked += (_, _) => cleanButton.IsEnabled = selected.Values.Any(static item => item.IsChecked == true && item.IsEnabled);
        }

        cleanButton.Click += (_, _) => dialog.DialogResult = true;
        cancelButton.Click += (_, _) => dialog.DialogResult = false;
        dialog.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Escape)
            {
                dialog.DialogResult = false;
                e.Handled = true;
            }
        };

        try
        {
            if (dialog.ShowDialog() != true)
            {
                return null;
            }

            return selected.Where(static pair => pair.Value.IsEnabled && pair.Value.IsChecked == true)
                .Select(static pair => pair.Key)
                .ToHashSet();
        }
        finally
        {
            scrim?.Close();
            owner?.Activate();
        }
    }

    private static UIElement BuildContent(
        DiskCleanupScanResult scan,
        Func<string, string> getText,
        IDictionary<CleanupCategoryKind, CheckBox> selected,
        out Button cleanButton,
        out Button cancelButton)
    {
        var card = new Border
        {
            Background = GetBrush("App.WindowBackground", Brushes.Black),
            BorderBrush = GetBrush("App.Border", Brushes.Gray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 4, Opacity = 0.32 }
        };
        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var title = new TextBlock
        {
            Text = getText("Cleanup.Title"),
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush("App.Foreground", Brushes.White),
            Margin = new Thickness(0, 0, 0, 8)
        };
        layout.Children.Add(title);

        var totalBytes = scan.Categories.Aggregate(0L, static (total, item) =>
            item.SizeBytes > long.MaxValue - total ? long.MaxValue : total + item.SizeBytes);
        var totalCount = scan.Categories.Sum(static item => item.FileCount);
        var intro = new TextBlock
        {
            Text = string.Format(getText("Cleanup.Intro"), totalCount, FormatBytes(totalBytes)),
            FontSize = 13,
            Foreground = GetBrush("App.SecondaryForeground", Brushes.LightGray),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12)
        };
        Grid.SetRow(intro, 1);
        layout.Children.Add(intro);

        var rows = new StackPanel();
        foreach (var category in scan.Categories)
        {
            var copy = new StackPanel();
            copy.Children.Add(new TextBlock
            {
                Text = getText(GetTitleKey(category.Kind)),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = GetBrush("App.Foreground", Brushes.White)
            });
            copy.Children.Add(new TextBlock
            {
                Text = string.Format(getText("Cleanup.CategorySummary"), category.FileCount, FormatBytes(category.SizeBytes)),
                FontSize = 11,
                Foreground = GetBrush("App.SecondaryForeground", Brushes.LightGray),
                Margin = new Thickness(0, 3, 0, 0)
            });

            var checkBox = new CheckBox
            {
                Content = copy,
                IsChecked = category.FileCount > 0,
                IsEnabled = category.FileCount > 0,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = GetBrush("App.Foreground", Brushes.White),
                Margin = new Thickness(2, 0, 0, 0)
            };
            selected[category.Kind] = checkBox;

            var row = new Border
            {
                Style = GetStyle("CardBorder"),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 7),
                Child = checkBox
            };
            rows.Children.Add(row);
        }

        var scroll = new ScrollViewer
        {
            Content = rows,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 330,
            MaxHeight = 390
        };
        Grid.SetRow(scroll, 2);
        layout.Children.Add(scroll);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0)
        };
        cancelButton = CreateButton(getText("Common.Cancel"), false);
        cleanButton = CreateButton(getText("Cleanup.Action"), true);
        cancelButton.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(cancelButton);
        actions.Children.Add(cleanButton);
        Grid.SetRow(actions, 3);
        layout.Children.Add(actions);
        card.Child = layout;
        return card;
    }

    private static string GetTitleKey(CleanupCategoryKind kind) => kind switch
    {
        CleanupCategoryKind.UserTemporaryFiles => "Cleanup.Category.UserTemp",
        CleanupCategoryKind.WindowsTemporaryFiles => "Cleanup.Category.WindowsTemp",
        CleanupCategoryKind.ThumbnailCache => "Cleanup.Category.Thumbnails",
        CleanupCategoryKind.RecycleBin => "Cleanup.Category.RecycleBin",
        CleanupCategoryKind.CrashDumpsAndLogs => "Cleanup.Category.CrashLogs",
        _ => "Cleanup.Category.Unknown"
    };

    private static string FormatBytes(long value) => value >= 1024L * 1024 * 1024
        ? $"{value / (1024d * 1024 * 1024):0.00} GB"
        : $"{value / (1024d * 1024):0.0} MB";

    private static Button CreateButton(string label, bool primary) => new()
    {
        Content = label,
        MinWidth = primary ? 150 : 92,
        MinHeight = 36,
        Padding = new Thickness(14, 6, 14, 6),
        FontSize = 13,
        FontWeight = FontWeights.SemiBold,
        Background = GetBrush(primary ? "App.Accent" : "App.CardBackground", Brushes.SlateGray),
        Foreground = primary ? Brushes.White : GetBrush("App.Foreground", Brushes.White),
        BorderBrush = GetBrush("App.Border", Brushes.Gray),
        BorderThickness = new Thickness(1),
        Cursor = System.Windows.Input.Cursors.Hand,
        IsDefault = primary
    };

    private static Brush GetBrush(string key, Brush fallback) => Application.Current?.TryFindResource(key) as Brush ?? fallback;

    private static Style? GetStyle(string key) => Application.Current?.TryFindResource(key) as Style;
}

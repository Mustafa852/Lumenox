using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Button = System.Windows.Controls.Button;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Application = System.Windows.Application;
using SystemFonts = System.Windows.SystemFonts;
using Orientation = System.Windows.Controls.Orientation;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Color = System.Windows.Media.Color;

namespace ControlCenter.App.Services;

/// <summary>A small owner-centered dialog that follows Lumenox's active resource palette.</summary>
public static class FluentDialog
{
    public static bool Confirm(Window? owner, string title, string message) => Show(owner, title, message, confirm: true);

    public static void ShowMessage(Window? owner, string title, string message) => Show(owner, title, message, confirm: false);

    private static bool Show(Window? owner, string title, string message, bool confirm)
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

        var dialogOwner = scrim ?? owner;
        var content = BuildContent(title, message, confirm, out var accept, out var cancel);
        content.Measure(new System.Windows.Size(440, double.PositiveInfinity));
        var contentHeight = Math.Max(140, content.DesiredSize.Height);
        var dialog = new Window
        {
            Title = title,
            Width = 440,
            Height = contentHeight,
            MinWidth = 340,
            MaxWidth = 520,
            MinHeight = 0,
            MaxHeight = Math.Max(contentHeight, (dialogOwner?.ActualHeight ?? SystemParameters.WorkArea.Height) - 40),
            SizeToContent = SizeToContent.Manual,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = true,
            WindowStartupLocation = dialogOwner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner,
            Owner = dialogOwner,
            FontFamily = SystemFonts.MessageFontFamily,
            Foreground = GetBrush("App.Foreground", Brushes.White),
            Content = content
        };

        accept.Click += (_, _) => dialog.DialogResult = true;
        cancel.Click += (_, _) => dialog.DialogResult = false;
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
            return dialog.ShowDialog() == true;
        }
        finally
        {
            scrim?.Close();
            owner?.Activate();
        }
    }

    private static UIElement BuildContent(string title, string message, bool confirm, out Button accept, out Button cancel)
    {
        var card = new Border
        {
            Background = GetBrush("App.WindowBackground", Brushes.Black),
            BorderBrush = GetBrush("App.Border", Brushes.Gray),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(18, 17, 18, 17),
            Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 4,
                Opacity = 0.32
            }
        };

        var layout = new StackPanel();
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var close = new Button
        {
            Content = "×",
            Width = 30,
            Height = 30,
            Padding = new Thickness(0),
            FontSize = 19,
            Background = Brushes.Transparent,
            Foreground = GetBrush("App.SecondaryForeground", Brushes.Gray),
            BorderThickness = new Thickness(0),
            Cursor = System.Windows.Input.Cursors.Hand,
            IsCancel = true,
            VerticalAlignment = VerticalAlignment.Top
        };
        Grid.SetColumn(close, 1);
        top.Children.Add(close);
        top.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 19,
            FontWeight = FontWeights.SemiBold,
            Foreground = GetBrush("App.Foreground", Brushes.White),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 16, 0),
            VerticalAlignment = VerticalAlignment.Center
        });
        layout.Children.Add(top);

        layout.Children.Add(new TextBlock
        {
            Text = message,
            FontSize = 14,
            LineHeight = 21,
            Foreground = GetBrush("App.SecondaryForeground", Brushes.LightGray),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 15),
            MaxWidth = 420
        });
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        cancel = CreateButton(confirm ? GetText("Common.Cancel", "Cancel") : GetText("Common.Close", "Close"), primary: false);
        accept = CreateButton(confirm ? GetText("Common.Continue", "Continue") : GetText("Common.Ok", "OK"), primary: true);
        cancel.Margin = new Thickness(0, 0, 8, 0);
        actions.Children.Add(cancel);
        if (confirm)
        {
            actions.Children.Add(accept);
        }
        else
        {
            cancel.Visibility = Visibility.Collapsed;
            actions.Children.Add(accept);
        }

        layout.Children.Add(actions);
        card.Child = layout;
        return card;
    }

    private static Button CreateButton(string label, bool primary) => new()
    {
        Content = label,
        MinWidth = 92,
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

    private static string GetText(string key, string fallback) => Application.Current?.TryFindResource(key) as string ?? fallback;
}

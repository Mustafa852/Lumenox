using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ControlCenter.App.Services;
using ControlCenter.Core.Abstractions;
using ControlCenter.Core.Models;
using Application = System.Windows.Application;
using UserControl = System.Windows.Controls.UserControl;
using Button = System.Windows.Controls.Button;
using ComboBox = System.Windows.Controls.ComboBox;
using TextBlock = System.Windows.Controls.TextBlock;
using Brush = System.Windows.Media.Brush;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Wpf.Ui.Controls;

namespace ControlCenter.App.Views.Pages;

public partial class MonitorsPage : UserControl
{
    private readonly IDisplayControlService _displayService;
    private IReadOnlyList<DisplayDescriptor> _displays = Array.Empty<DisplayDescriptor>();
    private bool _loading;
    private bool _operationRunning;

    public MonitorsPage(IDisplayControlService displayService)
    {
        _displayService = displayService;
        InitializeComponent();
        Loaded += MonitorsPage_Loaded;
    }

    private async void MonitorsPage_Loaded(object sender, RoutedEventArgs e) => await DiscoverAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await DiscoverAsync();

    private async Task DiscoverAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        StatusText.Text = GetText("Monitors.Status.Discovering");
        try
        {
            _displays = await _displayService.DiscoverAsync();
            RenderDisplays();
            StatusText.Text = _displays.Count == 0
                ? GetText("Monitors.Status.None")
                : string.Format(GetText("Monitors.Status.Count"), _displays.Count);
        }
        catch (Exception exception) when (exception is InvalidOperationException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            DisplayCards.Children.Clear();
            StatusText.Text = string.Format(GetText("Monitors.Status.Error"), exception.Message);
        }
        finally
        {
            _loading = false;
        }
    }

    private void RenderDisplays()
    {
        DisplayCards.Children.Clear();
        if (_displays.Count == 0)
        {
            var empty = new Border
            {
                Style = (Style)FindResource("CardBorder"),
                Padding = new Thickness(24),
                Margin = new Thickness(0, 0, 0, 12)
            };
            var emptyPanel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            emptyPanel.Children.Add(new SymbolIcon
            {
                Symbol = SymbolRegular.Desktop24,
                Width = 28,
                Height = 28,
                Foreground = (Brush)FindResource("App.Accent"),
                HorizontalAlignment = HorizontalAlignment.Center
            });
            emptyPanel.Children.Add(CreateText(GetText("Monitors.Empty.Title"), 16, true));
            emptyPanel.Children.Add(CreateText(GetText("Monitors.Empty.Body"), 12));
            empty.Child = emptyPanel;
            DisplayCards.Children.Add(empty);
            return;
        }

        foreach (var display in _displays)
        {
            var card = new Border
            {
                Style = (Style)FindResource("CardBorder"),
                Margin = new Thickness(0, 0, 0, 14),
                Padding = new Thickness(19)
            };
            var body = new StackPanel();
            card.Child = body;

            var resolution = display.Width is { } width && display.Height is { } height
                ? $"{width} × {height}"
                : GetText("Monitors.ValueUnavailable");
            var refresh = display.RefreshRateHz is { } currentRate ? $"{currentRate:0.##} Hz" : GetText("Monitors.ValueUnavailable");
            var maximum = display.MaximumRefreshRateHz is { } maximumRate ? $"{maximumRate:0.##} Hz" : GetText("Monitors.ValueUnavailable");
            var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new Border
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(12),
                Background = (Brush)FindResource("App.AccentGlow"),
                Margin = new Thickness(0, 0, 12, 0),
                Child = new SymbolIcon
                {
                    Symbol = SymbolRegular.Desktop24,
                    Width = 21,
                    Height = 21,
                    Foreground = (Brush)FindResource("App.Accent"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });
            var name = CreateText(display.FriendlyName, 17, true);
            name.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(name, 1);
            header.Children.Add(name);
            var currentBadge = CreateMetricBadge(GetText("Monitors.Meta.Current"), refresh, "App.Accent");
            Grid.SetColumn(currentBadge, 2);
            header.Children.Add(currentBadge);
            body.Children.Add(header);

            var metadata = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            metadata.Children.Add(CreateMetricBadge(GetText("Monitors.Meta.Resolution"), resolution));
            metadata.Children.Add(CreateMetricBadge(GetText("Monitors.Meta.Connection"), display.ConnectionType));
            metadata.Children.Add(CreateMetricBadge(GetText("Monitors.Meta.Maximum"), maximum));
            body.Children.Add(metadata);

            if (display.SupportsBrightness)
            {
                AddSlider(body, display, isBrightness: true);
            }
            else
            {
                body.Children.Add(CreateText(GetText("Monitors.BrightnessUnsupported"), 12));
            }

            if (display.SupportsContrast)
            {
                AddSlider(body, display, isBrightness: false);
            }
            else
            {
                body.Children.Add(CreateText(GetText("Monitors.ContrastUnsupported"), 12));
            }

            AddRefreshRateControl(body, display);
            AddHdrControl(body, display);
            DisplayCards.Children.Add(card);
        }
    }

    private void AddSlider(System.Windows.Controls.Panel parent, DisplayDescriptor display, bool isBrightness)
    {
        var minimum = isBrightness ? display.MinimumBrightness : display.MinimumContrast;
        var maximum = isBrightness ? display.MaximumBrightness : display.MaximumContrast;
        var current = isBrightness ? display.Brightness : display.Contrast;
        if (minimum is null || maximum is null || current is null || maximum <= minimum)
        {
            parent.Children.Add(CreateText(isBrightness ? GetText("Monitors.BrightnessUnsupported") : GetText("Monitors.ContrastUnsupported"), 12));
            return;
        }

        var row = new Grid { Margin = new Thickness(0, 10, 0, 4) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = CreateText(isBrightness ? GetText("Monitors.Brightness") : GetText("Monitors.Contrast"), 12, true);
        label.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(label);
        var slider = new Slider
        {
            Minimum = minimum.Value,
            Maximum = maximum.Value,
            Value = current.Value,
            TickFrequency = Math.Max(1, (maximum.Value - minimum.Value) / 20d),
            IsSnapToTickEnabled = false,
            Foreground = (Brush)FindResource("App.Accent"),
            Margin = new Thickness(8, 0, 12, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Tag = new SliderContext(display, isBrightness)
        };
        slider.Style = (Style)FindResource("ModernSlider");
        Grid.SetColumn(slider, 1);
        row.Children.Add(slider);
        var apply = new Button
        {
            Content = GetText("Monitors.Apply"),
            Tag = slider,
            Style = (Style)FindResource("AccentButton"),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(14, 4, 14, 4)
        };
        apply.Click += ApplySlider_Click;
        Grid.SetColumn(apply, 2);
        row.Children.Add(apply);
        parent.Children.Add(row);
        parent.Children.Add(CreateText(string.Format(GetText("Monitors.CurrentValue"), current.Value, minimum.Value, maximum.Value), 11));
    }

    private void AddRefreshRateControl(System.Windows.Controls.Panel parent, DisplayDescriptor display)
    {
        if (display.SupportedRefreshRatesHz.Count == 0)
        {
            parent.Children.Add(CreateText(GetText("Monitors.RefreshUnsupported"), 12));
            return;
        }

        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(CreateText(GetText("Monitors.RefreshRate"), 12, true));
        var choices = new ComboBox { MinWidth = 110, Margin = new Thickness(12, 0, 8, 0), Tag = display };
        foreach (var rate in display.SupportedRefreshRatesHz)
        {
            choices.Items.Add(rate);
            if (display.RefreshRateHz is { } currentRate && Math.Abs(currentRate - rate) < 0.01)
            {
                choices.SelectedItem = rate;
            }
        }

        if (choices.SelectedItem is null && choices.Items.Count > 0)
        {
            choices.SelectedIndex = 0;
        }

        row.Children.Add(choices);
        var apply = new Button { Content = GetText("Monitors.Apply"), Tag = choices, Style = (Style)FindResource("AccentButton"), Padding = new Thickness(14, 4, 14, 4) };
        apply.Click += ApplyRefreshRate_Click;
        row.Children.Add(apply);
        parent.Children.Add(row);
    }

    private void AddHdrControl(System.Windows.Controls.Panel parent, DisplayDescriptor display)
    {
        if (display.SupportsHdr is null)
        {
            parent.Children.Add(CreateText(GetText("Monitors.HdrStatusUnavailable"), 12));
            return;
        }

        if (display.SupportsHdr == false)
        {
            parent.Children.Add(CreateText(GetText("Monitors.HdrUnsupported"), 12));
            return;
        }

        var row = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(CreateText(string.Format(GetText("Monitors.HdrStatus"), display.HdrEnabled == true ? GetText("Common.On") : GetText("Common.Off")), 12, true));
        var button = new Button
        {
            Content = display.HdrEnabled == true ? GetText("Monitors.Hdr.Disable") : GetText("Monitors.Hdr.Enable"),
            Tag = new HdrContext(display, display.HdrEnabled != true),
            Style = (Style)FindResource("AccentButton"),
            Margin = new Thickness(12, 0, 0, 0),
            Padding = new Thickness(14, 4, 14, 4)
        };
        button.Click += Hdr_Click;
        row.Children.Add(button);
        parent.Children.Add(row);
    }

    private async void ApplySlider_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        if (sender is not Button { Tag: Slider slider } || slider.Tag is not SliderContext context)
        {
            return;
        }

        var value = (int)Math.Round(slider.Value);
        var setting = context.IsBrightness ? GetText("Monitors.Brightness") : GetText("Monitors.Contrast");
        if (!Confirm(string.Format(GetText("Monitors.ConfirmValue"), context.Display.FriendlyName, setting, value)))
        {
            return;
        }

        await RunDisplayActionAsync(() => context.IsBrightness
            ? _displayService.SetBrightnessAsync(context.Display.DeviceId, value)
            : _displayService.SetContrastAsync(context.Display.DeviceId, value));
    }

    private async void ApplyRefreshRate_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        if (sender is not Button { Tag: ComboBox choices } || choices.Tag is not DisplayDescriptor display || choices.SelectedItem is not double rate)
        {
            return;
        }

        if (!Confirm(string.Format(GetText("Monitors.ConfirmRefresh"), display.FriendlyName, rate)))
        {
            return;
        }

        await RunDisplayActionAsync(() => _displayService.SetRefreshRateAsync(display.DeviceId, (int)Math.Round(rate)));
    }

    private async void Hdr_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        if (sender is not Button { Tag: HdrContext context })
        {
            return;
        }

        var operation = context.Enable ? GetText("Monitors.Hdr.Enable") : GetText("Monitors.Hdr.Disable");
        if (!Confirm(string.Format(GetText("Monitors.ConfirmHdr"), operation, context.Display.FriendlyName)))
        {
            return;
        }

        await RunDisplayActionAsync(() => _displayService.SetHdrEnabledAsync(context.Display.DeviceId, context.Enable));
    }

    private async void SyncBrightness_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        var supported = _displays.Where(display => display.SupportsBrightness && display.Brightness is not null && display.MaximumBrightness is > 0).ToArray();
        if (supported.Length < 2)
        {
            StatusText.Text = GetText("Monitors.SyncUnavailable");
            return;
        }

        var source = supported[0];
        var relative = source.Brightness!.Value / (double)source.MaximumBrightness!.Value;
        if (!Confirm(string.Format(GetText("Monitors.ConfirmSync"), supported.Length)))
        {
            return;
        }

        var changes = supported.Skip(1).Select(display =>
        {
            var min = display.MinimumBrightness ?? 0;
            var max = display.MaximumBrightness!.Value;
            var target = min + (int)Math.Round((max - min) * relative);
            return (Display: display, Value: target);
        }).ToArray();
        await ApplyBrightnessBatchAsync(changes);
    }

    private async void Profile_Click(object sender, RoutedEventArgs e)
    {
        if (_operationRunning) return;
        if (sender is not Button { Tag: string profile })
        {
            return;
        }

        var supported = _displays.Where(display => display.SupportsBrightness && display.MinimumBrightness is not null && display.MaximumBrightness is > 0).ToArray();
        if (supported.Length == 0)
        {
            StatusText.Text = GetText("Monitors.BrightnessUnsupported");
            return;
        }

        var percentage = profile switch { "Game" => 90, "Night" => 30, _ => 60 };
        if (!Confirm(string.Format(GetText("Monitors.ConfirmProfile"), GetText($"Monitors.Profile.{profile}"), supported.Length)))
        {
            return;
        }

        var changes = supported.Select(display =>
        {
            var min = display.MinimumBrightness!.Value;
            var max = display.MaximumBrightness!.Value;
            return (Display: display, Value: min + (int)Math.Round((max - min) * percentage / 100d));
        }).ToArray();
        await ApplyBrightnessBatchAsync(changes);
    }

    private async Task ApplyBrightnessBatchAsync(IReadOnlyList<(DisplayDescriptor Display, int Value)> changes)
    {
        if (_operationRunning) return;

        _operationRunning = true;
        var attempted = new List<DisplayDescriptor>();
        try
        {
            foreach (var change in changes)
            {
                attempted.Add(change.Display);
                await _displayService.SetBrightnessAsync(change.Display.DeviceId, change.Value);
            }

            await DiscoverAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentOutOfRangeException or System.ComponentModel.Win32Exception or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            var restoreFailures = new List<string>();
            foreach (var display in attempted.AsEnumerable().Reverse())
            {
                if (display.Brightness is not { } previousValue) continue;
                try
                {
                    await _displayService.SetBrightnessAsync(display.DeviceId, previousValue);
                }
                catch (Exception restoreException) when (restoreException is InvalidOperationException or NotSupportedException or ArgumentOutOfRangeException or System.ComponentModel.Win32Exception or DllNotFoundException or System.Runtime.InteropServices.COMException)
                {
                    restoreFailures.Add($"{display.FriendlyName}: {restoreException.Message}");
                }
            }

            var restoreNote = restoreFailures.Count == 0
                ? GetText("Monitors.BatchRollbackSucceeded")
                : string.Format(GetText("Monitors.BatchRollbackFailed"), string.Join("; ", restoreFailures));
            StatusText.Text = string.Format(GetText("Monitors.Status.Error"), $"{exception.Message} {restoreNote}");
            await DiscoverAsync();
        }
        finally
        {
            _operationRunning = false;
        }
    }

    private async Task RunDisplayActionAsync(Func<Task> action)
    {
        if (_operationRunning) return;

        _operationRunning = true;
        try
        {
            await action();
            await DiscoverAsync();
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or ArgumentOutOfRangeException or System.ComponentModel.Win32Exception or DllNotFoundException or System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = string.Format(GetText("Monitors.Status.Error"), exception.Message);
        }
        finally
        {
            _operationRunning = false;
        }
    }

    private bool Confirm(string message) => FluentDialog.Confirm(Window.GetWindow(this), GetText("Monitors.ConfirmTitle"), message);

    private Border CreateMetricBadge(string label, string value, string foregroundKey = "App.SecondaryForeground")
    {
        var panel = new StackPanel();
        panel.Children.Add(CreateText(label, 9, true));
        var valueText = CreateText(value, 11, true);
        valueText.Foreground = (Brush)FindResource(foregroundKey);
        panel.Children.Add(valueText);
        return new Border
        {
            Background = (Brush)FindResource("App.CardHover"),
            BorderBrush = (Brush)FindResource("App.Border"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 5, 10, 5),
            Margin = new Thickness(0, 0, 8, 6),
            Child = panel
        };
    }

    private TextBlock CreateText(string text, double size, bool semibold = false) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
        Foreground = (System.Windows.Media.Brush)FindResource("App.Foreground"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 3, 0, 3)
    };

    private string GetText(string key) => Application.Current.TryFindResource(key) as string ?? key;

    private sealed record SliderContext(DisplayDescriptor Display, bool IsBrightness);
    private sealed record HdrContext(DisplayDescriptor Display, bool Enable);
}

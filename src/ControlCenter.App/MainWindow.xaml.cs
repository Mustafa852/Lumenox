using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using ControlCenter.App.Platform;
using ControlCenter.Core.Settings;
using ControlCenter.Presentation;
using Wpf.Ui.Controls;

namespace ControlCenter.App;

public partial class MainWindow : FluentWindow
{
    private readonly Shell _shell;
    private readonly AppSettings _settings;
    private bool _exiting;

    public MainWindow(Shell shell, AppSettings settings)
    {
        _shell = shell;
        _settings = settings;
        InitializeComponent();
        FitToScreen();
        DataContext = shell;
        StateChanged += OnWindowStateChanged;
        shell.Dialog.PropertyChanged += OnDialogChanged;
        shell.PropertyChanged += OnShellChanged;
    }

    /// <summary>Keeps the whole window, title bar included, on screens smaller than its default size.</summary>
    private void FitToScreen()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
    }

    public void AllowClose() => _exiting = true;

    public void Reveal()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        _ = _shell.ActivateCurrentAsync();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_exiting && _settings.CloseToTray)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    private void OnWindowStateChanged(object? sender, EventArgs e)
    {
        if (WindowState == WindowState.Minimized && _settings.MinimizeToTray)
        {
            Hide();
        }
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Shell.Current))
        {
            Motion.Play(PageHost);
            // A link may open a page whose entry is scrolled out of the sidebar.
            FindEntry(Sidebar, _shell.Current)?.BringIntoView();
        }
    }

    private static FrameworkElement? FindEntry(DependencyObject parent, PageViewModel page)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is System.Windows.Controls.Button button && button.DataContext == page)
            {
                return button;
            }

            if (FindEntry(child, page) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void OnDialogChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(DialogViewModel.IsOpen) || !_shell.Dialog.IsOpen)
        {
            return;
        }

        // A question can come from the tray; bring the window up so it can be answered.
        if (!IsVisible)
        {
            Reveal();
        }

        // Keyboard users start on the safe answer.
        Dispatcher.BeginInvoke(() => DialogCancel.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }
}

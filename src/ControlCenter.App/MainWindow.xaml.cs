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
        Labels.Attach(Scene, shell.Dashboard, () => Find(PageHost, "Findings") is { ActualHeight: > 0 } list ? new Rect(list.TranslatePoint(default, Labels), list.RenderSize) : Rect.Empty);
        SizeChanged += (_, _) => Arrange();
        NavArea.SizeChanged += (_, _) => MoveMarker(slide: false);
        Loaded += (_, _) => Arrange();
        shell.Pointed += target => Dispatcher.BeginInvoke(() => Find(PageHost, target)?.BringIntoView(), System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.K && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
        {
            (_shell.Search.IsOpen ? _shell.Search.CloseCommand : _shell.Search.OpenCommand).Execute(null);
            e.Handled = true;
        }

        base.OnPreviewKeyDown(e);
    }

    /// <summary>The element that shows a row, or that carries a name as its tag.</summary>
    private static FrameworkElement? Find(DependencyObject parent, object target)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement element && (ReferenceEquals(element.DataContext, target) || target is string name && element.Tag as string == name))
            {
                return element;
            }

            if (Find(child, target) is { } found)
            {
                return found;
            }
        }

        return null;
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
        if (e.PropertyName == nameof(Shell.Scene))
        {
            Arrange();
        }

        if (e.PropertyName == nameof(Shell.Current))
        {
            Arrange();
            Motion.Play(Header);
            Motion.Play(PageHost, 40);
            MoveMarker(slide: true);
            // A link may open a page whose entry is scrolled out of the sidebar.
            FindEntry(NavArea, _shell.Current)?.BringIntoView();
        }
    }

    /// <summary>Gives the page a column beside the computer, or the whole width where it is not shown.</summary>
    private void Arrange()
    {
        const double sidebar = 204, column = 656, narrowest = 1080;
        var scene = _shell.Scene;
        var isHome = scene == StageScene.Home;
        var hasScene = isHome || (scene != StageScene.None && ActualWidth >= narrowest);
        PageColumn.Width = hasScene ? column : double.NaN;
        Greeting.Width = hasScene ? sidebar + column : Math.Min(ActualWidth, 840);
        Greeting.HorizontalAlignment = hasScene ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Center;
        PageColumn.HorizontalAlignment = hasScene ? System.Windows.HorizontalAlignment.Left : System.Windows.HorizontalAlignment.Stretch;
        // The home page is mostly the computer itself.
        HeaderText.MaxWidth = isHome ? 352 : double.PositiveInfinity;
        (Heading.FontSize, Heading.LineHeight) = isHome ? (40, 46) : (32, 38);
        Scene.PageEdge = sidebar + column;
        Veil.Width = sidebar + column + 60;
        Motion.To(Veil, OpacityProperty, hasScene && !isHome ? 1 : 0, 250);
        Scene.Visibility = hasScene ? Visibility.Visible : Visibility.Hidden;
    }

    private void MoveMarker(bool slide)
    {
        if (FindEntry(NavArea, _shell.Current) is not { ActualHeight: > 0 } entry)
        {
            return;
        }

        var top = entry.TransformToAncestor(NavArea).Transform(default).Y;
        Marker.Height = entry.ActualHeight;
        if (slide)
        {
            Motion.To(MarkerPlace, TranslateTransform.YProperty, top, 280);
        }
        else
        {
            MarkerPlace.BeginAnimation(TranslateTransform.YProperty, null);
            MarkerPlace.Y = top;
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

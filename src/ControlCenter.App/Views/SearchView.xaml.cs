using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ControlCenter.Presentation;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace ControlCenter.App.Views;

public partial class SearchView : UserControl
{
    private IInputElement? _before;

    public SearchView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _before = Keyboard.FocusedElement;
                Dispatcher.BeginInvoke(() => Box.Focus(), DispatcherPriority.Input);
            }
            else
            {
                _before?.Focus();
            }
        };
    }

    private SearchViewModel? Model => DataContext as SearchViewModel;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Model?.Move(1);
                break;
            case Key.Up:
                Model?.Move(-1);
                break;
            case Key.Enter:
                Model?.RunCommand.Execute(null);
                break;
            case Key.Escape:
                Model?.CloseCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnItemPressed(object sender, MouseButtonEventArgs e) => Model?.RunCommand.Execute((sender as FrameworkElement)?.DataContext);

    private void OnBackdropPressed(object sender, MouseButtonEventArgs e) => Model?.CloseCommand.Execute(null);

    private void OnCardPressed(object sender, MouseButtonEventArgs e) => e.Handled = true;
}

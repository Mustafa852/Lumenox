using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using ControlCenter.App.Platform;
using ControlCenter.Presentation;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using UserControl = System.Windows.Controls.UserControl;

namespace ControlCenter.App.Views;

public partial class SearchView : UserControl
{
    public SearchView()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Dispatcher.BeginInvoke(() => Box.Focus(), DispatcherPriority.Input);
            }
        };
    }

    private SearchViewModel? Model => DataContext as SearchViewModel;

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                Move(1);
                break;
            case Key.Up:
                Move(-1);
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

    /// <summary>The keyboard stays in the box, so the choice is read out.</summary>
    private void Move(int by)
    {
        Model?.Move(by);
        if (Model?.Selected is { } item)
        {
            Spoken.Say(Box, $"{item.Title}, {item.Place}");
        }
    }

    private void OnItemPressed(object sender, MouseButtonEventArgs e) => Model?.RunCommand.Execute((sender as FrameworkElement)?.DataContext);

    private void OnBackdropPressed(object sender, MouseButtonEventArgs e) => Model?.CloseCommand.Execute(null);

    private void OnCardPressed(object sender, MouseButtonEventArgs e) => e.Handled = true;
}

using System.Windows.Input;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.App.Views;

public partial class ProcessesView : System.Windows.Controls.UserControl
{
    public ProcessesView() => InitializeComponent();

    private void OnListEntered(object sender, MouseEventArgs e) => Hold(true);

    private void OnListLeft(object sender, MouseEventArgs e)
    {
        Hold(false);
        (DataContext as ProcessesViewModel)?.PointAt(null);
    }

    private void OnRowEntered(object sender, MouseEventArgs e) =>
        (DataContext as ProcessesViewModel)?.PointAt((sender as System.Windows.FrameworkElement)?.DataContext as ProcessItem);

    private void Hold(bool hold)
    {
        if (DataContext is ProcessesViewModel page)
        {
            page.HoldOrder = hold;
        }
    }
}

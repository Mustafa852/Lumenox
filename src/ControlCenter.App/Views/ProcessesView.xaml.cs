using System.Windows.Input;
using ControlCenter.Presentation.Pages;

namespace ControlCenter.App.Views;

public partial class ProcessesView : System.Windows.Controls.UserControl
{
    public ProcessesView() => InitializeComponent();

    private void OnListEntered(object sender, MouseEventArgs e) => Hold(true);

    private void OnListLeft(object sender, MouseEventArgs e) => Hold(false);

    private void Hold(bool hold)
    {
        if (DataContext is ProcessesViewModel page)
        {
            page.HoldOrder = hold;
        }
    }
}

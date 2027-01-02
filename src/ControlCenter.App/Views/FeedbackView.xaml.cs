using System.Windows.Threading;
using UserControl = System.Windows.Controls.UserControl;

namespace ControlCenter.App.Views;

public partial class FeedbackView : UserControl
{
    public FeedbackView()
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
}

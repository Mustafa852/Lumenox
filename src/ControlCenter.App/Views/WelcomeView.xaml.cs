using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using ControlCenter.Presentation;

namespace ControlCenter.App.Views;

public partial class WelcomeView
{
    public WelcomeView()
    {
        InitializeComponent();
        DataContextChanged += (_, args) =>
        {
            if (args.OldValue is WelcomeViewModel old)
            {
                old.PropertyChanged -= OnWelcomeChanged;
            }

            if (args.NewValue is WelcomeViewModel welcome)
            {
                welcome.PropertyChanged += OnWelcomeChanged;
            }
        };
        IsVisibleChanged += (_, _) => FocusNext();
    }

    private void OnWelcomeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WelcomeViewModel.Step) or nameof(WelcomeViewModel.IsScanning))
        {
            FocusNext();
        }
    }

    /// <summary>The button loses the keyboard while the scan keeps it disabled, so it is handed back at every step.</summary>
    private void FocusNext() => Dispatcher.BeginInvoke(() =>
    {
        if (IsVisible)
        {
            NextButton.Focus();
        }
    }, DispatcherPriority.Input);
}

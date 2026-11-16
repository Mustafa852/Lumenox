using System.Windows.Controls;
using System.Windows;
using System.IO;
using ControlCenter.App.Services;
using UserControl = System.Windows.Controls.UserControl;
using WpfMessageBox = System.Windows.MessageBox;

namespace ControlCenter.App.Views.Pages;

public partial class SettingsPage : UserControl
{
    private readonly IUserPreferencesService _preferences;
    private bool _isInitializing = true;

    public SettingsPage(IUserPreferencesService preferences)
    {
        _preferences = preferences;
        InitializeComponent();
        MinimizeToTrayCheckBox.IsChecked = _preferences.Current.MinimizeToTray;
        _isInitializing = false;
    }

    private void MinimizeToTrayCheckBox_Changed(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var requestedValue = MinimizeToTrayCheckBox.IsChecked == true;
        var previousValue = _preferences.Current.MinimizeToTray;
        _preferences.Current.MinimizeToTray = requestedValue;
        try
        {
            _preferences.Save();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            WpfMessageBox.Show(
                exception.Message,
                (string)FindResource("Settings.SaveError.Title"),
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            _isInitializing = true;
            MinimizeToTrayCheckBox.IsChecked = previousValue;
            _preferences.Current.MinimizeToTray = previousValue;
            _isInitializing = false;
        }
    }
}

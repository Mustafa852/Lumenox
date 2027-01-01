using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Data;
using ControlCenter.Core.Localization;
using Binding = System.Windows.Data.Binding;

namespace ControlCenter.App.Platform;

/// <summary>Tells a screen reader what others see: results that appear, and what is open or chosen.</summary>
public static class Spoken
{
    /// <summary>A text that is read out when it changes. A figure that only counts on stays silent.</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.RegisterAttached(
        "Text", typeof(string), typeof(Spoken), new PropertyMetadata(string.Empty, OnTextChanged));

    /// <summary>For a button that opens and closes a part of the page.</summary>
    public static readonly DependencyProperty OpenProperty = DependencyProperty.RegisterAttached(
        "Open", typeof(bool?), typeof(Spoken), new PropertyMetadata(null, (element, args) => Describe(element, args.NewValue is true ? "Spoken.Open" : "Spoken.Closed")));

    /// <summary>For a button that stands for a choice among several.</summary>
    public static readonly DependencyProperty ChosenProperty = DependencyProperty.RegisterAttached(
        "Chosen", typeof(bool), typeof(Spoken), new PropertyMetadata(false, (element, args) => Describe(element, args.NewValue is true ? "Spoken.Chosen" : null)));

    public static string GetText(DependencyObject element) => (string)element.GetValue(TextProperty);

    public static void SetText(DependencyObject element, string value) => element.SetValue(TextProperty, value);

    public static bool? GetOpen(DependencyObject element) => (bool?)element.GetValue(OpenProperty);

    public static void SetOpen(DependencyObject element, bool? value) => element.SetValue(OpenProperty, value);

    public static bool GetChosen(DependencyObject element) => (bool)element.GetValue(ChosenProperty);

    public static void SetChosen(DependencyObject element, bool value) => element.SetValue(ChosenProperty, value);

    /// <summary>The cross in the library's text boxes has no name of its own.</summary>
    public static void WatchTextBoxes() => EventManager.RegisterClassHandler(typeof(Wpf.Ui.Controls.TextBox), UIElement.GotKeyboardFocusEvent,
        new System.Windows.Input.KeyboardFocusChangedEventHandler((sender, _) =>
        {
            if (((Wpf.Ui.Controls.TextBox)sender).Template?.FindName("ClearButton", (FrameworkElement)sender) is FrameworkElement cross)
            {
                cross.SetBinding(AutomationProperties.NameProperty, new Binding("[Spoken.Clear]") { Source = Localizer.Instance });
            }
        }));

    public static void Say(UIElement element, string text)
    {
        if (text.Length > 0 && element.IsVisible && AutomationPeer.ListenerExists(AutomationEvents.Notification))
        {
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseNotificationEvent(
                AutomationNotificationKind.Other, AutomationNotificationProcessing.All, text, "Lumenox");
        }
    }

    private static void OnTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs args)
    {
        var text = args.NewValue as string ?? string.Empty;
        if (element is UIElement shown && WithoutDigits(text) != WithoutDigits(args.OldValue as string ?? string.Empty))
        {
            Say(shown, text);
        }
    }

    private static string WithoutDigits(string text) => string.Concat(text.Where(letter => !char.IsDigit(letter)));

    private static void Describe(DependencyObject element, string? key)
    {
        if (key is null)
        {
            element.ClearValue(AutomationProperties.ItemStatusProperty);
        }
        else
        {
            BindingOperations.SetBinding(element, AutomationProperties.ItemStatusProperty, new Binding($"[{key}]") { Source = Localizer.Instance });
        }
    }
}

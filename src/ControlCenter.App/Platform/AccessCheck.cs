using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;

namespace ControlCenter.App.Platform;

/// <summary>Part of the smoke run: everything on screen must have a name for a screen reader and show where the keyboard is.</summary>
public static class AccessCheck
{
    public static IEnumerable<string> Problems(UIElement root)
    {
        foreach (var element in Elements(root).Where(element => element.Focusable && element.IsEnabled && (element as FrameworkElement)?.Name != "PART_ContentHost"))
        {
            var place = $"{element.GetType().Name} '{(element as FrameworkElement)?.Name}' in {(element as FrameworkElement)?.DataContext?.GetType().Name}";
            var name = UIElementAutomationPeer.CreatePeerForElement(element)?.GetName() ?? string.Empty;
            if (!name.Any(char.IsLetterOrDigit))
            {
                yield return "no name: " + place;
            }

            if (element is FrameworkElement { FocusVisualStyle: null })
            {
                yield return "no keyboard mark: " + place;
            }
        }

        if (UIElementAutomationPeer.CreatePeerForElement(root) is { } peer)
        {
            foreach (var spoken in Peers(peer).Where(item => item.IsContentElement()))
            {
                // Icons are letters of a symbol font, which would be read as nonsense.
                if (spoken.GetName().Any(letter => char.GetUnicodeCategory(letter) == System.Globalization.UnicodeCategory.PrivateUse))
                {
                    yield return $"icon read as text: {(spoken as UIElementAutomationPeer)?.Owner.GetType().Name}";
                }
            }
        }
    }

    /// <summary>Presses Tab until it comes round again. Names every stop, and what was never reached.</summary>
    public static (IReadOnlyList<string> Stops, IReadOnlyList<string> Missed) TabOrder(UIElement root)
    {
        var stops = new List<string>();
        var seen = new HashSet<IInputElement>();
        root.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        while (Keyboard.FocusedElement is UIElement focused && seen.Add(focused) && stops.Count < 400)
        {
            stops.Add(Describe(focused));
            focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }

        // Without the keyboard, on a locked screen for example, nothing can be said.
        var missed = stops.Count == 0 ? [] : Elements(root)
            .Where(element => element.Focusable && element.IsEnabled && KeyboardNavigation.GetIsTabStop(element) && !seen.Contains(element)
                && element is System.Windows.Controls.Control { Name: not "PART_ContentHost", TemplatedParent: null })
            .Select(Describe).Distinct().ToList();
        return (stops, missed);
    }

    /// <summary>Presses a key the way the window gets it, without touching the real keyboard.</summary>
    public static void Press(UIElement target, Key key)
    {
        if (PresentationSource.FromVisual(target) is { } source)
        {
            target.RaiseEvent(new System.Windows.Input.KeyEventArgs(Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = UIElement.PreviewKeyDownEvent });
        }
    }

    private static string Describe(UIElement element) => $"{element.GetType().Name} {UIElementAutomationPeer.CreatePeerForElement(element)?.GetName()}";

    /// <summary>What Tab and the arrow keys can reach.</summary>
    private static IEnumerable<UIElement> Elements(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is UIElement { IsVisible: false })
            {
                continue;
            }

            if (child is UIElement element)
            {
                yield return element;
            }

            foreach (var inner in Elements(child))
            {
                yield return inner;
            }
        }
    }

    private static IEnumerable<AutomationPeer> Peers(AutomationPeer parent)
    {
        foreach (var child in parent.GetChildren() ?? [])
        {
            yield return child;
            foreach (var inner in Peers(child))
            {
                yield return inner;
            }
        }
    }
}

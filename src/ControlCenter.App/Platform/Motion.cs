using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace ControlCenter.App.Platform;

/// <summary>A short fade and rise for things that appear on screen.</summary>
public static class Motion
{
    private static readonly Duration Length = new(TimeSpan.FromMilliseconds(180));

    /// <summary>Plays the entrance each time the element becomes visible.</summary>
    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached(
        "Enter", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEnterChanged));

    /// <summary>Set for screenshots, which must not catch a page half way in.</summary>
    public static bool Disabled { get; set; }

    public static bool GetEnter(DependencyObject element) => (bool)element.GetValue(EnterProperty);

    public static void SetEnter(DependencyObject element, bool value) => element.SetValue(EnterProperty, value);

    public static void Play(FrameworkElement element)
    {
        // Windows has a switch for people who do not want things moving; follow it.
        if (Disabled || !SystemParameters.ClientAreaAnimation)
        {
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, Length) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
        slide.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, Length) { EasingFunction = ease, FillBehavior = FillBehavior.Stop });
    }

    private static void OnEnterChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement element)
        {
            return;
        }

        element.IsVisibleChanged -= OnVisibleChanged;
        if (args.NewValue is true)
        {
            element.IsVisibleChanged += OnVisibleChanged;
        }
    }

    private static void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs args)
    {
        if (args.NewValue is true)
        {
            Play((FrameworkElement)sender);
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ControlCenter.Core.Settings;
using ControlCenter.Presentation;
using Button = System.Windows.Controls.Button;

namespace ControlCenter.App.Platform;

/// <summary>Everything that moves on screen, in one place, so one switch can still it.</summary>
public static class Motion
{
    private static readonly IEasingFunction Settle = new QuarticEase { EasingMode = EasingMode.EaseOut };
    private static string _mode = AnimationModes.System;
    private static bool _disabled;

    /// <summary>Plays the entrance each time the element becomes visible.</summary>
    public static readonly DependencyProperty EnterProperty = DependencyProperty.RegisterAttached(
        "Enter", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnEnterChanged));

    /// <summary>For the rows of a list: they arrive one shortly after the other.</summary>
    public static readonly DependencyProperty RowProperty = DependencyProperty.RegisterAttached(
        "Row", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnRowChanged));

    /// <summary>A part of a page that opens and closes, such as the details of a row.</summary>
    public static readonly DependencyProperty OpenProperty = DependencyProperty.RegisterAttached(
        "Open", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnOpenChanged));

    /// <summary>The value of a bar between 0 and 100, which grows to its new length.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(double), typeof(Motion), new PropertyMetadata(0d, OnFillChanged));

    /// <summary>A quarter turn for the arrow of an open row.</summary>
    public static readonly DependencyProperty TurnedProperty = DependencyProperty.RegisterAttached(
        "Turned", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnTurnedChanged));

    static Motion()
    {
        SystemParameters.StaticPropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
            {
                Changed?.Invoke();
            }
        };
    }

    /// <summary>The switch was turned, here or in Windows.</summary>
    public static event Action? Changed;

    /// <summary>Set for screenshots, which must not catch a page half way in.</summary>
    public static bool Disabled
    {
        get => _disabled;
        set
        {
            _disabled = value;
            Changed?.Invoke();
        }
    }

    public static string Mode
    {
        get => _mode;
        set
        {
            _mode = value;
            Changed?.Invoke();
        }
    }

    // Windows has a switch for people who do not want things moving; it counts until they choose otherwise here.
    // Without a graphics card the processor would have to draw every picture, so there it also takes a choice.
    public static bool IsOn => !_disabled && (_mode == AnimationModes.On
        || (_mode == AnimationModes.System && SystemParameters.ClientAreaAnimation && RenderCapability.Tier >> 16 > 0));

    public static bool GetEnter(DependencyObject element) => (bool)element.GetValue(EnterProperty);

    public static void SetEnter(DependencyObject element, bool value) => element.SetValue(EnterProperty, value);

    public static bool GetRow(DependencyObject element) => (bool)element.GetValue(RowProperty);

    public static void SetRow(DependencyObject element, bool value) => element.SetValue(RowProperty, value);

    public static bool GetOpen(DependencyObject element) => (bool)element.GetValue(OpenProperty);

    public static void SetOpen(DependencyObject element, bool value) => element.SetValue(OpenProperty, value);

    public static double GetFill(DependencyObject element) => (double)element.GetValue(FillProperty);

    public static void SetFill(DependencyObject element, double value) => element.SetValue(FillProperty, value);

    public static bool GetTurned(DependencyObject element) => (bool)element.GetValue(TurnedProperty);

    public static void SetTurned(DependencyObject element, bool value) => element.SetValue(TurnedProperty, value);

    /// <summary>Buttons give way a little while they are held down.</summary>
    public static void WatchButtons()
    {
        EventManager.RegisterClassHandler(typeof(Button), UIElement.PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((sender, _) => Press((Button)sender, 0.96, 80)));
        EventManager.RegisterClassHandler(typeof(Button), UIElement.LostMouseCaptureEvent,
            new System.Windows.Input.MouseEventHandler((sender, _) => Press((Button)sender, 1, 140)));
    }

    public static void Play(FrameworkElement element, int delay = 0, double distance = 10, double milliseconds = 260)
    {
        if (!IsOn)
        {
            return;
        }

        var slide = new TranslateTransform();
        element.RenderTransform = slide;
        element.BeginAnimation(UIElement.OpacityProperty, From(0, 1, milliseconds, delay));
        slide.BeginAnimation(TranslateTransform.YProperty, From(distance, 0, milliseconds, delay));
    }

    /// <summary>Moves a number to its new value, or sets it at once when things stand still.</summary>
    public static void To(IAnimatable target, DependencyProperty property, double value, double milliseconds)
    {
        if (IsOn)
        {
            target.BeginAnimation(property, new DoubleAnimation(value, Time(milliseconds)) { EasingFunction = Settle });
        }
        else
        {
            target.BeginAnimation(property, null);
            ((DependencyObject)target).SetValue(property, value);
        }
    }

    private static DoubleAnimationUsingKeyFrames From(double from, double to, double milliseconds, int delay)
    {
        var start = TimeSpan.FromMilliseconds(delay);
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(start)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(start + TimeSpan.FromMilliseconds(milliseconds)), Settle));
        return animation;
    }

    private static Duration Time(double milliseconds) => new(TimeSpan.FromMilliseconds(milliseconds));

    private static void Press(Button button, double size, double milliseconds)
    {
        if (!IsOn || button.RenderTransform is not (ScaleTransform or MatrixTransform { Matrix.IsIdentity: true }))
        {
            return;
        }

        if (button.RenderTransform is not ScaleTransform { IsFrozen: false } scale)
        {
            button.RenderTransform = scale = new ScaleTransform();
            button.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        }

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(size, Time(milliseconds)) { EasingFunction = Settle });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(size, Time(milliseconds)) { EasingFunction = Settle });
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

    private static void OnRowChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is FrameworkElement element && args.NewValue is true)
        {
            element.Loaded += OnRowLoaded;
        }
    }

    private static void OnRowLoaded(object sender, RoutedEventArgs args)
    {
        var element = (FrameworkElement)sender;
        element.Loaded -= OnRowLoaded;
        DependencyObject? container = element;
        while (container is not null and not ContentPresenter)
        {
            container = VisualTreeHelper.GetParent(container);
        }

        var place = container is null ? 0 : ItemsControl.ItemsControlFromItemContainer(container)?.ItemContainerGenerator.IndexFromContainer(container) ?? 0;
        // Rows below the edge of the window do not keep anybody waiting.
        Play(element, Math.Clamp(place, 0, 12) * 28, 8);
    }

    private static void OnOpenChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not FrameworkElement element)
        {
            return;
        }

        var open = args.NewValue is true;
        element.BeginAnimation(FrameworkElement.HeightProperty, null);
        if (!IsOn || !element.IsLoaded)
        {
            element.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        element.Visibility = Visibility.Visible;
        element.Height = double.NaN;
        element.ClipToBounds = true;
        var width = (VisualTreeHelper.GetParent(element) as FrameworkElement)?.ActualWidth ?? double.PositiveInfinity;
        element.Measure(new System.Windows.Size(Math.Max(0, width - element.Margin.Left - element.Margin.Right), double.PositiveInfinity));
        var full = element.DesiredSize.Height - element.Margin.Top - element.Margin.Bottom;
        var animation = new DoubleAnimation(open ? 0 : full, open ? full : 0, Time(260)) { EasingFunction = Settle, FillBehavior = FillBehavior.Stop };
        animation.Completed += (_, _) =>
        {
            if (GetOpen(element) == open)
            {
                element.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        element.BeginAnimation(FrameworkElement.HeightProperty, animation);
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(open ? 0 : 1, open ? 1 : 0, Time(220)) { FillBehavior = FillBehavior.Stop });
    }

    private static void OnFillChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is System.Windows.Controls.Primitives.RangeBase bar)
        {
            To(bar, System.Windows.Controls.Primitives.RangeBase.ValueProperty, (double)args.NewValue, 350);
        }
    }

    private static void OnTurnedChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not UIElement element)
        {
            return;
        }

        if (element.RenderTransform is not RotateTransform turn)
        {
            element.RenderTransform = turn = new RotateTransform();
            element.RenderTransformOrigin = new System.Windows.Point(0.5, 0.5);
        }

        To(turn, RotateTransform.AngleProperty, args.NewValue is true ? 180 : 0, 220);
    }
}

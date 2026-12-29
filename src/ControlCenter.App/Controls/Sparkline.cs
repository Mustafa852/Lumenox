using System.Windows;
using System.Windows.Media;
using Point = System.Windows.Point;
using Brush = System.Windows.Media.Brush;
using Pen = System.Windows.Media.Pen;

namespace ControlCenter.App.Controls;

/// <summary>A small history chart. The newest value sits at the right edge.</summary>
public sealed class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IReadOnlyList<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>The value at the top edge; 0 scales to the largest value shown.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty = DependencyProperty.Register(
        nameof(Stroke), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const int Capacity = 60;

    public IReadOnlyList<double>? Values
    {
        get => (IReadOnlyList<double>?)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public double Maximum
    {
        get => (double)GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public Brush? Stroke
    {
        get => (Brush?)GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var values = Values;
        if (values is null || values.Count < 2 || ActualWidth <= 0 || ActualHeight <= 4 || Stroke is null)
        {
            return;
        }

        var maximum = Maximum > 0 ? Maximum : Math.Max(1, values.Max() * 1.15);
        var step = ActualWidth / (Capacity - 1);
        var start = ActualWidth - step * (values.Count - 1);
        Point At(int index) => new(
            start + step * index,
            ActualHeight - 2 - Math.Clamp(values[index] / maximum, 0, 1) * (ActualHeight - 4));

        var line = new StreamGeometry();
        var area = new StreamGeometry();
        using (var stroke = line.Open())
        using (var fill = area.Open())
        {
            stroke.BeginFigure(At(0), isFilled: false, isClosed: false);
            fill.BeginFigure(new Point(start, ActualHeight), isFilled: true, isClosed: true);
            fill.LineTo(At(0), isStroked: false, isSmoothJoin: false);
            for (var i = 1; i < values.Count; i++)
            {
                stroke.LineTo(At(i), isStroked: true, isSmoothJoin: true);
                fill.LineTo(At(i), isStroked: false, isSmoothJoin: false);
            }

            fill.LineTo(new Point(ActualWidth, ActualHeight), isStroked: false, isSmoothJoin: false);
        }

        line.Freeze();
        area.Freeze();
        var tint = Stroke.Clone();
        tint.Opacity = 0.13;
        drawing.DrawGeometry(tint, null, area);
        drawing.DrawGeometry(null, new Pen(Stroke, 1.8) { LineJoin = PenLineJoin.Round }, line);
    }
}

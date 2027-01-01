using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using ControlCenter.App.Controls;
using ControlCenter.App.Platform;
using ControlCenter.Presentation;
using ControlCenter.Presentation.Pages;
using Binding = System.Windows.Data.Binding;
using Button = System.Windows.Controls.Button;
using Point = System.Windows.Point;

namespace ControlCenter.App.Views;

/// <summary>The four figures around the computer, each tied to its part by a line.</summary>
public partial class HomeLabels : System.Windows.Controls.UserControl
{
    // Where a label stands, seen from the part it belongs to.
    private static readonly (StagePart Part, double X, double Y)[] Places =
    [
        (StagePart.Processor, -215, -118), (StagePart.Memory, 70, -96), (StagePart.Graphics, -186, 172), (StagePart.Disk, 62, 118)
    ];

    private readonly List<(Button Label, Polyline Line, Ellipse End)> _labels = [];
    private Stage? _stage;
    private Func<Rect> _taken = () => Rect.Empty;

    public HomeLabels() => InitializeComponent();

    /// <param name="taken">The part of the window the list of the page fills.</param>
    public void Attach(Stage stage, DashboardViewModel page, Func<Rect> taken)
    {
        _taken = taken;
        _stage = stage;
        foreach (var (part, _, _) in Places)
        {
            var figure = page.Figures.Single(item => item.Part == part);
            var line = new Polyline { StrokeThickness = 1.5, IsHitTestVisible = false };
            var end = new Ellipse { Width = 7, Height = 7, IsHitTestVisible = false };
            foreach (var shape in new Shape[] { line, end })
            {
                shape.DataContext = figure;
                shape.SetResourceReference(shape is Polyline ? Shape.StrokeProperty : Shape.FillProperty, "App.Leader");
            }

            var label = new Button
            {
                Style = (Style)FindResource("Button.Ghost"), DataContext = figure, Command = figure.OpenCommand,
                Content = figure, ContentTemplate = (DataTemplate)Resources["Label"], Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0)
            };
            label.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(HomeFigure.Spoken)));
            label.SizeChanged += (_, _) => Place();
            Area.Children.Add(line);
            Area.Children.Add(end);
            Area.Children.Add(label);
            _labels.Add((label, line, end));
        }

        Opacity = 0;
        IsHitTestVisible = false;
        // Neither the keyboard nor a screen reader may find them on another page.
        Area.Visibility = Visibility.Hidden;
        stage.Placed += Place;
        stage.IsVisibleChanged += (_, _) => Place();
    }

    private void Place()
    {
        var shown = _stage is { IsSettled: true, IsVisible: true, State.Scene: StageScene.Home };
        if (shown != IsHitTestVisible)
        {
            IsHitTestVisible = shown;
            Motion.To(this, OpacityProperty, shown ? 1 : 0, shown ? 320 : 120);
            Area.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
        }

        if (!shown)
        {
            return;
        }

        var unit = _stage!.Unit;
        var list = _taken();
        for (var i = 0; i < Places.Length; i++)
        {
            var (part, x, y) = Places[i];
            var (label, line, end) = _labels[i];
            var at = _stage.PlaceOf(part);
            var isLeft = x < 0;
            // The button has some padding around its text.
            var left = Math.Clamp(at.X + x * unit - 8, 0, Math.Max(0, ActualWidth - label.ActualWidth - 8));
            var top = Math.Clamp(at.Y + y * unit - 6, 0, Math.Max(0, ActualHeight - label.ActualHeight - 8));
            if (new Rect(left, top, label.ActualWidth, label.ActualHeight).IntersectsWith(list))
            {
                // In a small window it moves up, above the list.
                top = Math.Max(0, list.Top - label.ActualHeight - 8);
            }

            Canvas.SetLeft(label, left);
            Canvas.SetTop(label, top);
            var start = new Point(isLeft ? left + label.ActualWidth + 2 : left - 2, top + 24);
            var bend = new Point(at.X + (isLeft ? -1 : 1) * Math.Min(18, Math.Abs(at.X - start.X) * 0.4), start.Y);
            line.Points = new PointCollection { start, bend, at };
            Canvas.SetLeft(end, at.X - 3.5);
            Canvas.SetTop(end, at.Y - 3.5);
        }
    }
}

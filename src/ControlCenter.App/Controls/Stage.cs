using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ControlCenter.App.Platform;
using ControlCenter.Presentation;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace ControlCenter.App.Controls;

/// <summary>
/// The computer behind the pages, drawn from simple boxes seen at an angle. What stands still is drawn once
/// and kept; only what moves is drawn again. Nothing moves while the window is not in front.
/// </summary>
public sealed class Stage : FrameworkElement
{
    private const double Side = 0.8660254;
    private const double Board = 12;
    private static readonly TimeSpan Calm = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan Lively = TimeSpan.FromMilliseconds(15);

    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(
        nameof(State), typeof(StageState), typeof(Stage), new PropertyMetadata(null, OnStateChanged));

    /// <summary>The window colour; tells light from dark.</summary>
    public static readonly DependencyProperty GroundProperty = DependencyProperty.Register(
        nameof(Ground), typeof(Brush), typeof(Stage), new PropertyMetadata(null, OnLookChanged));

    public static readonly DependencyProperty LampProperty = DependencyProperty.Register(
        nameof(Lamp), typeof(Brush), typeof(Stage), new PropertyMetadata(null, OnLookChanged));

    /// <summary>Where the page ends and the drawing may begin.</summary>
    public static readonly DependencyProperty PageEdgeProperty = DependencyProperty.Register(
        nameof(PageEdge), typeof(double), typeof(Stage), new PropertyMetadata(0d, OnLookChanged));

    // Centre of the view in the drawing, and how large a unit is.
    private static readonly Dictionary<StageScene, (double X, double Y, double Z, double Zoom)> Views = new()
    {
        [StageScene.Home] = (6.1, 6.2, 0.3, 1),
        [StageScene.Processes] = (40.5, 5.5, 1, 0.77),
        [StageScene.Cleaner] = (10.1, 9.3, 0.8, 1.95),
        [StageScene.Network] = (2.6, -9, 0, 0.66),
        [StageScene.Repair] = (6, 6, 0.3, 0.62)
    };

    private static readonly Dictionary<StagePart, (Point3 At, double From, double To)> Parts = new()
    {
        [StagePart.Ports] = (new(2.4, 1, 2), 0.8, 4.2),
        [StagePart.Processor] = (new(5.1, 4.6, 2.1), 3.6, 6.6),
        [StagePart.Graphics] = (new(5, 8.6, 1.8), 1, 8.9),
        [StagePart.Board] = (new(7.2, 10.6, 0.9), 6.5, 7.9),
        [StagePart.Memory] = (new(9.1, 4.6, 2.2), 8.2, 10),
        [StagePart.Disk] = (new(10.3, 9.8, 0.9), 9.4, 11.2)
    };

    private static readonly (Point[] Path, double Speed)[] Traces =
    [
        ([new(6.4, 4.6), new(8.2, 4.6)], 0.58),
        ([new(4.4, 6.1), new(4.4, 7.7)], 0.36),
        ([new(5.8, 6.1), new(5.8, 7), new(10.2, 7), new(10.2, 8.1)], 0.27),
        ([new(3.6, 3.6), new(2.4, 3.6), new(2.4, 1.6)], 0.22),
        ([new(7.2, 10.6), new(9.4, 10.6)], 0.18),
        ([new(5.2, 9.6), new(5.2, 10.9), new(6.5, 10.9)], 0.16)
    ];

    private static readonly (double X, double Y, double Radius, double Turn)[] Fans =
        [(5.1, 4.6, 1.18, 200), (2.5, 8.6, 0.68, 130), (4.95, 8.6, 0.68, 130), (7.4, 8.6, 0.68, 130)];

    private static readonly double[] Stations = [-4.4, -9, -13.6];

    private readonly VisualCollection _layers;
    private readonly DrawingVisual _ground = new();
    private readonly DrawingVisual _light = new();
    private readonly DrawingVisual _parts = new();
    private readonly DrawingVisual _moving = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private readonly Dictionary<int, double> _leaving = [];
    private readonly Dictionary<StagePart, double> _marked = [];
    private readonly Dictionary<string, (double Height, StageTower Tower)> _towers = [];

    private Palette _look = Palette.Dark;
    private (double X, double Y, double Z, double Scale, double Left, double Top) _view;
    private (double X, double Y, double Z, double Scale, double Left, double Top) _goal;
    private StageScene _shown;
    private double _clock;
    private double _born = double.NaN;
    private double _scan = -1;
    private double _sent;
    private double _nextLeave;
    private int _left;
    private long _last;
    private bool _stale = true;
    private Window? _window;

    /// <summary>For the picture test, whose window is not always in front.</summary>
    public static bool MovesInBackground { get; set; }

    private bool IsBehind => _window is { IsActive: false } && !MovesInBackground;

    public Stage()
    {
        // Before anything that makes WPF ask for the layers.
        _layers = new VisualCollection(this) { _ground, _light, _parts, _moving };
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timer.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Wake();
        SizeChanged += (_, _) => Aim(jump: true);
        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window is not null)
            {
                _window.Activated += OnWindowChanged;
                _window.Deactivated += OnWindowChanged;
            }

            Motion.Changed += Wake;
            Wake();
        };
        Unloaded += (_, _) =>
        {
            if (_window is not null)
            {
                _window.Activated -= OnWindowChanged;
                _window.Deactivated -= OnWindowChanged;
            }

            Motion.Changed -= Wake;
            _timer.Stop();
        };
    }

    /// <summary>The view came to rest or moved, so labels next to parts have to follow.</summary>
    public event Action? Placed;

    public StageState? State
    {
        get => (StageState?)GetValue(StateProperty);
        set => SetValue(StateProperty, value);
    }

    public Brush? Ground
    {
        get => (Brush?)GetValue(GroundProperty);
        set => SetValue(GroundProperty, value);
    }

    public Brush? Lamp
    {
        get => (Brush?)GetValue(LampProperty);
        set => SetValue(LampProperty, value);
    }

    public double PageEdge
    {
        get => (double)GetValue(PageEdgeProperty);
        set => SetValue(PageEdgeProperty, value);
    }

    /// <summary>True once the computer is built and the view stands still.</summary>
    public bool IsSettled => _shown == State?.Scene && Near(_view, _goal) && !IsBuilding;

    public double Unit => Math.Min(ActualWidth / 1240, ActualHeight / 800);

    protected override int VisualChildrenCount => _layers.Count;

    private bool IsBuilding => _clock - _born < 1.7;

    private bool IsMoving => IsBuilding || !Near(_view, _goal) || _leaving.Count > 0 || State is { Packet: not null } or { Scan: not null }
        || _left < (State?.Cleared ?? 0) || _marked.Values.Any(start => _clock - start < 0.4);

    public Point PlaceOf(StagePart part) => Project(Parts[part].At);

    protected override Visual GetVisualChild(int index) => _layers[index];

    private static void OnStateChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var stage = (Stage)target;
        if (args.OldValue is StageState old)
        {
            old.Changed -= stage.OnContentChanged;
        }

        if (args.NewValue is StageState state)
        {
            state.Changed += stage.OnContentChanged;
        }

        stage.OnContentChanged();
    }

    private static void OnLookChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var stage = (Stage)target;
        if (stage.Ground is SolidColorBrush ground)
        {
            var lamp = (stage.Lamp as SolidColorBrush)?.Color ?? Colors.Gold;
            stage._look = (ground.Color.R < 128 ? Palette.Dark : Palette.Light).With(lamp);
        }

        stage.Aim(jump: args.Property == PageEdgeProperty);
    }

    private void OnWindowChanged(object? sender, EventArgs args) => Wake();

    private void OnContentChanged()
    {
        if (State is not { } state)
        {
            return;
        }

        if (state.Cleared == 0)
        {
            _leaving.Clear();
            _left = 0;
        }

        foreach (var part in _marked.Keys.Where(part => !state.Marks.ContainsKey(part)).ToArray())
        {
            _marked.Remove(part);
        }

        foreach (var part in state.Marks.Keys)
        {
            _marked.TryAdd(part, _clock);
        }

        Aim(jump: !Motion.IsOn || _shown == StageScene.None);
    }

    private void Aim(bool jump)
    {
        if (State is not { } state || ActualWidth <= 0)
        {
            return;
        }

        if (state.Scene != StageScene.None && Views.TryGetValue(state.Scene, out var view))
        {
            var home = state.Scene == StageScene.Home;
            _goal = (view.X, view.Y, view.Z, 31 * Unit * view.Zoom,
                home ? ActualWidth - 380 * Math.Max(Unit, 0.9) : (PageEdge + ActualWidth) / 2,
                ActualHeight * (state.Scene == StageScene.Cleaner ? 0.55 : 0.51));
            if (jump)
            {
                _view = _goal;
            }
        }

        _shown = state.Scene;
        _stale = true;
        Wake();
    }

    /// <summary>Starts the clock if something has to be drawn, and stops it otherwise.</summary>
    private void Wake()
    {
        if (!IsLoaded || !IsVisible || State is not { Scene: not StageScene.None })
        {
            _timer.Stop();
            return;
        }

        if (!Motion.IsOn)
        {
            _timer.Stop();
            Rest();
            return;
        }

        if (double.IsNaN(_born))
        {
            _born = _clock;
        }

        if (IsBehind && !IsMoving)
        {
            _timer.Stop();
            Draw();
            return;
        }

        if (!_timer.IsEnabled)
        {
            _last = System.Diagnostics.Stopwatch.GetTimestamp();
            _timer.Interval = Lively;
            _timer.Start();
        }
    }

    /// <summary>The finished picture, for people who do not want things to move.</summary>
    private void Rest()
    {
        _born = _clock - 10;
        _view = _goal;
        _leaving.Clear();
        _left = State!.Cleared;
        _scan = State.Scan is { } part ? Middle(part) : -1;
        _towers.Clear();
        foreach (var tower in State.Towers)
        {
            _towers[tower.Name] = (HeightOf(tower), tower);
        }

        foreach (var key in _marked.Keys.ToArray())
        {
            _marked[key] = _clock - 10;
        }

        _stale = true;
        Draw();
    }

    private void Step()
    {
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        var passed = Math.Min(0.05, System.Diagnostics.Stopwatch.GetElapsedTime(_last, now).TotalSeconds);
        _last = now;
        _clock += passed;
        var state = State!;

        var ease = 1 - Math.Exp(-passed * 6.5);
        if (!Near(_view, _goal))
        {
            _view = (Glide(_view.X, _goal.X, ease), Glide(_view.Y, _goal.Y, ease), Glide(_view.Z, _goal.Z, ease),
                Glide(_view.Scale, _goal.Scale, ease), Glide(_view.Left, _goal.Left, ease), Glide(_view.Top, _goal.Top, ease));
            if (Near(_view, _goal))
            {
                _view = _goal;
            }

            _stale = true;
        }

        // Blocks follow what was really deleted, one after the other.
        while (_left < state.Cleared && _clock >= _nextLeave)
        {
            _leaving[_left++] = _clock;
            _nextLeave = Math.Max(_nextLeave, _clock - 0.05) + 0.028;
            _stale = true;
        }

        foreach (var (index, start) in _leaving.ToArray())
        {
            if (_clock - start > 0.55)
            {
                _leaving.Remove(index);
            }
        }

        _scan = state.Scan is { } part ? _scan < 0 ? 0 : Glide(_scan, Middle(part), 1 - Math.Exp(-passed * 3.2)) : -1;
        _sent = state.Packet is null ? 0 : _sent + passed;
        _stale |= IsBuilding || _scan >= 0 || state.Packet is not null || Grow(state, ease);
        Draw();

        _timer.Interval = IsMoving ? Lively : Calm;
        if (IsBehind && !IsMoving)
        {
            _timer.Stop();
        }
    }

    /// <summary>Towers grow and sink to what their program holds now; those of closed programs sink away.</summary>
    private bool Grow(StageState state, double ease)
    {
        var changed = false;
        var shown = state.Scene == StageScene.Processes ? state.Towers.ToDictionary(tower => tower.Name) : [];
        foreach (var name in _towers.Keys.Union(shown.Keys).ToArray())
        {
            var (height, last) = _towers.GetValueOrDefault(name);
            var tower = shown.GetValueOrDefault(name);
            var goal = tower is null ? 0 : HeightOf(tower);
            if (Math.Abs(height - goal) >= 0.004)
            {
                _towers[name] = (Glide(height, goal, ease * 0.7), tower ?? last);
                changed = true;
            }
            else if (tower is null)
            {
                changed |= _towers.Remove(name);
            }
            else if (tower != last)
            {
                _towers[name] = (goal, tower);
                changed = true;
            }
        }

        return changed;
    }

    private double HeightOf(StageTower tower) => 0.2 + 3.4 * tower.Size / Math.Max(1, State!.Towers.Max(other => other.Size));

    private void Draw()
    {
        if (_stale)
        {
            _stale = false;
            using (var ground = _ground.RenderOpen())
            {
                DrawGround(ground);
            }

            using (var parts = _parts.RenderOpen())
            {
                DrawParts(parts);
            }

            Placed?.Invoke();
        }

        using (var light = _light.RenderOpen())
        {
            DrawPulses(light);
        }

        using (var moving = _moving.RenderOpen())
        {
            DrawMoving(moving);
        }
    }

    private void DrawGround(DrawingContext drawing)
    {
        using (new Plane(drawing, Flat(-0.5)))
        {
            for (var i = -24; i <= 60; i += 2)
            {
                drawing.DrawLine(_look.Floor, new Point(i, -24), new Point(i, 40));
                if (i <= 40)
                {
                    drawing.DrawLine(_look.Floor, new Point(-24, i), new Point(60, i));
                }
            }
        }

        if (State!.Scene == StageScene.None)
        {
            return;
        }

        drawing.PushOpacity(Out((_clock - _born) / 0.8));
        using (new Plane(drawing, Flat(-0.5)))
        {
            drawing.DrawRoundedRectangle(_look.Shadow, null, new Rect(0.5, 0.9, 12.3, 12.3), 0.5, 0.5);
        }

        Box(drawing, 0, 0, -0.35, Board, Board, 0.35, _look.Plate);
        using (new Plane(drawing, Flat(0)))
        {
            foreach (var (path, _) in Traces)
            {
                foreach (var offset in new[] { -0.16, 0.16 })
                {
                    for (var i = 1; i < path.Length; i++)
                    {
                        drawing.DrawLine(_look.Trace, new Point(path[i - 1].X + offset, path[i - 1].Y + offset), new Point(path[i].X + offset, path[i].Y + offset));
                    }
                }
            }

            foreach (var hole in new[] { new Point(0.5, 0.5), new Point(11.5, 0.5), new Point(0.5, 11.5), new Point(11.5, 11.5) })
            {
                drawing.DrawEllipse(_look.Trace.Brush, null, hole, 0.2, 0.2);
            }
        }

        drawing.Pop();
    }

    private void DrawPulses(DrawingContext drawing)
    {
        if (!Motion.IsOn || IsBuilding)
        {
            return;
        }

        for (var i = 0; i < Traces.Length; i++)
        {
            for (var k = 0; k < 2; k++)
            {
                var at = Along(Traces[i].Path, (_clock * Traces[i].Speed + k / 2d + i * 0.17) % 1);
                Glow(drawing, Project(new Point3(at.X, at.Y, 0.02)), _view.Scale * 0.34);
            }
        }
    }

    private void DrawParts(DrawingContext drawing)
    {
        var state = State!;
        DrawNetwork(drawing, state);

        Part(drawing, 0, lift =>
        {
            Shade(drawing, 0.8, 0.4, 3.4, 1.5);
            Box(drawing, 0.8, 0.4, lift, 3.4, 1.5, 1.5, Lit(_look.Case, StagePart.Ports));
            using (new Plane(drawing, Front(1.9)))
            {
                for (var i = 0; i < 3; i++)
                {
                    drawing.DrawRectangle(_look.Metal[1], null, new Rect(1.05 + i * 1.05, -lift - 1.1, 0.8, 0.65));
                }
            }
        });
        Part(drawing, 1, lift =>
        {
            for (var i = 0; i < 5; i++)
            {
                Box(drawing, 5 + i * 0.62, 1.1, lift, 0.36, 0.36, 0.6, _look.Case);
            }
        });
        Part(drawing, 2, lift =>
        {
            Shade(drawing, 3.6, 3.1, 3, 3);
            Box(drawing, 3.6, 3.1, lift, 3, 3, 0.35, _look.Metal);
            Box(drawing, 3.75, 3.25, lift + 0.35, 2.7, 2.7, 1.35, Lit(_look.Case, StagePart.Processor));
            using (new Plane(drawing, Front(5.95)))
            {
                for (var i = 1; i < 6; i++)
                {
                    drawing.DrawRectangle(_look.Case[2], null, new Rect(3.75, -lift - 0.35 - i * 0.22, 2.7, 0.06));
                }
            }
        });
        for (var i = 0; i < 4; i++)
        {
            var x = 8.2 + i * 0.55;
            var filled = i % 2 == 0;
            Part(drawing, 3 + i * 0.5, lift =>
            {
                Box(drawing, x, 2.3, lift, 0.3, 4.6, filled ? 0.25 : 0.18, _look.Metal);
                if (!filled)
                {
                    return;
                }

                Box(drawing, x, 2.35, lift + 0.25, 0.3, 4.5, 1.45, Lit(_look.Case, StagePart.Memory));
                using (new Plane(drawing, Flat(lift + 1.705)))
                {
                    drawing.DrawRoundedRectangle(_look.Case[1], null, new Rect(x + 0.07, 2.5, 0.16, 4.2), 0.08, 0.08);
                    var used = state.Memory >= 80 ? _look.Warning : _look.Lamp;
                    drawing.DrawRoundedRectangle(used, null, new Rect(x + 0.07, 2.5, 0.16, 4.2 * Math.Clamp(state.Memory / 100, 0.04, 1)), 0.08, 0.08);
                }
            });
        }

        Part(drawing, 5, lift =>
        {
            Shade(drawing, 1, 7.7, 8, 1.8);
            Box(drawing, 1, 7.7, lift + 0.1, 7.9, 1.8, 1.05, Lit(_look.Case, StagePart.Graphics));
            using (new Plane(drawing, Flat(lift + 1.155)))
            {
                drawing.DrawRoundedRectangle(_look.Case[1], null, new Rect(1.25, 7.85, 7.4, 1.5), 0.25, 0.25);
            }
        });
        Part(drawing, 6, lift =>
        {
            Shade(drawing, 6.5, 10, 1.4, 1.3);
            Box(drawing, 6.5, 10, lift, 1.4, 1.3, 0.4, Lit(_look.Case, StagePart.Board));
            Shade(drawing, 9.4, 8.05, 1.75, 3.4);
            Box(drawing, 9.4, 8.05, lift, 1.75, 3.4, 0.3, Lit(_look.Metal, StagePart.Disk));
        });
        DrawBlocks(drawing, state);
        DrawTowers(drawing);
    }

    private void DrawBlocks(DrawingContext drawing, StageState state)
    {
        var gone = Order(state.Blocks);
        for (var i = 0; i < state.Blocks.Count; i++)
        {
            var left = gone.IndexOf(i) is >= 0 and var place && place < _left;
            if (left)
            {
                continue;
            }

            var (x, y, z) = Spot(i);
            var shown = Out((_clock - _born - 1 - i * 0.008) / 0.4) * (state.Blocks[i].IsSelected ? 1 : 0.28);
            if (shown > 0.01)
            {
                drawing.PushOpacity(shown);
                Box(drawing, x, y, z, 0.4, 0.38, 0.36, _look.Of(state.Blocks[i].Group));
                drawing.Pop();
            }
        }
    }

    /// <summary>The selected blocks in the order in which they go: list by list, each from the top.</summary>
    private static List<int> Order(IReadOnlyList<StageBlock> blocks) => Enumerable.Range(0, blocks.Count)
        .Where(i => blocks[i].IsSelected).OrderBy(i => blocks[i].Group).ThenByDescending(i => i).ToList();

    private static (double X, double Y, double Z) Spot(int index) =>
        (9.56 + index % 21 % 3 * 0.52, 8.2 + index % 21 / 3 * 0.45, 0.32 + index / 21 * 0.42);

    private void DrawTowers(DrawingContext drawing)
    {
        var seen = Math.Clamp(1 - Math.Abs(_view.X - Views[StageScene.Processes].X) / 9, 0, 1);
        if (seen < 0.02)
        {
            return;
        }

        drawing.PushOpacity(seen);
        using (new Plane(drawing, Flat(-0.5)))
        {
            drawing.DrawRoundedRectangle(_look.Shadow, null, new Rect(36.3, 1.5, 9, 9), 0.4, 0.4);
        }

        Box(drawing, 36, 1, -0.35, 9, 9, 0.35, _look.Plate);
        foreach (var (height, tower) in _towers.Values.OrderBy(entry => entry.Tower.Slot))
        {
            var (x, y) = (36.8 + tower.Slot % 3 * 2.75, 1.7 + tower.Slot / 3 * 2.75);
            if (height < 0.02)
            {
                continue;
            }

            Shade(drawing, x, y, 2, 2);
            Box(drawing, x, y, 0, 2, 2, height, tower.IsHighlighted ? _look.Bright : _look.Of(tower.Slot));
            var letter = Text(tower.Letter, 1, Ink, FontWeights.Bold);
            using (new Plane(drawing, Flat(height)))
            {
                drawing.DrawText(letter, new Point(x + 1 - letter.Width / 2, y + 1 - letter.Height / 2));
            }
        }

        drawing.Pop();
    }

    private void DrawNetwork(DrawingContext drawing, StageState state)
    {
        var seen = Math.Clamp(1 - Math.Abs(_view.Y - Views[StageScene.Network].Y) / 9, 0, 1);
        if (seen < 0.02)
        {
            return;
        }

        drawing.PushOpacity(seen);
        using (new Plane(drawing, Flat(-0.5)))
        {
            drawing.DrawLine(new Pen(_look.Trace.Brush, 0.22), new Point(2.6, 0.6), new Point(2.6, Stations[^1]));
        }

        for (var i = Stations.Length - 1; i >= 0; i--)
        {
            var y = Stations[i];
            using (new Plane(drawing, Flat(-0.49)))
            {
                drawing.DrawRoundedRectangle(_look.Shadow, null, new Rect(1.75, y - 0.75, 2.1, 1.9), 0.2, 0.2);
            }

            var faces = state.Packet == i && Trip(out var near) is >= 0 && near ? _look.Bright : _look.Case;
            switch (i)
            {
                case 0:
                    Box(drawing, 1.6, y - 0.7, -0.5, 2, 1.4, 0.5, faces);
                    Box(drawing, 1.8, y - 0.6, 0, 0.14, 0.14, 1.3, _look.Case);
                    Box(drawing, 3.22, y - 0.6, 0, 0.14, 0.14, 1.3, _look.Case);
                    break;
                case 1:
                    Box(drawing, 1.9, y - 0.7, -0.5, 1.4, 1.4, 1.5, faces);
                    Box(drawing, 2.35, y - 0.25, 1, 0.5, 0.5, 0.7, _look.Case);
                    break;
                default:
                    for (var k = 0; k < 3; k++)
                    {
                        Box(drawing, 1.65, y - 0.75, -0.5 + k * 0.68, 1.9, 1.5, 0.56, faces);
                        Glow(drawing, Project(new Point3(2, y + 0.75, -0.2 + k * 0.68)), _view.Scale * 0.22);
                    }

                    break;
            }

            if (i < state.Hops.Count)
            {
                var at = Project(new Point3(3.9, y + 0.4, -0.5));
                drawing.DrawText(Text(state.Hops[i].Name, 13.5, _look.Ink, FontWeights.SemiBold), new Point(at.X + 10, at.Y - 8));
                if (state.Hops[i].Result is { } result)
                {
                    drawing.DrawText(Text(result, 19, _look.Lamp, FontWeights.Bold), new Point(at.X + 10, at.Y + 9));
                }
            }
        }

        drawing.Pop();
    }

    /// <summary>How far the packet is, there and back again, for as long as the answer takes.</summary>
    private double Trip(out bool near)
    {
        var turn = _sent / 1.1 % 1;
        near = turn is > 0.4 and < 0.75;
        var way = turn < 0.5 ? turn * 2 : 2 - turn * 2;
        return way * way * (3 - 2 * way);
    }

    private void DrawMoving(DrawingContext drawing)
    {
        var state = State!;
        for (var i = 0; i < Fans.Length; i++)
        {
            var (x, y, radius, turn) = Fans[i];
            Part(drawing, i == 0 ? 2 : 5, lift =>
            {
                using (new Plane(drawing, Flat(lift + (i == 0 ? 1.71 : 1.165))))
                {
                    drawing.DrawEllipse(_look.Metal[1], null, new Point(x, y), radius, radius);
                    drawing.PushTransform(new RotateTransform(Motion.IsOn ? _clock * turn % 360 : 20, x, y));
                    drawing.PushTransform(new MatrixTransform(radius, 0, 0, radius, x, y));
                    drawing.DrawGeometry(_look.Metal[0], null, Blades);
                    drawing.Pop();
                    drawing.Pop();
                    drawing.DrawEllipse(_look.Case[1], null, new Point(x, y), radius * 0.27, radius * 0.27);
                    drawing.DrawEllipse(null, _look.Ring, new Point(x, y), radius, radius);
                }
            });
        }

        var order = _leaving.Count > 0 ? Order(state.Blocks) : [];
        foreach (var (place, start) in _leaving)
        {
            if (place >= order.Count)
            {
                continue;
            }

            var way = (_clock - start) / 0.55;
            var (x, y, z) = Spot(order[place]);
            drawing.PushOpacity(Math.Clamp(1 - way, 0, 1));
            Box(drawing, x, y, z + way * way * 3.4, 0.4, 0.38, 0.36, _look.Of(state.Blocks[order[place]].Group));
            drawing.Pop();
        }

        if (_scan >= 0)
        {
            using (new Plane(drawing, new MatrixTransform(-Side * _view.Scale, 0.5 * _view.Scale, 0, -_view.Scale, Project(new Point3(_scan, 0, 0)).X, Project(new Point3(_scan, 0, 0)).Y)))
            {
                drawing.DrawRectangle(_look.Sheet, null, new Rect(0, 0, Board, 3.1));
            }

            drawing.DrawLine(new Pen(_look.Lamp, 2.5), Project(new Point3(_scan, 0, 0)), Project(new Point3(_scan, Board, 0)));
        }

        if (state.Scene == StageScene.Repair)
        {
            foreach (var (part, good) in state.Marks)
            {
                var shown = Out((_clock - _marked.GetValueOrDefault(part)) / 0.3);
                var at = PlaceOf(part) - new Vector(0, 16 - (1 - shown) * 8);
                drawing.PushOpacity(shown);
                drawing.DrawEllipse(good ? Good : Bad, null, at, 11, 11);
                if (good)
                {
                    drawing.DrawLine(Sign, at + new Vector(-4.5, 0.2), at + new Vector(-1.2, 3.6));
                    drawing.DrawLine(Sign, at + new Vector(-1.2, 3.6), at + new Vector(4.8, -3.6));
                }
                else
                {
                    drawing.DrawLine(Sign, at + new Vector(0, -5), at + new Vector(0, 1));
                    drawing.DrawLine(Sign, at + new Vector(0, 4.8), at + new Vector(0, 5));
                }

                drawing.Pop();
            }
        }

        if (state is { Scene: StageScene.Network, Packet: { } hop } && hop < Stations.Length)
        {
            var at = Project(new Point3(2.6, 0.6 + (Stations[hop] - 0.6) * Trip(out _), -0.35));
            Glow(drawing, at, _view.Scale * 0.95);
            Glow(drawing, at, _view.Scale * 0.4);
        }
    }

    /// <summary>Parts fall into place one after the other when the window opens for the first time.</summary>
    private void Part(DrawingContext drawing, double turn, Action<double> draw)
    {
        var shown = Out((_clock - _born - 0.15 - turn * 0.11) / 0.75);
        if (shown <= 0)
        {
            return;
        }

        if (shown >= 0.999)
        {
            draw(0);
            return;
        }

        drawing.PushOpacity(shown);
        draw((1 - shown) * 3.2);
        drawing.Pop();
    }

    private Brush[] Lit(Brush[] faces, StagePart part) =>
        _scan >= Parts[part].From - 0.3 && _scan <= Parts[part].To + 0.3 ? _look.Bright : faces;

    private void Shade(DrawingContext drawing, double x, double y, double width, double depth)
    {
        using (new Plane(drawing, Flat(0.01)))
        {
            drawing.DrawRoundedRectangle(_look.Shadow, null, new Rect(x + 0.14, y + 0.2, width + 0.16, depth + 0.16), 0.15, 0.15);
        }
    }

    /// <summary>The three sides of a box that can be seen: top, front and right.</summary>
    private void Box(DrawingContext drawing, double x, double y, double z, double width, double depth, double height, Brush[] faces)
    {
        var (backTop, rightTop, frontTop, leftTop) = (
            Project(new Point3(x, y, z + height)), Project(new Point3(x + width, y, z + height)),
            Project(new Point3(x + width, y + depth, z + height)), Project(new Point3(x, y + depth, z + height)));
        var down = new Vector(0, height * _view.Scale);
        // The outline first, so no thin line of the ground shows between two sides.
        Fill(drawing, faces[1], backTop, rightTop, rightTop + down, frontTop + down, leftTop + down, leftTop);
        Fill(drawing, faces[2], rightTop, rightTop + down, frontTop + down, frontTop);
        Fill(drawing, faces[0], backTop, rightTop, frontTop, leftTop);
    }

    private static void Fill(DrawingContext drawing, Brush brush, params Point[] corners)
    {
        var shape = new StreamGeometry();
        using (var open = shape.Open())
        {
            open.BeginFigure(corners[0], isFilled: true, isClosed: true);
            for (var i = 1; i < corners.Length; i++)
            {
                open.LineTo(corners[i], isStroked: false, isSmoothJoin: false);
            }
        }

        shape.Freeze();
        drawing.DrawGeometry(brush, null, shape);
    }

    private void Glow(DrawingContext drawing, Point at, double radius) => drawing.DrawEllipse(_look.Glow, null, at, radius, radius);

    private Point Project(Point3 at) => new(
        _view.Left + (at.X - _view.X - (at.Y - _view.Y)) * Side * _view.Scale,
        _view.Top + (at.X - _view.X + (at.Y - _view.Y)) * 0.5 * _view.Scale - (at.Z - _view.Z) * _view.Scale);

    /// <summary>A surface to draw on from above.</summary>
    private MatrixTransform Flat(double z)
    {
        var origin = Project(new Point3(0, 0, z));
        return new MatrixTransform(Side * _view.Scale, 0.5 * _view.Scale, -Side * _view.Scale, 0.5 * _view.Scale, origin.X, origin.Y);
    }

    /// <summary>A surface to draw on from the front; down is positive.</summary>
    private MatrixTransform Front(double y)
    {
        var origin = Project(new Point3(0, y, 0));
        return new MatrixTransform(Side * _view.Scale, 0.5 * _view.Scale, 0, _view.Scale, origin.X, origin.Y);
    }

    private FormattedText Text(string text, double size, Brush brush, FontWeight weight) => new(
        text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(Face, FontStyles.Normal, weight, FontStretches.Normal), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static double Middle(StagePart part) => (Parts[part].From + Parts[part].To) / 2;

    private static double Out(double way) => 1 - Math.Pow(1 - Math.Clamp(way, 0, 1), 4);

    private static double Glide(double from, double to, double ease) => from + (to - from) * ease;

    private static bool Near((double X, double Y, double Z, double Scale, double Left, double Top) a, (double X, double Y, double Z, double Scale, double Left, double Top) b) =>
        Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Z - b.Z) < 0.01 && Math.Abs(a.Scale - b.Scale) < 0.05
        && Math.Abs(a.Left - b.Left) + Math.Abs(a.Top - b.Top) < 0.5;

    private static Point Along(Point[] path, double way)
    {
        var lengths = path.Zip(path.Skip(1), (a, b) => (b - a).Length).ToArray();
        var left = way * lengths.Sum();
        for (var i = 0; i < lengths.Length; i++)
        {
            if (left <= lengths[i])
            {
                return path[i] + (path[i + 1] - path[i]) * (left / lengths[i]);
            }

            left -= lengths[i];
        }

        return path[^1];
    }

    private static readonly System.Windows.Media.FontFamily Face = new("Segoe UI Variable Display, Segoe UI");
    private static readonly Brush Ink = Solid("#D21C1F42");
    private static readonly Brush Good = Solid("#7BE3B4");
    private static readonly Brush Bad = Solid("#FFAF66");
    private static readonly Pen Sign = Line(Solid("#15302A"), 2.4);

    private static readonly Geometry Blades = MakeBlades();

    private static Geometry MakeBlades()
    {
        var blade = Geometry.Parse("M0.2,0 Q0.62,-0.1 0.9,0.26 L0.78,0.52 Q0.5,0.2 0.12,0.2 Z");
        var group = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var i = 0; i < 7; i++)
        {
            var copy = blade.Clone();
            copy.Transform = new RotateTransform(i * 360d / 7);
            group.Children.Add(copy);
        }

        group.Freeze();
        return group;
    }

    private static SolidColorBrush Solid(string color) => Solid((Color)ColorConverter.ConvertFromString(color));

    private static SolidColorBrush Solid(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen Line(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private readonly record struct Point3(double X, double Y, double Z);

    /// <summary>Draws on a tilted surface until it is disposed.</summary>
    private readonly struct Plane : IDisposable
    {
        private readonly DrawingContext _drawing;

        public Plane(DrawingContext drawing, Transform surface)
        {
            surface.Freeze();
            _drawing = drawing;
            drawing.PushTransform(surface);
        }

        public void Dispose() => _drawing.Pop();
    }

    private sealed class Palette
    {
        private static readonly Brush[][] Groups = StageState.Colors.Select(Faces).ToArray();

        public static readonly Palette Dark = new()
        {
            Plate = [Solid("#3A3F78"), Solid("#2A2E5C"), Solid("#222650")],
            Case = [Solid("#F0F2FF"), Solid("#B3B9E6"), Solid("#8990CB")],
            Metal = [Solid("#2A2D58"), Solid("#1F2246"), Solid("#181A38")],
            Trace = Line(Solid("#525896"), 0.09),
            Floor = Line(Solid("#12A0AAFF"), 0.03),
            Shadow = Solid("#5708091E"),
            Ink = Solid("#F3F4FF")
        };

        public static readonly Palette Light = new()
        {
            Plate = [Solid("#FFFFFF"), Solid("#C6CCEE"), Solid("#AEB5E0")],
            Case = [Solid("#FBFBFF"), Solid("#CDD3F2"), Solid("#B2B9E4")],
            Metal = [Solid("#4A508C"), Solid("#3A3F74"), Solid("#30356A")],
            Trace = Line(Solid("#D5DAF3"), 0.09),
            Floor = Line(Solid("#103C4696"), 0.03),
            Shadow = Solid("#29323A82"),
            Ink = Solid("#1C1F42")
        };

        public required Brush[] Plate { get; init; }
        public required Brush[] Case { get; init; }
        public required Brush[] Metal { get; init; }
        public required Pen Trace { get; init; }
        public required Pen Floor { get; init; }
        public required Brush Shadow { get; init; }
        public required Brush Ink { get; init; }
        public Brush Lamp { get; private init; } = Solid("#FFDF6B");
        public Brush Warning { get; } = Solid("#FFAF66");
        public Pen Ring { get; private init; } = Line(Solid("#FFDF6B"), 0.07);
        public Brush Glow { get; private init; } = Halo((Color)ColorConverter.ConvertFromString("#FFDF6B"));
        public Brush Sheet { get; private init; } = Curtain((Color)ColorConverter.ConvertFromString("#FFDF6B"));
        public Brush[] Bright { get; } = [Solid("#FFF7CF"), Solid("#FFE08A"), Solid("#E9BE5A")];

        public Brush[] Of(int group) => Groups[group % Groups.Length];

        public Palette With(Color lamp) => new()
        {
            Plate = Plate, Case = Case, Metal = Metal, Trace = Trace, Floor = Floor, Shadow = Shadow, Ink = Ink,
            Lamp = Solid(lamp), Ring = Line(Solid(lamp), 0.07), Glow = Halo(lamp), Sheet = Curtain(lamp)
        };

        private static Brush[] Faces(string color)
        {
            var top = (Color)ColorConverter.ConvertFromString(color);
            Color Darker(double by) => Color.FromRgb((byte)(top.R * by), (byte)(top.G * by), (byte)(top.B * by));
            return [Solid(top), Solid(Darker(0.78)), Solid(Darker(0.6))];
        }

        private static Brush Halo(Color color)
        {
            var brush = new RadialGradientBrush(
            [
                new GradientStop(Color.FromArgb(242, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(102, color.R, color.G, color.B), 0.28),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1)
            ]);
            brush.Freeze();
            return brush;
        }

        /// <summary>Bright at the board, fading upwards.</summary>
        private static Brush Curtain(Color color)
        {
            var brush = new LinearGradientBrush(Color.FromArgb(128, color.R, color.G, color.B), Color.FromArgb(0, color.R, color.G, color.B), 90);
            brush.Freeze();
            return brush;
        }
    }
}

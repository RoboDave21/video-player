using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Luma;
/// <summary>
/// One slider for volume, equalizer, picture and sync: click or drag anywhere, track grows on hover, double-click resets.
/// It draws itself, so horizontal and vertical versions stay identical.
/// </summary>
public class LumaSlider : Slider
{
    /// <summary>Value the coloured part starts from (for example 0 dB); defaults to the minimum.</summary>
    public double Origin { get; set; } = double.NaN;
    /// <summary>Small mark on the track, for example at 100 % volume. Values above it are drawn in the warning colour.</summary>
    public double Mark { get; set; } = double.NaN;
    public double ResetValue { get; set; } = double.NaN;
    /// <summary>White instead of gold, for a slider next to the timeline.</summary>
    public bool Quiet { get; set; }
    protected virtual double TrackThickness => 4;
    protected virtual double ThumbRadius => 6.5;
    protected double Grow => (double)GetValue(GrowProperty);
    protected bool Dragging { get; private set; }

    private static readonly DependencyProperty GrowProperty = DependencyProperty.Register(nameof(Grow), typeof(double), typeof(LumaSlider), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public LumaSlider()
    {
        MinWidth = 24; MinHeight = 24;
        Focusable = true;
        MouseEnter += (_, _) => Animate();
        MouseLeave += (_, _) => Animate();
        IsEnabledChanged += (_, _) => InvalidateVisual();
    }
    private void Animate() => BeginAnimation(GrowProperty, new DoubleAnimation(IsMouseOver || Dragging ? 1 : 0, TimeSpan.FromMilliseconds(130)) { EasingFunction = new CubicEase() });
    protected override void OnValueChanged(double oldValue, double newValue) { base.OnValueChanged(oldValue, newValue); InvalidateVisual(); }

    protected bool Vertical => Orientation == Orientation.Vertical;
    protected double Length => Math.Max(1, (Vertical ? ActualHeight : ActualWidth) - ThumbRadius * 2);
    protected double Offset(double value) => ThumbRadius + Length * Math.Clamp((value - Minimum) / Math.Max(1e-9, Maximum - Minimum), 0, 1);
    internal double ValueAt(Point point)
    {
        double ratio = Math.Clamp(((Vertical ? ActualHeight - point.Y : point.X) - ThumbRadius) / Length, 0, 1);
        return Minimum + ratio * (Maximum - Minimum);
    }

    // Slider has a handler of its own that only takes the focus and marks the click as done, so the first click on a slider without the focus would be
    // lost in OnMouseLeftButtonDown. A handler of this class comes before it.
    static LumaSlider() => EventManager.RegisterClassHandler(typeof(LumaSlider), Mouse.MouseDownEvent, new MouseButtonEventHandler((sender, e) => { if (e.ChangedButton == MouseButton.Left) ((LumaSlider)sender).Press(e); }));
    private void Press(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        if (e.ClickCount == 2 && !double.IsNaN(ResetValue)) { Value = ResetValue; return; }
        Dragging = true;
        CaptureMouse();
        DragStarted();
        DragTo(ValueAt(e.GetPosition(this)));
        Animate();
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Dragging) return;
        DragTo(ValueAt(e.GetPosition(this)));
        e.Handled = true;
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        DragTo(ValueAt(e.GetPosition(this)));
        e.Handled = true;
        ReleaseMouseCapture();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (!Dragging) return;
        Dragging = false;
        DragEnded();
        Animate();
    }
    protected virtual void DragStarted() { }
    protected virtual void DragTo(double value) => Value = IsSnapToTickEnabled && TickFrequency > 0 ? Math.Round(value / TickFrequency) * TickFrequency : value;
    protected virtual void DragEnded() { }

    protected Rect Bar(double from, double to, double thickness)
    {
        if (from > to) (from, to) = (to, from);
        return Vertical
            ? new Rect(ActualWidth / 2 - thickness / 2, ActualHeight - to, thickness, Math.Max(0, to - from))
            : new Rect(from, ActualHeight / 2 - thickness / 2, Math.Max(0, to - from), thickness);
    }
    protected static void Fill(DrawingContext dc, Brush brush, Rect rect) { if (rect is { Width: > 0, Height: > 0 }) { double r = Math.Min(rect.Width, rect.Height) / 2; dc.DrawRoundedRectangle(brush, null, rect, r, r); } }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // the full height reacts to the mouse
        if (!IsEnabled) dc.PushOpacity(.4);
        double thickness = TrackThickness + Grow * 1.5, start = Offset(Minimum), end = Offset(Maximum), value = Offset(Value), origin = double.IsNaN(Origin) ? start : Offset(Origin);
        Fill(dc, Ui.Brush("Track"), Bar(start - thickness / 2, end + thickness / 2, thickness));
        if (!double.IsNaN(Mark))
        {
            var mark = Bar(Offset(Mark) - 1, Offset(Mark) + 1, thickness + 7);
            dc.DrawRectangle(Ui.Brush("TextTertiary"), null, mark);
        }
        bool warm = !double.IsNaN(Mark) && Value > Mark;
        if (Math.Abs(value - origin) > .5) Fill(dc, Ui.Brush(Quiet ? "TextSecondary" : "Accent"), Bar(double.IsNaN(Origin) ? start - thickness / 2 : origin, warm ? Offset(Mark) : value, thickness));
        if (warm) Fill(dc, Ui.Brush("Warm"), Bar(Offset(Mark), value, thickness));
        double radius = ThumbRadius - 1.5 + Grow * 1.5;
        dc.DrawEllipse(Ui.Brush("Text"), null, Vertical ? new Point(ActualWidth / 2, ActualHeight - value) : new Point(value, ActualHeight / 2), radius, radius);
        if (!IsEnabled) dc.Pop();
    }
}

/// <summary>The video position (0 to 1): chapters split the bar, the A-B range is highlighted, hovering reports the time below the pointer.</summary>
public sealed class Timeline : LumaSlider
{
    public event Action? ScrubStarted, ScrubEnded;
    public event Action<double>? Scrubbed;
    /// <summary>Position under the pointer, or null once it has left.</summary>
    public event Action<double?>? Hovered;
    private double[] _marks = [];
    private double? _loopA, _loopB, _hover;
    public Timeline() { Minimum = 0; Maximum = 1; }
    protected override double TrackThickness => 4;
    protected override double ThumbRadius => 8;
    public double X(double position) => Offset(position);
    public void SetMarks(IEnumerable<double> positions)
    {
        var marks = positions.Where(p => p is > .002 and < .998).ToArray();
        if (marks.SequenceEqual(_marks)) return;
        _marks = marks;
        InvalidateVisual();
    }
    internal int MarkCount => _marks.Length;
    internal (double? A, double? B) Loop => (_loopA, _loopB);
    public void SetLoop(double? a, double? b)
    {
        if (_loopA == a && _loopB == b) return;
        (_loopA, _loopB) = (a, b);
        InvalidateVisual();
    }
    protected override void DragStarted() => ScrubStarted?.Invoke();
    protected override void DragTo(double value) { Scrubbed?.Invoke(value); Hover(value); }
    protected override void DragEnded() { ScrubEnded?.Invoke(); if (!IsMouseOver) Hover(null); }
    protected override void OnMouseMove(MouseEventArgs e) { if (!Dragging) Hover(ValueAt(e.GetPosition(this))); base.OnMouseMove(e); }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (!Dragging) Hover(null); }
    private void Hover(double? value) { _hover = value; InvalidateVisual(); Hovered?.Invoke(value); }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        double thickness = TrackThickness + Grow * 3, played = Offset(Value), hover = _hover is { } h ? Offset(h) : 0, edge = Offset(0);
        var beam = new LinearGradientBrush((Color)FindResource("BeamStart"), (Color)FindResource("BeamEnd"), new Point(edge, 0), new Point(Math.Max(edge + 1, played), 0)) { MappingMode = BrushMappingMode.Absolute };
        beam.Freeze();
        var ends = _marks.Append(1).ToArray();
        for (int i = 0; i < ends.Length; i++)
        {
            double left = i == 0 ? edge : Offset(ends[i - 1]) + 1.5, right = i == ends.Length - 1 ? Offset(1) : Offset(ends[i]) - 1.5;
            if (right <= left) continue;
            double size = thickness + (_hover is { } p && _marks.Length > 0 && Offset(p) >= left && Offset(p) < right ? 3 : 0);
            Fill(dc, Ui.Brush("Track"), Bar(left, right, size));
            if (IsEnabled && hover > left) Fill(dc, Ui.Brush("StrokeStrong"), Bar(left, Math.Min(right, hover), size));
            if (IsEnabled && played > left) Fill(dc, beam, Bar(left, Math.Min(right, played), size));
        }
        if (_loopA is { } a)
        {
            var cool = Ui.Brush("Cool");
            if (_loopB is { } b) { dc.PushOpacity(.55); dc.DrawRectangle(cool, null, Bar(Offset(a), Offset(b), thickness)); dc.Pop(); }
            foreach (var point in new[] { _loopA, _loopB }) if (point is { } x) Fill(dc, cool, Bar(Offset(x) - 1.5, Offset(x) + 1.5, thickness + 12));
        }
        if (IsEnabled) dc.DrawEllipse(Ui.Brush("Text"), null, new Point(played, ActualHeight / 2), 5 + Grow * 2, 5 + Grow * 2);
    }
}

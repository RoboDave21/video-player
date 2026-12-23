using System.Windows;
using System.Windows.Media;

namespace Luma;
/// <summary>Thin bar for the watched part; invisible at 0 and for finished videos.</summary>
public sealed class ProgressLine : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ProgressLine), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    /// <summary>Also draw the track at 0 and 1 (used where the line is a level, not a history).</summary>
    public bool Always { get; set; }
    protected override void OnRender(DrawingContext dc)
    {
        if (!Always && Value is <= 0 or >= 1) return;
        double r = ActualHeight / 2;
        dc.DrawRoundedRectangle(Ui.Brush(Always ? "Track" : "Scrim"), null, new Rect(RenderSize), r, r);
        double width = ActualWidth * Math.Clamp(Value, 0, 1);
        if (width > 0) dc.DrawRoundedRectangle(Ui.Brush("Accent"), null, new Rect(0, 0, Math.Max(ActualHeight, width), ActualHeight), r, r);
    }
}

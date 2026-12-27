using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Luma;
public enum GlyphKind { Back10, Forward10, Frame, Play, Pause, Previous, Next, AudioTrack, Repeat, RepeatOne, PreviousChapter, NextChapter }
/// <summary>Icons the system icon font does not have, drawn in the text colour of the button around them.</summary>
public sealed class Glyph : FrameworkElement
{
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Glyph), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(GlyphKind), typeof(Glyph), new FrameworkPropertyMetadata(GlyphKind.Back10, FrameworkPropertyMetadataOptions.AffectsRender));
    public GlyphKind Kind { get => (GlyphKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    private static readonly Geometry Ring = Geometry.Parse("M 20.8,13 A 8.8,8.8 0 1 1 12,4.2 L 13,4.2"), Head = Geometry.Parse("M 12.6,0.6 L 17.4,4.2 12.6,7.8 Z"), Loop = Geometry.Parse("M 2.6,11.6 V 10.4 A 4.6,4.6 0 0 1 7.2,5.8 H 20.6 M 17.4,2.6 L 20.8,5.8 17.4,9 M 21.4,12.4 V 13.6 A 4.6,4.6 0 0 1 16.8,18.2 H 3.4 M 6.6,15 L 3.2,18.2 6.6,21.4"),
        Chevrons = Geometry.Parse("M 3.4,5.8 L 9.4,12 3.4,18.2 M 10.4,5.8 L 16.4,12 10.4,18.2"),
        Big = Geometry.Parse("M 6.4,4.4 C 6.4,3.2 7.7,2.5 8.7,3.1 L 20.3,10.9 C 21.1,11.5 21.1,12.5 20.3,13.1 L 8.7,20.9 C 7.7,21.5 6.4,20.8 6.4,19.6 Z"), Outline = Geometry.Parse("M 4.6,5.8 L 14.6,12 4.6,18.2 Z");
    public Glyph() { Width = Height = 19; }
    protected override void OnRender(DrawingContext dc)
    {
        double scale = ActualWidth / 24;
        dc.PushTransform(new ScaleTransform(scale, scale));
        switch (Kind)
        {
            case GlyphKind.Frame:
                // The bar in front: the picture that stands still. Behind the triangle it would mean the next video.
                dc.DrawRoundedRectangle(Foreground, null, new Rect(3.9, 4.6, 1.9, 14.8), .9, .9);
                dc.PushTransform(new TranslateTransform(5, 0));
                dc.DrawGeometry(null, new Pen(Foreground, 1.8) { LineJoin = PenLineJoin.Round }, Outline);
                dc.Pop();
                break;
            case GlyphKind.Play:
                dc.DrawGeometry(Foreground, null, Big);
                break;
            case GlyphKind.Pause:
                dc.DrawRoundedRectangle(Foreground, null, new Rect(5.6, 4, 4.6, 16), 1.5, 1.5);
                dc.DrawRoundedRectangle(Foreground, null, new Rect(13.8, 4, 4.6, 16), 1.5, 1.5);
                break;
            case GlyphKind.AudioTrack:
                // The frame of the subtitle icon with a sound wave in place of the lines of text. No note: Luma is not a music player.
                dc.DrawRoundedRectangle(null, new Pen(Foreground, 1.4), new Rect(1.6, 3.9, 20.8, 16.2), 3.2, 3.2);
                foreach (var (x, height) in new[] { (6.6, 4.4), (10.2, 10), (13.8, 7), (17.4, 4.4) }) dc.DrawRoundedRectangle(Foreground, null, new Rect(x - .8, 12 - height / 2, 1.6, height), .8, .8);
                break;
            case GlyphKind.Repeat or GlyphKind.RepeatOne:
                // The one of the icon font is a third higher than its neighbours.
                dc.DrawGeometry(null, new Pen(Foreground, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Loop);
                if (Kind == GlyphKind.RepeatOne) Text(dc, "1", 9, 12);
                break;
            case GlyphKind.PreviousChapter or GlyphKind.NextChapter:
                if (Kind == GlyphKind.PreviousChapter) dc.PushTransform(new ScaleTransform(-1, 1, 12, 12));
                dc.DrawGeometry(null, new Pen(Foreground, 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, Chevrons);
                dc.DrawRoundedRectangle(Foreground, null, new Rect(19.2, 4.6, 1.9, 14.8), .9, .9);
                if (Kind == GlyphKind.PreviousChapter) dc.Pop();
                break;
            case GlyphKind.Previous or GlyphKind.Next:
                if (Kind == GlyphKind.Previous) dc.PushTransform(new ScaleTransform(-1, 1, 12, 12));
                dc.DrawGeometry(null, new Pen(Foreground, 1.8) { LineJoin = PenLineJoin.Round }, Outline);
                dc.DrawRoundedRectangle(Foreground, null, new Rect(18.2, 4.6, 1.9, 14.8), .9, .9);
                if (Kind == GlyphKind.Previous) dc.Pop();
                break;
            default:
                if (Kind == GlyphKind.Back10) dc.PushTransform(new ScaleTransform(-1, 1, 12, 12));
                dc.DrawGeometry(null, new Pen(Foreground, 1.7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, Ring);
                dc.DrawGeometry(Foreground, null, Head);
                if (Kind == GlyphKind.Back10) dc.Pop();
                Text(dc, "10", 8.6, 13);
                break;
        }
        dc.Pop();
    }
    private void Text(DrawingContext dc, string value, double size, double middle)
    {
        var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), size, Foreground, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(text, new Point(12 - text.Width / 2, middle - text.Height / 2));
    }
}

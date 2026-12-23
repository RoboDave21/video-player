using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Luma;
/// <summary>The app's mark: a glowing, curved cinema screen with a play triangle. The program icon is drawn from the same shapes.</summary>
public sealed class LumaMark : FrameworkElement
{
    private static readonly Brush Light = Frozen(new LinearGradientBrush(new GradientStopCollection { new(Color.FromRgb(0xD3, 0x3B, 0x2B), 0), new(Color.FromRgb(0xEE, 0x7A, 0x3A), .5), new(Color.FromRgb(0xFF, 0xCB, 0x6B), 1) }, new Point(4, 54), new Point(60, 10)) { MappingMode = BrushMappingMode.Absolute });
    private static readonly Brush Dark = Frozen(new SolidColorBrush(Color.FromRgb(0x17, 0x10, 0x0C)));
    // Rounded corners come from a round-jointed outline in the same brush.
    private static readonly Geometry Screen = Geometry.Parse("M 6,14.5 Q 32,19.5 58,14.5 L 58,49.5 Q 32,44.5 6,49.5 Z"), Play = Geometry.Parse("M 25.5,22.5 L 41.5,32 25.5,41.5 Z");
    private static T Frozen<T>(T value) where T : Freezable { value.Freeze(); return value; }
    public LumaMark() { Width = Height = 64; }
    protected override void OnRender(DrawingContext dc) => Draw(dc, ActualWidth, false);
    private static void Draw(DrawingContext dc, double size, bool tile)
    {
        dc.PushTransform(new ScaleTransform(size / 64, size / 64));
        if (tile)
        {
            var shape = new RectangleGeometry(new Rect(1, 1, 62, 62), 14, 14);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0x33, 0x27, 0x20), Color.FromRgb(0x0F, 0x0B, 0x09), 90), null, shape);
            dc.PushClip(shape);
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x90, 0xF0, 0x7A, 0x3A), Color.FromArgb(0, 0xF0, 0x7A, 0x3A)), null, new Point(32, 30), 36, 30);
            // The light of the screen on the floor.
            dc.PushOpacityMask(new LinearGradientBrush(Color.FromArgb(0x70, 0, 0, 0), Color.FromArgb(0, 0, 0, 0), 90));
            dc.DrawGeometry(Light, null, Geometry.Parse("M 13,49 Q 32,45.5 51,49 L 57,62 7,62 Z"));
            dc.Pop();
            dc.Pop();
            dc.PushTransform(new MatrixTransform(.74, 0, 0, .74, 32 - 32 * .74, 29 - 32 * .74));
        }
        dc.DrawGeometry(Light, Frozen(new Pen(Light, 9) { LineJoin = PenLineJoin.Round }), Screen);
        dc.DrawGeometry(Dark, Frozen(new Pen(Dark, 4) { LineJoin = PenLineJoin.Round }), Play);
        if (tile) dc.Pop();
        dc.Pop();
    }

    /// <summary>Developer tool (Luma.exe --make-icon Luma.ico): small sizes show only the screen, so that it stays readable in the taskbar.</summary>
    internal static void SaveIcon(string path)
    {
        var images = new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }.Select(size => (Size: size, Data: size < 256 ? Bitmap(Render(size)) : Png(Render(size)))).ToList();
        using var file = new BinaryWriter(File.Create(path));
        file.Write((short)0); file.Write((short)1); file.Write((short)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, data) in images)
        {
            file.Write((byte)size); file.Write((byte)size); file.Write((short)0); file.Write((short)1); file.Write((short)32); // 256 is written as 0
            file.Write(data.Length); file.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) file.Write(data);
    }
    /// <summary>The picture the installer shows while it copies the files.</summary>
    internal static void SaveSplash(string path)
    {
        const int width = 720, height = 440;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Ui.Brush("Stage"), null, new Rect(0, 0, width, height));
            dc.DrawEllipse(new RadialGradientBrush(Color.FromArgb(0x48, 0xF0, 0x7A, 0x3A), Color.FromArgb(0, 0xF0, 0x7A, 0x3A)), null, new Point(width / 2, 180), 330, 210);
            dc.PushTransform(new TranslateTransform(width / 2 - 72, 96));
            Draw(dc, 144, false);
            dc.Pop();
            var name = new FormattedText("Luma", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface((FontFamily)Application.Current.FindResource("DisplayFont"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 50, Ui.Brush("Text"), 1);
            dc.DrawText(name, new Point((width - name.Width) / 2, 272));
        }
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        File.WriteAllBytes(path, Png(image));
    }
    internal static BitmapSource Render(int size)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, size, size >= 64);
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        return image;
    }
    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }
    /// <summary>Classic icon format: header with doubled height, rows from bottom to top, then an empty mask.</summary>
    private static byte[] Bitmap(BitmapSource image)
    {
        int size = image.PixelWidth, row = size * 4, mask = (size + 31) / 32 * 4 * size;
        var pixels = new byte[row * size];
        new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, row, 0);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(40); writer.Write(size); writer.Write(size * 2); writer.Write((short)1); writer.Write((short)32); writer.Write(0); writer.Write(pixels.Length + mask);
        for (int i = 0; i < 4; i++) writer.Write(0);
        for (int y = size - 1; y >= 0; y--) writer.Write(pixels, y * row, row);
        writer.Write(new byte[mask]);
        return stream.ToArray();
    }
}

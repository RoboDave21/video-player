using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Luma;
/// <summary>A small window in Luma's own look, for the few moments without the main window: a failed start, and installing an update.</summary>
public sealed class NoticeWindow : Window
{
    /// <param name="button">Null shows a running bar instead; such a window closes with the program.</param>
    public NoticeWindow(string heading, string text, string? button)
    {
        Title = "Luma"; Width = 420; SizeToContent = SizeToContent.Height;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = true;
        Background = Ui.Brush("Surface"); Foreground = Ui.Brush("Text"); FontFamily = (System.Windows.Media.FontFamily)FindResource("TextFont"); FontSize = 13;
        Icon = LumaMark.Render(32);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (Application.Current.MainWindow is { IsVisible: true } main && main != this)
        {
            // Not an owned window: it stays when the main window hides.
            WindowStartupLocation = WindowStartupLocation.Manual;
            var area = main.WindowState == WindowState.Normal ? new Rect(main.Left, main.Top, main.ActualWidth, main.ActualHeight) : main.RestoreBounds;
            (Left, Top) = (area.X + (area.Width - Width) / 2, area.Y + (area.Height - 190) / 2);
        }
        _ = new WindowAppearance(this, () => false, () => null);
        var body = new StackPanel { Margin = new(24, 24, 24, 22) };
        body.SetResourceReference(LayoutTransformProperty, "UiTransform");
        var title = Parts.Text(heading, "Heading");
        title.FontSize = 17; title.TextWrapping = TextWrapping.Wrap; title.VerticalAlignment = VerticalAlignment.Center;
        var header = new DockPanel();
        header.Children.Add(new LumaMark { Width = 26, Height = 26, Margin = new(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Top });
        header.Children.Add(title);
        body.Children.Add(header);
        var note = Parts.Note(text);
        note.FontSize = 13; note.LineHeight = 19; note.Margin = new(40, 8, 0, 0);
        body.Children.Add(note);
        if (button is null)
        {
            var light = new Border { Width = 110, CornerRadius = new(1.5), Background = Ui.Brush("Accent"), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new System.Windows.Media.TranslateTransform() };
            body.Children.Add(new Border { Height = 3, CornerRadius = new(1.5), ClipToBounds = true, Background = Ui.Brush("Stroke"), Margin = new(40, 18, 0, 2), Child = light });
            light.RenderTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(-110, 340, TimeSpan.FromSeconds(1.3)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
        else
        {
            var close = Parts.Button(button, Close, "AccentButton");
            close.HorizontalAlignment = HorizontalAlignment.Right; close.MinWidth = 88; close.Margin = new(0, 20, 0, 0); close.IsDefault = close.IsCancel = true;
            body.Children.Add(close);
        }
        Content = body;
        MouseLeftButtonDown += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;

namespace Luma;
/// <summary>A small window in Luma's own look, for questions, a failed start, and installing an update.</summary>
public sealed class NoticeWindow : Window
{
    private int _answer;
    /// <summary>A question over the main window. Returns the number of the button; Escape is the last one.</summary>
    public static int Ask(Window owner, string heading, string text, params string[] buttons)
    {
        var window = new NoticeWindow(buttons, heading, text) { Owner = owner, ShowInTaskbar = false };
        window.ShowDialog();
        return window._answer;
    }
    /// <param name="button">Null shows a running bar instead; such a window closes with the program.</param>
    public NoticeWindow(string heading, string text, string? button) : this(button is null ? [] : [button], heading, text) { }
    internal NoticeWindow(string[] buttons, string heading, string text)
    {
        _answer = buttons.Length - 1;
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
        if (buttons.Length == 0)
        {
            var light = new Border { Width = 110, CornerRadius = new(1.5), Background = Ui.Brush("Accent"), HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new System.Windows.Media.TranslateTransform() };
            body.Children.Add(new Border { Height = 3, CornerRadius = new(1.5), ClipToBounds = true, Background = Ui.Brush("Stroke"), Margin = new(40, 18, 0, 2), Child = light });
            light.RenderTransform.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, new DoubleAnimation(-110, 340, TimeSpan.FromSeconds(1.3)) { RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } });
        }
        else
        {
            Width *= UiScale.Value;
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 20, 0, 0) };
            for (int i = 0; i < buttons.Length; i++)
            {
                int number = i;
                var choice = Parts.Button(buttons[i], () => { _answer = number; Close(); }, i == 0 ? "AccentButton" : null);
                choice.MinWidth = 88; choice.Margin = new(i == 0 ? 0 : 8, 0, 0, 0); choice.IsDefault = i == 0; choice.IsCancel = i == buttons.Length - 1;
                row.Children.Add(choice);
            }
            body.Children.Add(row);
        }
        Content = body;
        MouseLeftButtonDown += (_, _) => { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
    }
}

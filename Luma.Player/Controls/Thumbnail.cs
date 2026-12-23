using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Luma;
/// <summary>Preview picture of a video file. Only elements that are really on screen ask for one; scrolling past cancels the request.</summary>
public sealed class Thumbnail : Grid
{
    public static readonly DependencyProperty PathProperty = DependencyProperty.Register(nameof(Path), typeof(string), typeof(Thumbnail), new(null, (d, _) => ((Thumbnail)d).Load()));
    public string? Path { get => (string?)GetValue(PathProperty); set => SetValue(PathProperty, value); }
    private readonly Border _picture = new() { CornerRadius = new(8) };
    private readonly TextBlock _placeholder = new() { Text = "\uE714", FontSize = 22 };
    private CancellationTokenSource? _load;
    public Thumbnail()
    {
        Children.Add(new Border { CornerRadius = new(8), Background = Ui.Brush("Fill") });
        _placeholder.Style = (Style)Application.Current.FindResource("Icon");
        _placeholder.Foreground = Ui.Brush("TextTertiary");
        Children.Add(_placeholder);
        Children.Add(_picture);
        Loaded += (_, _) => { if (!HasPicture) Load(); };
        Unloaded += (_, _) => _load?.Cancel();
    }
    internal bool HasPicture => _picture.Background is not null;
    private async void Load()
    {
        _load?.Cancel();
        _picture.Background = null;
        _placeholder.Visibility = Visibility.Visible;
        if (Path is not { Length: > 0 } path || !IsLoaded) return;
        using var load = new CancellationTokenSource();
        _load = load;
        long started = Stopwatch.GetTimestamp();
        var image = await ShellThumbnails.GetAsync(path, 384, load.Token);
        if (ReferenceEquals(_load, load)) _load = null;
        if (load.IsCancellationRequested || image is null) return;
        _picture.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        _placeholder.Visibility = Visibility.Collapsed;
        if (Stopwatch.GetElapsedTime(started).TotalMilliseconds > 80) _picture.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        else _picture.BeginAnimation(OpacityProperty, null);
    }
}

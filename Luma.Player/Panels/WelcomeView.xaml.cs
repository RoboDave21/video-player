using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
/// <summary>Start screen: open button, drop target and the videos that were not watched to the end.</summary>
public partial class WelcomeView : UserControl
{
    private const int MaxCards = 4;
    private List<(string Path, PlaybackBookmark Mark)> _recent = [];
    private int _request;
    public event Action? OpenRequested, ClearRequested;
    public event Action<string>? VideoChosen, RemoveRequested;
    public WelcomeView()
    {
        InitializeComponent();
        OpenButton.Click += (_, _) => OpenRequested?.Invoke();
        ClearButton.Click += (_, _) => ClearRequested?.Invoke();
        SizeChanged += (_, _) => Arrange();
    }
    internal int CardCount => Recent.Visibility == Visibility.Visible ? Cards.Children.Count : 0;
    internal IReadOnlyList<string> RecentPaths => _recent.Select(r => r.Path).ToList();
    public void SetDropHighlight(bool on)
    {
        DropOutline.Stroke = Ui.Brush(on ? "Accent" : "StrokeStrong");
        DropOutline.Fill = Ui.Brush(on ? "AccentSoft" : "Surface");
    }
    public async Task Show(Preferences preferences)
    {
        int request = ++_request;
        var candidates = preferences.History ? preferences.Positions.OrderByDescending(p => p.Value.SavedTicks).Take(24).Select(p => (p.Key, p.Value)).ToList() : [];
        // Files may sit on a drive that is asleep or disconnected: check them away from the UI thread.
        var existing = await Task.Run(() => candidates.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Where(c => File.Exists(c.Key)).Take(MaxCards).ToList());
        if (request != _request) return;
        _recent = existing;
        Arrange(true);
    }
    private void Arrange(bool rebuild = false)
    {
        int count = Math.Min(_recent.Count, Math.Clamp((int)((ActualWidth / UiScale.Value - 64) / 180), 1, MaxCards));
        Recent.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!rebuild && count == Cards.Children.OfType<Button>().Count()) return;
        Cards.Children.Clear();
        Cards.Columns = Math.Max(count, Math.Clamp((int)((ActualWidth / UiScale.Value - 64) / 180), 1, MaxCards));
        foreach (var (path, mark) in _recent.Take(count)) Cards.Children.Add(Card(path, mark));
    }
    private Button Card(string path, PlaybackBookmark mark)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var picture = new Grid();
        picture.Children.Add(new Thumbnail { Path = path });
        if (mark.Length > 0) picture.Children.Add(new ProgressLine { Value = (double)mark.Time / mark.Length, Height = 4, VerticalAlignment = VerticalAlignment.Bottom, Margin = new(6, 0, 6, 6) });
        var remove = new Button { Style = (Style)FindResource("SmallIconButton"), Content = "\uE711", FontSize = 10, Width = 26, Height = 26, MinHeight = 0, Foreground = Brushes.White, Background = Ui.Brush("Scrim"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new(6), Opacity = 0 };
        Ui.Describe(remove, Loc.T("Remove from history", "Aus dem Verlauf entfernen"));
        remove.Click += (_, e) => { e.Handled = true; RemoveRequested?.Invoke(path); };
        picture.Children.Add(remove);
        picture.SizeChanged += (_, e) => picture.Height = Math.Round(e.NewSize.Width * 9 / 16);
        var body = new StackPanel();
        body.Children.Add(picture);
        body.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, LineHeight = 17, MaxHeight = 36, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new(3, 7, 3, 0) });
        long left = Math.Max(1, (long)Math.Ceiling((mark.Length - mark.Time) / 60000d));
        body.Children.Add(new TextBlock { Text = mark.Length > 0 ? Loc.T($"{left} min left", $"Noch {left} Min.") : Loc.T($"At {Ui.Time(mark.Time)}", $"Bei {Ui.Time(mark.Time)}"), Style = (Style)FindResource("Secondary"), Margin = new(3, 2, 3, 2) });
        var card = new Button { Style = (Style)FindResource("GhostButton"), Content = body, Padding = new(8), HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top, VerticalAlignment = VerticalAlignment.Top };
        Ui.SetRadius(card, new(14));
        card.ToolTip = path;
        System.Windows.Automation.AutomationProperties.SetName(card, name);
        card.Click += (_, _) => VideoChosen?.Invoke(path);
        card.MouseEnter += (_, _) => remove.Opacity = 1;
        card.MouseLeave += (_, _) => remove.Opacity = 0;
        remove.GotKeyboardFocus += (_, _) => remove.Opacity = 1;
        remove.LostKeyboardFocus += (_, _) => remove.Opacity = 0;
        return card;
    }
}

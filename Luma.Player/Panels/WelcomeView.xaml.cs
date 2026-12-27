using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Luma;
/// <summary>Start screen: open button, drop target, the videos that were not watched to the end and the playlists.</summary>
public partial class WelcomeView : UserControl
{
    private const int MaxCards = 4, MaxPlaylists = 6;
    private List<(string Path, PlaybackBookmark Mark)> _recent = [];
    private List<RecentPlaylist> _saved = [];
    private (string? Path, string Name, int Count, bool Unsaved)? _current;
    private int _request;
    private bool _showPlaylists = true;
    /// <summary>The playlist Luma has open, perhaps never saved.</summary>
    internal (string? Path, string Name, int Count, bool Unsaved)? Current { get => _current; set { if (_current == value) return; _current = value; ArrangePlaylists(); } }
    public event Action? OpenRequested, ClearRequested, PlaylistRequested;
    public event Action<string>? VideoChosen, RemoveRequested, PlaylistRemoved;
    /// <summary>Null is the one Luma has open.</summary>
    public event Action<string?>? PlaylistChosen;
    public WelcomeView()
    {
        InitializeComponent();
        OpenButton.Click += (_, _) => OpenRequested?.Invoke();
        PlaylistButton.Click += (_, _) => PlaylistRequested?.Invoke();
        ClearButton.Click += (_, _) => ClearRequested?.Invoke();
        SizeChanged += (_, _) => { Arrange(); ArrangePlaylists(); };
    }
    internal int CardCount => Recent.Visibility == Visibility.Visible ? Cards.Children.Count : 0;
    internal int PlaylistCardCount => PlaylistCards.Children.Count;
    internal IReadOnlyList<string> RecentPaths => _recent.Select(r => r.Path).ToList();
    public void SetDropHighlight(bool on)
    {
        DropOutline.Stroke = Ui.Brush(on ? "Accent" : "StrokeStrong");
        DropOutline.Fill = Ui.Brush(on ? "AccentSoft" : "Surface");
    }
    public async Task Show(Preferences preferences)
    {
        int request = ++_request;
        var candidates = preferences.History ? preferences.Positions.Where(p => !p.Value.Hidden).OrderByDescending(p => p.Value.SavedTicks).Take(24).Select(p => (p.Key, p.Value)).ToList() : [];
        // Files may sit on a drive that is asleep or disconnected: check them away from the UI thread.
        var lists = preferences.Playlists.ToList();
        var (existing, saved) = await Task.Run(() => (candidates.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Where(c => File.Exists(c.Key)).Take(MaxCards).ToList(), lists.AsParallel().AsOrdered().WithDegreeOfParallelism(8).Where(p => File.Exists(p.Path)).ToList()));
        if (request != _request) return;
        (_recent, _saved, _showPlaylists) = (existing, saved, preferences.ShowPlaylists);
        Arrange(true);
        ArrangePlaylists();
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
    private void ArrangePlaylists()
    {
        PlaylistCards.Children.Clear();
        // Two rows are enough here; the menu of the playlist has the others.
        int columns = Math.Clamp((int)((ActualWidth / UiScale.Value - 64) / 250), 1, 3);
        if (_current is { } open) PlaylistCards.Children.Add(PlaylistCard(null, open.Path, open.Name, open.Count, open.Unsaved));
        foreach (var list in _saved.Where(p => !string.Equals(p.Path, _current?.Path, StringComparison.OrdinalIgnoreCase)).Take(Math.Min(MaxPlaylists, columns * 2) - PlaylistCards.Children.Count)) PlaylistCards.Children.Add(PlaylistCard(list.Path, list.Path, Path.GetFileNameWithoutExtension(list.Path), list.Count, false));
        PlaylistCards.Columns = columns;
        Playlists.Visibility = _showPlaylists && PlaylistCards.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private Button PlaylistCard(string? chosen, string? path, string name, int count, bool unsaved)
    {
        var icon = new Border { Width = 38, Height = 38, CornerRadius = new(9), Background = Ui.Brush("Fill"), Child = new TextBlock { Style = (Style)FindResource("Icon"), Text = "\uE8FD", FontSize = 15, Foreground = Ui.Brush("TextSecondary") } };
        var texts = new StackPanel { Margin = new(11, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        texts.Children.Add(new TextBlock { Text = Loc.T(count == 1 ? "1 video" : $"{count} videos", count == 1 ? "1 Video" : $"{count} Videos") + (unsaved ? "  ·  " + Loc.T("not saved", "ungespeichert") : ""), Style = (Style)FindResource("Secondary"), Margin = new(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        var body = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        body.Children.Add(icon);
        var card = new Button { Style = (Style)FindResource("GhostButton"), Content = body, Padding = new(7), Margin = new(4, 2, 4, 2), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        Ui.SetRadius(card, new(12));
        card.ToolTip = path ?? Loc.T("Your playlist, not saved as a file yet", "Deine Playlist, noch nicht als Datei gespeichert");
        System.Windows.Automation.AutomationProperties.SetName(card, "Playlist " + name);
        card.Click += (_, _) => PlaylistChosen?.Invoke(chosen);
        if (chosen is not null)
        {
            var remove = new Button { Style = (Style)FindResource("SmallIconButton"), Content = "\uE711", FontSize = 10, Width = 26, Height = 26, MinHeight = 0, Opacity = 0 };
            Ui.Describe(remove, Loc.T("Remove from this list (the file stays)", "Aus dieser Übersicht entfernen (die Datei bleibt)"));
            remove.Click += (_, e) => { e.Handled = true; PlaylistRemoved?.Invoke(chosen); };
            DockPanel.SetDock(remove, Dock.Right);
            body.Children.Add(remove);
            ShowOnHover(card, remove);
        }
        body.Children.Add(texts);
        return card;
    }
    private static void ShowOnHover(Button card, Button remove)
    {
        card.MouseEnter += (_, _) => remove.Opacity = 1;
        card.MouseLeave += (_, _) => remove.Opacity = 0;
        remove.GotKeyboardFocus += (_, _) => remove.Opacity = 1;
        remove.LostKeyboardFocus += (_, _) => remove.Opacity = 0;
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
        ShowOnHover(card, remove);
        return card;
    }
}

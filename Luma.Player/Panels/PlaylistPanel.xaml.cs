using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Luma;
/// <summary>The user's playlist next to the folder list. It only displays; MainWindow changes the playlist and decides what plays.</summary>
public partial class PlaylistPanel : UserControl
{
    private List<VideoRow> _rows = [];
    private ICollectionView? _view;
    private Playlist? _playlist;
    private int _playing = -1;
    private bool _busy;
    public event Action<PlaylistEntry>? Chosen;
    public event Action? AddRequested, OpenRequested, SaveRequested;
    /// <summary>With the button the menu belongs to.</summary>
    public event Action<Button>? AddMenuRequested, MenuRequested;
    public PlaylistPanel()
    {
        InitializeComponent();
        AddButton.Click += (_, _) => AddMenuRequested?.Invoke(AddButton);
        MenuButton.Click += (_, _) => MenuRequested?.Invoke(MenuButton);
        SaveButton.Click += (_, _) => SaveRequested?.Invoke();
        EmptyAddButton.Click += (_, _) => AddRequested?.Invoke();
        EmptyOpenButton.Click += (_, _) => OpenRequested?.Invoke();
        ClearFilterButton.Click += (_, _) => { FilterBox.Clear(); FilterBox.Focus(); };
        FilterBox.TextChanged += (_, _) => ApplyFilter();
        FilterBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) FilterBox.Clear();
            else if (e.Key == Key.Enter && FileList.Items.Count > 0) Choose((VideoRow)FileList.Items[0]);
            else return;
            e.Handled = true;
            FileList.Focus();
        };
        // In a very low window only the essential part has room; the menu offers opening as well.
        Body.SizeChanged += (_, e) => EmptyIcon.Visibility = EmptyOpenButton.Visibility = e.NewSize.Height < 310 ? Visibility.Collapsed : Visibility.Visible;
        FileList.Chosen += Choose;
    }
    internal IReadOnlyList<VideoRow> Rows => _rows;
    internal int VisibleCount => FileList.Items.Count;
    /// <summary>The selected entries, in the order of the list.</summary>
    internal IReadOnlyList<PlaylistEntry> Selected => FileList.Selected.Select(r => r.Entry!).ToList();
    internal IReadOnlyList<PlaylistEntry> VisibleEntries => FileList.Items.Cast<VideoRow>().Select(r => r.Entry!).ToList();
    /// <summary>Shows where new videos have been put.</summary>
    internal void SelectEntries(IReadOnlyCollection<PlaylistEntry> entries)
    {
        var rows = _rows.Where(r => entries.Contains(r.Entry!)).ToList();
        FileList.Select(rows);
        if (rows.Count > 0) Dispatcher.BeginInvoke(() => { if (FileList.Items.Contains(rows[0])) FileList.ScrollIntoView(rows[0]); }, System.Windows.Threading.DispatcherPriority.Background);
    }
    private void Choose(VideoRow row) => Chosen?.Invoke(row.Entry!);

    public void Show(Playlist playlist, Preferences preferences)
    {
        _playlist = playlist;
        var selected = Selected;
        int place = FileList.SelectedIndex;
        bool focused = FileList.IsKeyboardFocusWithin;
        var known = _rows.ToDictionary(r => r.Entry!);
        // The same rows are kept, so thumbnails and the scroll position stay.
        _rows = playlist.Entries.Select(e => known.GetValueOrDefault(e) ?? new VideoRow(e.File, e)).ToList();
        var places = Playlist.Places(playlist.Entries);
        for (int i = 0; i < _rows.Count; i++) { _rows[i].Place = places[i]; _rows[i].Update(_rows[i].Entry!.File, SortKey.Name); _rows[i].Refresh(); }
        ReadHistory(preferences);
        FileList.Show(_view = new ListCollectionView(_rows));
        ApplyFilter();
        FileList.Select(_rows.Where(r => selected.Contains(r.Entry!)));
        // After removing with the Delete key the next row is selected, so that the key can be used again.
        if (FileList.SelectedItems.Count == 0 && place >= 0 && selected.Count > 0 && FileList.Items.Count > 0 && playlist.Entries.Any(known.ContainsKey)) FileList.SelectedIndex = Math.Min(place, FileList.Items.Count - 1);
        if (focused && FileList.SelectedItem is VideoRow row) Dispatcher.BeginInvoke(() => FileList.FocusRow(row), System.Windows.Threading.DispatcherPriority.Loaded);
        RefreshTexts();
    }
    /// <summary>File details have changed, but not the list.</summary>
    public void Refresh()
    {
        foreach (var row in _rows) { row.Update(row.Entry!.File, SortKey.Name); row.Refresh(); }
        UpdateState();
    }
    public void ReadHistory(Preferences preferences)
    {
        foreach (var row in _rows)
        {
            row.Progress = preferences.Progress(row.Path) ?? 0;
            if (preferences.Positions.TryGetValue(row.Path, out var mark) && mark.Length > 0) row.Length = mark.Length;
        }
    }
    public void SetPlaying(int index, bool scroll)
    {
        _playing = index;
        for (int i = 0; i < _rows.Count; i++) _rows[i].IsPlaying = i == index;
        FileList.SetPlaying(index >= 0 && index < _rows.Count ? _rows[index] : null, scroll);
        UpdateState();
    }
    /// <summary>Videos are being looked for.</summary>
    public void SetBusy(bool on) { _busy = on; UpdateState(); }
    private void ApplyFilter()
    {
        var words = FilterBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ClearFilterButton.Visibility = FilterBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_view is not null) _view.Filter = words.Length == 0 ? null : row => words.All(w => ((VideoRow)row).Name.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        UpdateState();
    }
    private void UpdateState()
    {
        int count = _rows.Count;
        bool unsaved = _playlist?.Unsaved == true, filtered = FilterBox.Text.Length > 0;
        NameLabel.Text = _playlist?.Name ?? "";
        NameLabel.ToolTip = _playlist?.Path;
        string number = filtered ? Loc.T($"{FileList.Items.Count} of {count}", $"{FileList.Items.Count} von {count}") : _playing >= 0 ? Loc.T($"{_playing + 1} of {count}", $"{_playing + 1} von {count}") : Loc.T(count == 1 ? "1 video" : $"{count} videos", count == 1 ? "1 Video" : $"{count} Videos");
        CountLabel.Text = _busy ? Loc.T("Looking for videos…", "Videos werden gesucht…") : number + (unsaved ? "  ·  " + Loc.T("not saved", "ungespeichert") : "");
        long total = _rows.Sum(r => r.Entry!.Length);
        int missing = _rows.Count(r => r.Entry is { IsLocal: true, Missing: true });
        CountLabel.ToolTip = string.Join("\n", new[] { total > 0 ? Loc.T("Total length ", "Gesamtlänge ") + Ui.Time(total) : "", missing > 0 ? Loc.T($"{missing} files are missing and are skipped", $"{missing} Dateien fehlen und werden übersprungen") : "" }.Where(t => t.Length > 0)) is { Length: > 0 } tip ? tip : null;
        SaveButton.Visibility = unsaved ? Visibility.Visible : Visibility.Collapsed;
        bool empty = count == 0;
        StateRow.Visibility = empty && !unsaved && !_busy ? Visibility.Collapsed : Visibility.Visible;
        FilterRow.Visibility = FileList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        Empty.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        NoMatch.Visibility = !empty && filtered && FileList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    public void RefreshTexts()
    {
        Ui.Describe(AddButton, Loc.T("Add videos", "Videos hinzufügen"));
        Ui.Describe(MenuButton, Loc.T("Playlist: save, open, new…", "Playlist: speichern, öffnen, neu…"));
        Ui.Describe(SaveButton, Loc.T("Save the playlist as a file", "Playlist als Datei speichern"), PlayerCommand.SavePlaylist);
        Ui.Describe(ClearFilterButton, Loc.T("Clear filter", "Filter löschen"));
        System.Windows.Automation.AutomationProperties.SetName(FileList, Loc.T("Videos in the playlist", "Videos in der Playlist"));
        foreach (var row in _rows) row.Refresh();
        UpdateState();
    }

    // ---- Dragging ----
    /// <summary>Shows where something would be dropped and returns the place in the playlist.</summary>
    internal int ShowGap(Func<IInputElement, Point> position)
    {
        if (_rows.Count == 0)
        {
            (EmptyOutline.Stroke, EmptyOutline.Fill) = (Ui.Brush("Accent"), Ui.Brush("AccentSoft"));
            return 0;
        }
        var point = position(FileList);
        FileList.ScrollNear(point);
        // Over the head of the list, videos are added at the end.
        var (before, y) = point.Y < 0 ? (null, FileList.GapAt(new(0, double.MaxValue)).Y) : FileList.GapAt(point);
        GapLine.Margin = new(14, Math.Clamp(y - 1.5, 0, Math.Max(0, Body.ActualHeight - 3)), 14, 0);
        GapLine.Visibility = Visibility.Visible;
        if (before is not null) return _rows.IndexOf(before);
        return FileList.Items.Count > 0 ? _rows.IndexOf((VideoRow)FileList.Items[^1]) + 1 : _rows.Count;
    }
    internal void HideGap()
    {
        GapLine.Visibility = Visibility.Collapsed;
        (EmptyOutline.Stroke, EmptyOutline.Fill) = (Ui.Brush("StrokeStrong"), System.Windows.Media.Brushes.Transparent);
    }
}

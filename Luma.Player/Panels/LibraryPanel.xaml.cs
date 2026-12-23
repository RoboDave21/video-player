using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Luma;
/// <summary>The folder list: sort button, filter, rows with thumbnail and progress. It only displays; MainWindow decides what plays.</summary>
public partial class LibraryPanel : UserControl
{
    private List<VideoRow> _rows = [];
    private ICollectionView? _view;
    private int _playing = -1;
    private bool _fromExplorer, _sorting;
    private object? _pressed;
    private SortOrder _requested = new(SortKey.Explorer, false), _applied = new(SortKey.Name, false);
    public event Action<int>? Chosen;
    public event Action<SortOrder>? SortChosen;
    public event Action? HideRequested;
    public LibraryPanel()
    {
        InitializeComponent();
        HideButton.Click += (_, _) => HideRequested?.Invoke();
        SortButton.Click += (_, _) => OpenSortMenu();
        ClearFilterButton.Click += (_, _) => { FilterBox.Clear(); FilterBox.Focus(); };
        FilterBox.TextChanged += (_, _) => ApplyFilter();
        FilterBox.PreviewKeyDown += (_, e) =>
        {
            // Both leave the box, so that Space and the other keys control the player again.
            if (e.Key == Key.Escape) FilterBox.Clear();
            else if (e.Key == Key.Enter && FileList.Items.Count > 0) Choose(FileList.Items[0]);
            else return;
            e.Handled = true;
            FileList.Focus();
        };
        // Releasing the button alone is no click: the press may have closed a menu or a file dialog above the list.
        FileList.PreviewMouseLeftButtonDown += (_, e) => _pressed = RowAt(e);
        FileList.PreviewMouseLeftButtonUp += (_, e) => { var pressed = _pressed; _pressed = null; if (pressed is not null && ReferenceEquals(RowAt(e), pressed)) Choose(pressed); };
        FileList.MouseLeave += (_, _) => _pressed = null;
        object? RowAt(MouseButtonEventArgs e) => (ItemsControl.ContainerFromElement(FileList, (DependencyObject)e.OriginalSource) as ListBoxItem)?.DataContext;
        FileList.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter && FileList.SelectedItem is { } row) { Choose(row); e.Handled = true; } };
        RefreshTexts();
    }
    private ScrollViewer? Scroller => System.Windows.Media.VisualTreeHelper.GetChildrenCount(FileList) > 0 ? System.Windows.Media.VisualTreeHelper.GetChild(FileList, 0) as ScrollViewer : null;
    internal IReadOnlyList<VideoRow> Rows => _rows;
    internal int VisibleCount => FileList.Items.Count;
    internal ContextMenu? SortMenu { get; private set; }
    private void Choose(object? row) { if (row is VideoRow video) Chosen?.Invoke(_rows.IndexOf(video)); }

    public void Show(string folder, IReadOnlyList<VideoFile> files, SortOrder requested, SortOrder applied, bool fromExplorer, Preferences preferences)
    {
        (_requested, _applied, _fromExplorer) = (requested, applied, fromExplorer);
        var known = new Dictionary<string, VideoRow>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in _rows) known[row.Path] = row;
        // The same rows are kept across a refresh, so thumbnails and the scroll position stay.
        _rows = files.Select(file => { var row = known.GetValueOrDefault(file.Path) ?? new VideoRow(file); row.Update(file, applied.Key); return row; }).ToList();
        ReadHistory(preferences);
        FolderLabel.Text = System.IO.Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } name ? name : folder;
        FolderLabel.ToolTip = folder;
        _playing = -1;
        double offset = Scroller?.VerticalOffset ?? 0;
        FileList.ItemsSource = _view = new ListCollectionView(_rows);
        Dispatcher.BeginInvoke(() => Scroller?.ScrollToVerticalOffset(offset), System.Windows.Threading.DispatcherPriority.Loaded);
        ApplyFilter();
        RefreshTexts();
    }
    public void ReadHistory(Preferences preferences)
    {
        foreach (var row in _rows)
        {
            row.Progress = preferences.Progress(row.Path) ?? 0;
            if (preferences.Positions.TryGetValue(row.Path, out var mark) && mark.Length > 0) row.Length = mark.Length;
        }
    }
    /// <summary>Sorting takes a while: say so instead of the number of videos.</summary>
    public void SetSorting(bool on) { if (_sorting == on) return; _sorting = on; UpdateCount(); }
    public void SetPlaying(int index, bool scroll)
    {
        _playing = index;
        for (int i = 0; i < _rows.Count; i++) _rows[i].IsPlaying = i == index;
        UpdateCount();
        if (index < 0 || index >= _rows.Count) return;
        FileList.SelectedItem = _rows[index];
        if (!scroll) return;
        Dispatcher.BeginInvoke(() => { if (index < _rows.Count) FileList.ScrollIntoView(_rows[index]); }, System.Windows.Threading.DispatcherPriority.Background);
    }
    private void ApplyFilter()
    {
        var words = FilterBox.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        ClearFilterButton.Visibility = FilterBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_view is not null) _view.Filter = words.Length == 0 ? null : row => words.All(w => ((VideoRow)row).Name.Contains(w, StringComparison.CurrentCultureIgnoreCase));
        NoMatch.Visibility = words.Length > 0 && FileList.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateCount();
    }
    private void UpdateCount()
    {
        int count = _rows.Count;
        CountLabel.Text = _sorting ? Loc.T("Sorting…", "Wird sortiert…") : FilterBox.Text.Length > 0 ? Loc.T($"{FileList.Items.Count} of {count}", $"{FileList.Items.Count} von {count}")
            : _playing >= 0 ? Loc.T($"{_playing + 1} of {count} videos", $"{_playing + 1} von {count} Videos")
            : Loc.T(count == 1 ? "1 video" : $"{count} videos", count == 1 ? "1 Video" : $"{count} Videos");
    }
    public void RefreshTexts()
    {
        SortLabel.Text = _requested.Key == SortKey.Explorer ? KeyName(SortKey.Explorer) : $"{KeyName(_requested.Key)} {(_requested.Descending ? "↓" : "↑")}";
        Ui.Describe(SortButton, _requested.Key == SortKey.Explorer ? $"{KeyName(SortKey.Explorer)}: {OrderName(_applied)}" : Loc.T("Sort: ", "Sortierung: ") + OrderName(_applied));
        if (_requested.Key == SortKey.Explorer && !_fromExplorer && _rows.Count > 0)
            SortButton.ToolTip += "\n" + Loc.T("This folder is not open in Explorer. Luma uses its last known order, or else the name.", "Der Ordner ist gerade nicht im Explorer geöffnet. Luma nimmt die zuletzt bekannte Reihenfolge, sonst den Namen.");
        Ui.Describe(HideButton, Loc.T("Hide list", "Liste ausblenden"), PlayerCommand.ToggleSidebar);
        Ui.Describe(ClearFilterButton, Loc.T("Clear filter", "Filter löschen"));
        System.Windows.Automation.AutomationProperties.SetName(FileList, Loc.T("Videos in this folder", "Videos in diesem Ordner"));
        foreach (var row in _rows) row.Refresh();
        UpdateCount();
    }
    internal static string KeyName(SortKey key) => key switch
    {
        SortKey.Explorer => Loc.T("Like Explorer", "Wie im Explorer"),
        SortKey.DateModified => Loc.T("Date modified", "Änderungsdatum"),
        SortKey.DateCreated => Loc.T("Date created", "Erstelldatum"),
        SortKey.Size => Loc.T("Size", "Größe"),
        SortKey.Type => Loc.T("Type", "Typ"),
        SortKey.Duration => Loc.T("Length", "Länge"),
        _ => "Name"
    };
    private static string OrderName(SortOrder order) => $"{KeyName(order.Key)}, {(order.Descending ? Loc.T("descending", "absteigend") : Loc.T("ascending", "aufsteigend"))}";
    internal ContextMenu BuildSortMenu()
    {
        var menu = new ContextMenu();
        foreach (var key in Enum.GetValues<SortKey>())
        {
            bool current = _requested.Key == key;
            var item = Ui.Item(KeyName(key), () => { if (!current) SortChosen?.Invoke(new(key, key is SortKey.DateModified or SortKey.DateCreated or SortKey.Size)); }, check: current);
            if (key == SortKey.Explorer && current) item.InputGestureText = OrderName(_applied);
            menu.Items.Add(item);
            if (key == SortKey.Explorer) menu.Items.Add(new Separator());
        }
        menu.Items.Add(new Separator());
        // Choosing a direction while following Explorer turns the sort Explorer has now into an own one.
        foreach (bool descending in new[] { false, true })
            menu.Items.Add(Ui.Item(descending ? Loc.T("Descending", "Absteigend") : Loc.T("Ascending", "Aufsteigend"),
                () => SortChosen?.Invoke(new(_requested.Key == SortKey.Explorer ? _applied.Key : _requested.Key, descending)),
                check: _requested.Key != SortKey.Explorer && _requested.Descending == descending));
        return menu;
    }
    internal void OpenSortMenu()
    {
        var menu = SortMenu = BuildSortMenu();
        menu.PlacementTarget = SortButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        menu.IsOpen = true;
    }
}

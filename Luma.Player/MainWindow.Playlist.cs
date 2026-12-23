using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Luma;
// The user's playlist: what the side list shows, adding, editing, dragging, files and the state kept between two starts.
public partial class MainWindow
{
    private readonly Playlist _playlist = new();
    /// <summary>What the side list shows. That may be the other list than the one that plays.</summary>
    private bool _playlistShown;
    /// <summary>The entry that played last from this playlist; it goes on there.</summary>
    private PlaylistEntry? _lastEntry;
    private long _playlistTicks;

    private void ConnectPlaylist()
    {
        _playlist.Changed += PlaylistChanged;
        Library.FileList.ActionClicked += ToggleInPlaylist;
        Library.FileList.Dragging += rows => DragRows(Library.FileList, rows);
        Library.FileList.MenuRequested += atMouse => OpenRowMenu(FolderRowMenu(), Library.FileList, atMouse);
        var list = PlaylistView.FileList;
        PlaylistView.Chosen += entry => _ = ChooseFromPlaylist(entry);
        PlaylistView.AddRequested += ChooseVideosToAdd;
        PlaylistView.OpenRequested += ChoosePlaylist;
        PlaylistView.SaveRequested += () => _ = SavePlaylist();
        PlaylistView.AddMenuRequested += button => OpenListMenu(AddMenu(), button, PlacementMode.Bottom);
        PlaylistView.MenuRequested += button => OpenListMenu(PlaylistMenu(), button, PlacementMode.Bottom);
        list.ActionClicked += row => RemoveEntries([row.Entry!]);
        list.DeleteRequested += () => RemoveEntries(PlaylistView.Selected);
        list.MoveRequested += direction => _playlist.Step(PlaylistView.Selected, direction, PlaylistView.VisibleEntries);
        list.Dragging += rows => DragRows(list, rows);
        list.MenuRequested += atMouse => OpenRowMenu(PlaylistRowMenu(), list, atMouse);
        Welcome.PlaylistRequested += () => ShowStartList(true);
        Welcome.PlaylistChosen += path => { if (path is null) _ = StartPlaylist(); else _ = OpenVideo(path); };
        Welcome.PlaylistRemoved += path => { _preferences.Playlists.RemoveAll(p => p.Path == path); SavePreferences(); _ = Welcome.Show(_preferences); };
        PlaylistView.Show(_playlist, _preferences);
        ShowList(false);
    }

    // ---- Folder or playlist ----
    /// <summary>Changes only what is shown, never what plays.</summary>
    internal void ShowList(bool playlist)
    {
        _playlistShown = playlist;
        Library.Visibility = playlist ? Visibility.Collapsed : Visibility.Visible;
        PlaylistView.Visibility = playlist ? Visibility.Visible : Visibility.Collapsed;
        UpdateListTabs();
        if (playlist) _ = CheckPlaylistFiles();
    }
    private void FolderTabClick(object sender, RoutedEventArgs e) => ShowFolderList();
    private void PlaylistTabClick(object sender, RoutedEventArgs e) => ShowList(true);
    private void ShowFolderList()
    {
        ShowList(false);
        // Only a playlist has been open so far: the folder of its video is the obvious one to look into.
        if (_folder is null && _inPlaylist && _currentPath is { } path) _ = BrowseFolder(path);
    }
    private bool ListVisible => _fullscreen ? _fullscreenSidebar : Sidebar.Visibility == Visibility.Visible;
    /// <summary>Opens the list if necessary, with the playlist first.</summary>
    private void SwitchList()
    {
        if (_mini) return;
        if (!ListVisible) { ShowList(true); ToggleSidebar(); }
        else if (_playlistShown) ShowFolderList();
        else ShowList(true);
    }
    private void ShowStartList(bool playlist)
    {
        if (_index >= 0) return;
        _startList = true;
        ShowList(playlist);
        UpdateSidebar();
    }
    private void UpdateListTabs()
    {
        bool plays = _index >= 0;
        Ui.SetActive(FolderTab, !_playlistShown);
        Ui.SetActive(PlaylistTab, _playlistShown);
        FolderPlays.Visibility = plays && !_inPlaylist ? Visibility.Visible : Visibility.Collapsed;
        PlaylistPlays.Visibility = plays && _inPlaylist ? Visibility.Visible : Visibility.Collapsed;
        PlaylistCount.Text = _playlist.Entries.Count > 0 ? _playlist.Entries.Count.ToString() : "";
        PlaylistCount.Visibility = _playlist.Entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        string playing = Loc.T(" – playing from here", " – spielt gerade");
        Ui.Describe(FolderTab, Loc.T("Videos in the folder", "Videos im Ordner") + (plays && !_inPlaylist ? playing : ""), _playlistShown ? PlayerCommand.SwitchList : null);
        Ui.Describe(PlaylistTab, Loc.T("Your playlist", "Deine Playlist") + (plays && _inPlaylist ? playing : ""), _playlistShown ? null : PlayerCommand.SwitchList);
    }
    private void ShowPlayingRow(bool scroll)
    {
        bool plays = _index >= 0;
        Library.SetPlaying(plays && !_inPlaylist ? _index : -1, scroll);
        PlaylistView.SetPlaying(plays && _inPlaylist && !_detached ? _index : -1, scroll);
        if (plays && _inPlaylist && !_detached) _lastEntry = _entry;
        UpdateListTabs();
    }
    private void ReadHistory() { Library.ReadHistory(_preferences); PlaylistView.ReadHistory(_preferences); }
    private void MarkIncluded()
    {
        var included = _playlist.Entries.Select(e => e.Location).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Library.MarkIncluded(included.Contains);
    }
    private string PlaylistTitle() => _playlist.Name.Contains("Playlist", StringComparison.OrdinalIgnoreCase) ? _playlist.Name : "Playlist " + _playlist.Name;
    /// <summary>Shows the folder of a video in the list while nothing or a playlist plays.</summary>
    internal async Task BrowseFolder(string video)
    {
        if (_index >= 0 && !_inPlaylist || Path.GetDirectoryName(video) is not { } folder) return;
        int request = ++_listRequest;
        var requested = _preferences.Sort;
        var remembered = _preferences.FolderSorts.GetValueOrDefault(folder);
        try
        {
            var listing = await Task.Run(() => FolderQueue.ReadFolder(folder, requested, remembered, true));
            if (request != _listRequest || _closing || _index >= 0 && !_inPlaylist) return;
            ShowFolder(listing, folder, requested);
            Library.SetPlaying(-1, false);
            if (Library.Rows.FirstOrDefault(r => string.Equals(r.Path, video, StringComparison.OrdinalIgnoreCase)) is { } row) { Library.FileList.Select([row]); _ = Dispatcher.BeginInvoke(() => Library.FileList.ScrollIntoView(row), DispatcherPriority.Background); }
            if (listing.Incomplete) _ = RefreshFolder(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { if (request == _listRequest) ShowStatus(ex.Message); }
    }

    // ---- Choosing what plays ----
    /// <summary>The same video goes on without a break when it is chosen in the other list; only what comes next changes.</summary>
    private bool TakeOver(bool playlist, int index, string path)
    {
        if (_index < 0 || _switching || _ended || _interrupted || _inPlaylist == playlist || !string.Equals(path, _currentPath, StringComparison.OrdinalIgnoreCase)) return false;
        (_inPlaylist, _index, _entry, _detached) = (playlist, index, playlist ? _playlist.Entries[index] : null, false);
        ShowPlayingRow(false);
        UpdateNavigation();
        UpdateTitles();
        return true;
    }
    private void ChooseFromFolder(int index)
    {
        if (index < 0 || index >= _folderFiles.Count || TakeOver(false, index, _folderFiles[index].Path)) return;
        _ = Play(false, index, false);
    }
    internal async Task ChooseFromPlaylist(PlaylistEntry entry)
    {
        if (!entry.IsLocal) { ShowStatus(Loc.T("Luma does not play internet addresses. The entry stays in the playlist.", "Internetadressen spielt Luma nicht ab. Der Eintrag bleibt in der Playlist.")); return; }
        if (entry.Missing)
        {
            // Perhaps the drive is connected again by now. What plays goes on until that is known.
            await LookFor([entry]);
            if (_closing) return;
            if (entry.Missing) { ShowStatus(Loc.T("File not found: ", "Datei nicht gefunden: ") + entry.Location); return; }
        }
        int index = _playlist.IndexOf(entry);
        if (index >= 0 && !TakeOver(true, index, entry.Location)) await Play(true, index, false);
    }

    // ---- After every change ----
    private void PlaylistChanged(IReadOnlyList<PlaylistEntry> before)
    {
        if (_statusAction == UndoPlaylist) HideStatus(); // it would undo this change instead
        if (_inPlaylist && _index >= 0) FollowEntry(before);
        PlaylistView.Show(_playlist, _preferences);
        ShowPlayingRow(false);
        MarkIncluded();
        UpdateNavigation();
        if (_index >= 0) UpdateTitles(); else _ = Welcome.Show(_preferences);
        ShowCurrentPlaylist();
        SaveSessionLater();
        _ = FillLengths();
    }
    /// <summary>The playing video keeps its place. When it was removed it plays to its end, and then comes what followed it.</summary>
    private void FollowEntry(IReadOnlyList<PlaylistEntry> before)
    {
        var now = new Dictionary<PlaylistEntry, int>();
        foreach (var entry in _playlist.Entries) now[entry] = now.Count;
        if (now.TryGetValue(_entry!, out int at)) { (_index, _detached) = (at, false); return; }
        var known = before.ToHashSet();
        if (_playlist.Entries.FirstOrDefault(e => !known.Contains(e) && string.Equals(e.Location, _currentPath, StringComparison.OrdinalIgnoreCase)) is { } again) { (_entry, _index, _detached) = (again, now[again], false); return; }
        int next = _detached ? _index : before.ToList().IndexOf(_entry!) + 1;
        _detached = true;
        for (int i = next; i < before.Count; i++) if (now.TryGetValue(before[i], out _index)) return;
        for (int i = Math.Min(next, before.Count) - 1; i >= 0; i--) if (now.TryGetValue(before[i], out int last)) { _index = last + 1; return; }
        _index = 0;
    }
    private void ShowCurrentPlaylist() => Welcome.Current = _playlist.Entries.Count == 0 ? null : (_playlist.Path, _playlist.Name, _playlist.Entries.Count, _playlist.Unsaved);

    // ---- Adding ----
    /// <param name="before">The new videos are put in front of this one, or at the end.</param>
    /// <param name="any">They were picked one by one, so files with an unknown extension are meant as well.</param>
    internal async Task AddPaths(IReadOnlyList<string> paths, PlaylistEntry? before = null, bool any = false)
    {
        var requested = _preferences.Sort;
        var sorts = new Dictionary<string, SortOrder>(_preferences.FolderSorts, StringComparer.OrdinalIgnoreCase);
        List<PlaylistEntry> found;
        PlaylistView.SetBusy(true);
        try { found = await Task.Run(() => VideoCollector.Collect(paths, folder => FolderQueue.ReadFolder(folder, requested, sorts.GetValueOrDefault(folder), true), any)); }
        catch (Exception ex) when (IsFileError(ex)) { ShowStatus(Loc.T("Could not be added: ", "Hinzufügen nicht möglich: ") + ex.Message); return; }
        finally { PlaylistView.SetBusy(false); }
        if (_closing) return;
        if (found.Count == 0) { ShowStatus(Loc.T("There are no videos in it.", "Darin sind keine Videos.")); return; }
        AddEntries(found, before);
        if (found.Count >= VideoCollector.Limit) ShowStatus(Loc.T($"Only the first {VideoCollector.Limit} videos were added.", $"Nur die ersten {VideoCollector.Limit} Videos wurden hinzugefügt."), Loc.T("Undo", "Rückgängig"), UndoPlaylist);
    }
    private static bool IsFileError(Exception ex) => ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or InvalidDataException or System.Security.SecurityException;
    /// <summary>Videos that are already in the playlist are left out, unless that is what the user wants.</summary>
    internal void AddEntries(IReadOnlyList<PlaylistEntry> found, PlaylistEntry? before = null, bool twice = false)
    {
        var known = twice ? [] : _playlist.Entries.Select(e => e.Location).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var fresh = twice ? found : found.Where(e => known.Add(e.Location)).ToList();
        if (fresh.Count == 0)
        {
            ShowStatus(found.Count == 1 ? Loc.T("This video is already in the playlist.", "Dieses Video ist schon in der Playlist.") : Loc.T("These videos are already in the playlist.", "Diese Videos sind schon in der Playlist."), Loc.T("Add anyway", "Trotzdem hinzufügen"), () => AddEntries(found, before, true));
            return;
        }
        int at = _playlist.IndexOf(before);
        _playlist.Insert(at < 0 ? _playlist.Entries.Count : at, fresh);
        PlaylistView.SelectEntries(fresh);
        int left = found.Count - fresh.Count;
        ShowStatus((fresh.Count == 1 ? Loc.T($"Added: {fresh[0].Name}", $"Hinzugefügt: {fresh[0].Name}") : Loc.T($"{fresh.Count} videos added", $"{fresh.Count} Videos hinzugefügt"))
            + (left == 0 ? "" : Loc.T($", {left} already there", left == 1 ? ", 1 war schon da" : $", {left} waren schon da")), Loc.T("Undo", "Rückgängig"), UndoPlaylist);
    }
    private static List<PlaylistEntry> EntriesOf(IEnumerable<VideoRow> rows) => rows.Select(r => new PlaylistEntry(r.Path) { File = r.File }).ToList();
    private void AddCurrentToPlaylist()
    {
        if (_index < 0 || _currentPath is not { } path) return;
        if (_playlist.Contains(path)) { ShowOsd("\uE73E", Loc.T("Already in the playlist", "Schon in der Playlist")); return; }
        var file = _detached ? _entry!.File : _files[_index];
        // A video that was just removed returns to its place.
        _playlist.Insert(_detached ? _index : _playlist.Entries.Count, [new(path) { File = file }]);
        ShowOsd("\uE710", Loc.T("Added to the playlist", "Zur Playlist hinzugefügt"));
    }
    private MenuItem AddCurrentItem()
    {
        bool included = _currentPath is { } path && _playlist.Contains(path);
        return CommandItem(included ? Loc.T("Already in the playlist", "Schon in der Playlist") : Loc.T("Add to the playlist", "Zur Playlist hinzufügen"), included ? "\uE73E" : "\uE710", PlayerCommand.AddToPlaylist, enabled: _index >= 0 && !included);
    }
    /// <summary>The + or the tick at a row of the folder.</summary>
    private void ToggleInPlaylist(VideoRow row)
    {
        if (row.Included) { RemoveEntries(_playlist.Entries.Where(e => string.Equals(e.Location, row.Path, StringComparison.OrdinalIgnoreCase)).ToList()); return; }
        _playlist.Insert(_playlist.Entries.Count, EntriesOf([row]));
        ShowOsd("\uE710", Loc.T("Added to the playlist", "Zur Playlist hinzugefügt"));
    }
    private string? VideoFolder => _folder ?? Path.GetDirectoryName(_currentPath);
    private void ChooseVideosToAdd()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Add videos to the playlist", "Videos zur Playlist hinzufügen"), Filter = FolderQueue.AddFilter, Multiselect = true, InitialDirectory = VideoFolder ?? "" };
        if (dialog.ShowDialog(this) == true) _ = AddPaths(dialog.FileNames, any: true);
    }
    private void ChooseFolderToAdd()
    {
        var dialog = new OpenFolderDialog { Title = Loc.T("Add all videos of a folder to the playlist", "Alle Videos eines Ordners zur Playlist hinzufügen"), Multiselect = true, InitialDirectory = VideoFolder ?? "" };
        if (dialog.ShowDialog(this) == true) _ = AddPaths(dialog.FolderNames);
    }

    // ---- Editing ----
    internal void RemoveEntries(IReadOnlyCollection<PlaylistEntry> entries)
    {
        if (entries.Count == 0) return;
        _playlist.Remove(entries);
        ShowStatus(entries.Count == 1 ? Loc.T("Removed from the playlist: ", "Aus der Playlist entfernt: ") + entries.First().Name : Loc.T($"{entries.Count} videos removed from the playlist", $"{entries.Count} Videos aus der Playlist entfernt"), Loc.T("Undo", "Rückgängig"), UndoPlaylist);
    }
    private void ClearPlaylist()
    {
        _playlist.Clear();
        ShowStatus(Loc.T("Playlist cleared", "Playlist geleert"), Loc.T("Undo", "Rückgängig"), UndoPlaylist);
    }
    private static string EditName(PlaylistEdit edit) => edit switch
    {
        PlaylistEdit.Add => Loc.T("Add", "Hinzufügen"),
        PlaylistEdit.Remove => Loc.T("Remove", "Entfernen"),
        PlaylistEdit.Clear => Loc.T("Clear", "Leeren"),
        PlaylistEdit.Sort => Loc.T("Sort", "Sortieren"),
        _ => Loc.T("Move", "Verschieben")
    };
    private void UndoPlaylist()
    {
        if (_playlist.Undoable is not { } edit) { ShowOsd("\uE7A7", Loc.T("Nothing to undo in the playlist", "In der Playlist gibt es nichts rückgängig zu machen")); return; }
        _playlist.Undo();
        ShowOsd("\uE7A7", Loc.T("Undone: ", "Rückgängig: ") + EditName(edit));
    }

    // ---- Menus ----
    /// <summary>The menu of the list that was opened last.</summary>
    internal ContextMenu? ListMenu { get; private set; }
    private void OpenListMenu(ContextMenu menu, FrameworkElement target, PlacementMode placement)
    {
        ListMenu = menu;
        _menuOpen = true;
        menu.PlacementTarget = target;
        menu.Placement = placement;
        if (placement == PlacementMode.Bottom) menu.VerticalOffset = 4;
        menu.Closed += (_, _) => { _menuOpen = OpenedMenu is not null; RevealControls(); };
        menu.IsOpen = true;
    }
    private void OpenRowMenu(ContextMenu menu, VideoList list, bool atMouse)
    {
        if (menu.Items.Count == 0) return;
        var row = atMouse ? null : list.ItemContainerGenerator.ContainerFromItem(list.SelectedItem) as FrameworkElement;
        OpenListMenu(menu, row ?? list, row is null ? PlacementMode.MousePoint : PlacementMode.Bottom);
    }
    internal ContextMenu FolderRowMenu()
    {
        var rows = Library.FileList.Selected;
        var menu = new ContextMenu();
        if (rows.Count == 0) return menu;
        if (rows.Count == 1) menu.Items.Add(Ui.Item(Loc.T("Play", "Abspielen"), () => ChooseFromFolder(Library.Rows.ToList().IndexOf(rows[0])), "\uE768"));
        if (rows.Count == 1 && rows[0].Included) menu.Items.Add(Ui.Item(Loc.T("Remove from the playlist", "Aus der Playlist entfernen"), () => ToggleInPlaylist(rows[0]), "\uE711"));
        else menu.Items.Add(Ui.Item(rows.Count == 1 ? Loc.T("Add to the playlist", "Zur Playlist hinzufügen") : Loc.T($"Add {rows.Count} videos to the playlist", $"{rows.Count} Videos zur Playlist hinzufügen"), () => AddEntries(EntriesOf(rows)), "\uE710"));
        if (AddFolderItem() is { } all) menu.Items.Add(all);
        if (rows.Count > 1) return menu;
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item(Loc.T("Show in Explorer", "Im Explorer zeigen"), () => ShowInFolder(rows[0].Path), "\uE838"));
        return menu;
    }
    /// <summary>All videos the folder list shows; a filter chooses among them.</summary>
    private MenuItem? AddFolderItem()
    {
        var shown = Library.VisibleRows;
        return shown.Count < 2 ? null : Ui.Item(Library.Filtered ? Loc.T($"Add all {shown.Count} filtered videos", $"Alle {shown.Count} gefilterten Videos hinzufügen") : Loc.T($"Add all {shown.Count} videos of the folder", $"Alle {shown.Count} Videos des Ordners hinzufügen"), () => AddEntries(EntriesOf(shown)), "\uE8F4");
    }
    internal ContextMenu PlaylistRowMenu()
    {
        var entries = PlaylistView.Selected;
        var menu = new ContextMenu();
        if (entries.Count == 0) return menu;
        var entry = entries[0];
        if (entries.Count == 1) menu.Items.Add(Ui.Item(Loc.T("Play", "Abspielen"), () => _ = ChooseFromPlaylist(entry), "\uE768", enabled: entry.IsLocal));
        menu.Items.Add(Ui.Item(Loc.T("Move up", "Nach oben"), () => _playlist.Step(entries, -1, PlaylistView.VisibleEntries), "\uE74A", keys: "Alt+↑"));
        menu.Items.Add(Ui.Item(Loc.T("Move down", "Nach unten"), () => _playlist.Step(entries, 1, PlaylistView.VisibleEntries), "\uE74B", keys: "Alt+↓"));
        if (entries.Count == 1 && entry.IsLocal)
        {
            menu.Items.Add(new Separator());
            // While a folder plays, its list has to stay.
            if (_index < 0 || _inPlaylist) menu.Items.Add(Ui.Item(Loc.T("Show the folder of this video", "Ordner dieses Videos zeigen"), () => { ShowList(false); _ = BrowseFolder(entry.Location); }, "\uE8B7", enabled: !entry.Missing));
            menu.Items.Add(Ui.Item(Loc.T("Show in Explorer", "Im Explorer zeigen"), () => ShowInFolder(entry.Location), "\uE838", enabled: !entry.Missing));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Ui.Item(entries.Count == 1 ? Loc.T("Remove from the playlist", "Aus der Playlist entfernen") : Loc.T($"Remove {entries.Count} videos from the playlist", $"{entries.Count} Videos aus der Playlist entfernen"), () => RemoveEntries(entries), "\uE711", keys: Shortcuts.DeleteKey));
        return menu;
    }
    internal ContextMenu AddMenu()
    {
        var menu = Fill(new ContextMenu(), [
            Ui.Item(Loc.T("Choose videos…", "Videos auswählen…"), ChooseVideosToAdd, "\uE8B2"),
            Ui.Item(Loc.T("Choose a whole folder…", "Ganzen Ordner auswählen…"), ChooseFolderToAdd, "\uE8B7"),
            new Separator(),
            CommandItem(Loc.T("The current video", "Das laufende Video"), "\uE768", PlayerCommand.AddToPlaylist, enabled: _currentPath is { } path && !_playlist.Contains(path))]);
        if (AddFolderItem() is { } all) menu.Items.Add(all);
        return menu;
    }
    internal ContextMenu PlaylistMenu()
    {
        int count = _playlist.Entries.Count, missing = _playlist.Entries.Count(e => e.IsLocal && e.Missing);
        var recent = _preferences.Playlists.Where(p => !string.Equals(p.Path, _playlist.Path, StringComparison.OrdinalIgnoreCase)).ToList();
        var menu = Fill(new ContextMenu(), [
            CommandItem(_playlist.Path is null ? Loc.T("Save…", "Speichern…") : Loc.T("Save", "Speichern"), "\uE74E", PlayerCommand.SavePlaylist, enabled: _playlist.Unsaved),
            Ui.Item(Loc.T("Save as…", "Speichern unter…"), () => _ = SavePlaylistAs(), "\uE792", enabled: count > 0),
            new Separator(),
            Ui.Item(Loc.T("Open a playlist…", "Playlist öffnen…"), ChoosePlaylist, "\uE838"),
            Group(Loc.T("Used recently", "Zuletzt verwendet"), "\uE81C", recent.Select(p => { var item = Ui.Item(Path.GetFileNameWithoutExtension(p.Path), () => _ = OpenVideo(p.Path)); item.ToolTip = p.Path; return item; })),
            Ui.Item(Loc.T("New playlist", "Neue Playlist"), () => _ = NewPlaylist(), "\uE8A5", enabled: count > 0 || _playlist.Path is not null),
            new Separator(),
            CommandItem(_playlist.Undoable is { } edit ? Loc.T("Undo: ", "Rückgängig: ") + EditName(edit) : Loc.T("Undo", "Rückgängig"), "\uE7A7", PlayerCommand.UndoPlaylist, enabled: _playlist.Undoable is not null),
            Ui.Item(Loc.T("Sort by name", "Nach Namen sortieren"), _playlist.SortByName, "\uE8CB", enabled: count > 1)]);
        if (missing > 0) menu.Items.Add(Ui.Item(Loc.T($"Remove missing files ({missing})", $"Fehlende Dateien entfernen ({missing})"), () => RemoveEntries(_playlist.Entries.Where(e => e.IsLocal && e.Missing).ToList()), "\uE75C"));
        menu.Items.Add(Ui.Item(Loc.T("Clear playlist", "Playlist leeren"), ClearPlaylist, "\uE74D", enabled: count > 0));
        return menu;
    }

    // ---- Dragging ----
    private IReadOnlyList<VideoRow>? _dragged;
    /// <summary>The list shown before something was dragged over it; null while nothing is.</summary>
    private bool? _shownBeforeDrag;
    private bool _dragInside;
    private void DragRows(VideoList list, IReadOnlyList<VideoRow> rows)
    {
        _dragged = rows;
        try { DragDrop.DoDragDrop(list, new DataObject("Luma.Rows", rows.Count.ToString()), DragDropEffects.Move | DragDropEffects.Copy); }
        finally { _dragged = null; EndListDrag(true); }
    }
    private static bool IsOver(FrameworkElement element, DragEventArgs e) => element.IsVisible && new Rect(element.RenderSize).Contains(e.GetPosition(element));
    private void ListDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = OverList(e.Data.GetDataPresent(DataFormats.FileDrop), IsOver(PlaylistTab, e), e.GetPosition);
    }
    /// <summary>Something is held over the side list. Whatever comes from outside can only go into the playlist, so that is shown for the time being.</summary>
    internal DragDropEffects OverList(bool files, bool overTab, Func<IInputElement, Point> position)
    {
        _dragInside = true;
        bool reorder = _dragged is { Count: > 0 } rows && rows[0].Entry is not null;
        if (!files && _dragged is null) return DragDropEffects.None;
        // Rows of the folder first have to be taken to the playlist's tab.
        if (!_playlistShown && !files && !overTab) return DragDropEffects.None;
        if (!_playlistShown) { _shownBeforeDrag ??= false; ShowList(true); }
        PlaylistView.ShowGap(position);
        return reorder ? DragDropEffects.Move : DragDropEffects.Copy;
    }
    private void ListDragLeave(object sender, DragEventArgs e)
    {
        // Also raised when the pointer only goes from one element of the list to the next; another DragOver follows then.
        _dragInside = false;
        Dispatcher.BeginInvoke(() => { if (!_dragInside) EndListDrag(true); }, DispatcherPriority.Background);
    }
    private void EndListDrag(bool restore)
    {
        PlaylistView.HideGap();
        if (restore && _shownBeforeDrag is { } playlist) ShowList(playlist);
        _shownBeforeDrag = null;
    }
    private async void ListDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        await DropOnList(e.Data.GetData(DataFormats.FileDrop) as string[], IsOver(PlaylistTab, e), e.GetPosition);
    }
    internal async Task DropOnList(string[]? paths, bool overTab, Func<IInputElement, Point> position)
    {
        if (paths is not { Length: > 0 } && (_dragged is null || !_playlistShown)) { EndListDrag(true); return; }
        int index = PlaylistView.ShowGap(position);
        var before = index < _playlist.Entries.Count ? _playlist.Entries[index] : null;
        var rows = _dragged;
        // Rows of the folder dropped on the tab itself: more may follow from there.
        EndListDrag(rows is not null && overTab);
        if (rows is not null)
        {
            if (rows[0].Entry is null) AddEntries(EntriesOf(rows), before); else _playlist.Move(rows.Select(r => r.Entry!).ToList(), index);
            return;
        }
        ShowList(true);
        if (paths!.Length == 1 && PlaylistFile.IsPlaylist(paths[0]) && _playlist is { Path: null, Entries.Count: 0 }) await LoadPlaylistFile(paths[0]);
        else await AddPaths(paths, before);
    }

    // ---- Files ----
    private void ChoosePlaylist()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Open a playlist", "Playlist öffnen"), Filter = $"Playlist|{string.Join(';', PlaylistFile.Extensions.Select(e => "*" + e))}", InitialDirectory = PlaylistFolder };
        if (dialog.ShowDialog(this) == true) _ = OpenVideo(dialog.FileName);
    }
    private string PlaylistFolder => Path.GetDirectoryName(_playlist.Path ?? _preferences.Playlists.FirstOrDefault()?.Path) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    /// <summary>Opens a playlist and goes on where it was left. Called by OpenVideo, which shows the errors.</summary>
    private async Task<bool> OpenPlaylist(string path, int request)
    {
        // The same file with unsaved changes: keep them, just play.
        if (!(_playlist.Unsaved && string.Equals(path, _playlist.Path, StringComparison.OrdinalIgnoreCase)) && !await LoadPlaylistFile(path, () => request == _openRequest)) return false;
        return await StartPlaylist();
    }
    /// <summary>False when another playlist with unsaved changes stays or something else was opened meanwhile.</summary>
    private async Task<bool> LoadPlaylistFile(string path, Func<bool>? wanted = null)
    {
        PlaylistView.SetBusy(true);
        try
        {
            // First read, then ask: a file that cannot be read must not cost the present list.
            var (entries, ticks) = await Task.Run(() => (PlaylistFile.Read(path), Ticks(path)));
            if (_closing || wanted?.Invoke() == false) return false;
            if (!string.Equals(path, _playlist.Path, StringComparison.OrdinalIgnoreCase) && !await MayReplacePlaylist()) return false;
            if (_closing || wanted?.Invoke() == false) return false;
            LoadPlaylist(path, entries, ticks);
            if (_preferences.History && _preferences.Playlists.Find(p => string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)) is { Current: >= 0 } last && last.Current < entries.Count) _lastEntry = entries[last.Current];
            RememberPlaylist();
            return true;
        }
        catch (Exception ex) when (wanted is null && IsFileError(ex)) { ShowStatus(Loc.T("Could not open the playlist: ", "Die Playlist konnte nicht geöffnet werden: ") + ex.Message); return false; }
        finally { PlaylistView.SetBusy(false); }
    }
    private void LoadPlaylist(string? path, IReadOnlyList<PlaylistEntry> entries, long ticks, bool unsaved = false)
    {
        _playlistTicks = ticks;
        _playlist.Load(path, entries, unsaved);
        _lastEntry = null; // even if the playing video happens to be in it, nothing was watched from this playlist yet
    }
    private static long Ticks(string path) => FileStamp.Of(path)?.ModifiedTicks ?? 0;
    private int _continued;
    /// <summary>Plays the playlist from the video that was on last, or from the beginning.</summary>
    internal async Task<bool> StartPlaylist()
    {
        ShowList(true);
        int count = _playlist.Entries.Count, last = _preferences.Resume && _preferences.History ? _playlist.IndexOf(_lastEntry) : -1;
        // It was watched to its end: go on with the next one, after the last one from the beginning.
        if (last >= 0 && _preferences.Progress(_playlist.Entries[last].Location) >= 1) last++;
        int start = Playable(Math.Max(0, last));
        if (start < 0) start = Playable(0);
        if (start < 0)
        {
            ShowStartList(true);
            ShowStatus(count == 0 ? Loc.T("This playlist is empty.", "Diese Playlist ist leer.") : Loc.T("None of the videos in this playlist can be found.", "Keines der Videos dieser Playlist ist zu finden."));
            return false;
        }
        var entry = _playlist.Entries[start];
        var play = Play(true, start, false);
        _continued = start > Playable(0) ? _playRequest : 0;
        await play;
        bool started = ReferenceEquals(_entry, entry);
        if (started && _continued == _playRequest && StatusToast.Visibility != Visibility.Visible) ShowContinued(0);
        return started;
        int Playable(int from) { for (int i = from; i < count; i++) if (_playlist.Entries[i].Playable) return i; return -1; }
    }
    private void ShowContinued(long time) => ShowStatus(Loc.T($"Goes on with video {_index + 1} of {_files.Count}", $"Weiter mit Video {_index + 1} von {_files.Count}") + (time > 0 ? Loc.T(" at ", " bei ") + Ui.Time(time) : ""),
        Loc.T("From the beginning", "Von vorn"), () => { if (_inPlaylist && _playlist.Entries.ToList().FindIndex(e => e.Playable) is >= 0 and var first) PlayIndex(first, true); });
    private void ShowResumed(long time)
    {
        if (_continued == _playRequest && !_detached) ShowContinued(time);
        else ShowStatus(Loc.T("Resumed at ", "Weiter bei ") + Ui.Time(time), Loc.T("Start over", "Von vorn"), Restart);
    }
    private async Task NewPlaylist()
    {
        if (!await MayReplacePlaylist() || _closing) return;
        LoadPlaylist(null, [], 0);
        ShowList(true);
    }

    private bool _asking;
    /// <summary>Tests answer questions here: the heading in, the number of the button out.</summary>
    internal Func<string, int>? TestAnswer { get; set; }
    private int Ask(string heading, string text, params string[] buttons)
    {
        if (TestAnswer is { } answer) return answer(heading);
        _asking = true;
        try { return NoticeWindow.Ask(this, heading, text, buttons); }
        finally { _asking = false; }
    }
    /// <summary>Asks before unsaved changes would be lost.</summary>
    private async Task<bool> MayReplacePlaylist()
    {
        if (!_playlist.Unsaved) return true;
        if (_asking) return false; // the question is already open
        return Ask(_playlist.Path is null ? Loc.T("Save your playlist first?", "Deine Playlist vorher speichern?") : Loc.T($"Save the changes to “{_playlist.Name}” first?", $"Änderungen an „{_playlist.Name}“ vorher speichern?"),
            Loc.T("Otherwise they are lost, because another playlist takes its place.", "Sonst gehen sie verloren, weil eine andere Playlist an ihre Stelle kommt."),
            Loc.T("Save", "Speichern"), Loc.T("Don't save", "Nicht speichern"), Loc.T("Cancel", "Abbrechen")) switch
        {
            0 => await SavePlaylist(),
            1 => true,
            _ => false
        };
    }
    /// <summary>Luma writes .m3u8 only; a playlist opened from another format gets a new file.</summary>
    internal async Task<bool> SavePlaylist()
    {
        if (_playlist.Path is { } path && Path.GetExtension(path).Equals(PlaylistFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            if (_playlist.Unsaved)
            {
                long now = await Task.Run(() => Ticks(path));
                if (now != 0 && now != _playlistTicks)
                {
                    if (_asking) return false; // the question is already open
                    switch (Ask(Loc.T($"“{_playlist.Name}” was changed by another program.", $"„{_playlist.Name}“ wurde von einem anderen Programm geändert."),
                        Loc.T("If you save now, the changes made there are lost.", "Wenn du jetzt speicherst, gehen die Änderungen von dort verloren."),
                        Loc.T("Save as…", "Speichern unter…"), Loc.T("Replace", "Ersetzen"), Loc.T("Cancel", "Abbrechen")))
                    {
                        case 0: return await SavePlaylistAs();
                        case 1: break;
                        default: return false;
                    }
                }
                return await WritePlaylist(path);
            }
            ShowOsd("\uE73E", Loc.T("The playlist is already saved", "Die Playlist ist schon gespeichert"));
            return true;
        }
        return await SavePlaylistAs();
    }
    private async Task<bool> SavePlaylistAs()
    {
        if (_playlist.Entries.Count == 0) { ShowStatus(Loc.T("The playlist is still empty.", "Die Playlist ist noch leer.")); return false; }
        var dialog = new SaveFileDialog { Title = Loc.T("Save playlist", "Playlist speichern"), Filter = $"Playlist (*{PlaylistFile.Extension})|*{PlaylistFile.Extension}", DefaultExt = PlaylistFile.Extension, FileName = _playlist.Name, InitialDirectory = PlaylistFolder };
        if (dialog.ShowDialog(this) != true) return false;
        var path = dialog.FileName;
        if (!Path.GetExtension(path).Equals(PlaylistFile.Extension, StringComparison.OrdinalIgnoreCase))
        {
            path += PlaylistFile.Extension;
            // Windows asked about the name that was typed, not about this one.
            if (File.Exists(path) && Ask(Loc.T($"“{Path.GetFileName(path)}” already exists.", $"„{Path.GetFileName(path)}“ gibt es schon."), Loc.T("Replace this file?", "Diese Datei ersetzen?"), Loc.T("Replace", "Ersetzen"), Loc.T("Cancel", "Abbrechen")) != 0) return false;
        }
        return await WritePlaylist(path);
    }
    internal async Task<bool> WritePlaylist(string path)
    {
        var entries = _playlist.Entries;
        try
        {
            _playlistTicks = await Task.Run(() => { PlaylistFile.Write(path, entries); return Ticks(path); });
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            ShowStatus(Loc.T("The playlist could not be saved: ", "Die Playlist konnte nicht gespeichert werden: ") + ex.Message, Loc.T("Save as…", "Speichern unter…"), () => _ = SavePlaylistAs());
            return false;
        }
        _playlist.Saved(path, entries);
        RememberPlaylist();
        ShowStatus(Loc.T("Playlist saved: ", "Playlist gespeichert: ") + Path.GetFileName(path), Loc.T("Show in folder", "Im Ordner zeigen"), () => ShowInFolder(path));
        return true;
    }
    private void RememberPlaylist() { if (_playlist.Path is { } path) _preferences.Remember(new RecentPlaylist(path, _playlist.Entries.Count, _playlist.IndexOf(_lastEntry))); }

    // ---- Between two starts ----
    private string SessionFile => _settingsPath is null ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LumaPlayer", "playlist.json") : _settingsPath + ".playlist.json";
    private bool _sessionLoaded, _sessionQueued, _lengthsAdded;
    private string? _sessionText;
    private (IReadOnlyList<PlaylistEntry>?, string?, bool, int, bool) _sessionState;
    /// <summary>True when a restart for an update interrupted it, so that it goes on by itself.</summary>
    internal bool RestorePlaylist()
    {
        var session = PlaylistSession.Load(SessionFile);
        _sessionLoaded = true;
        if (session is null) return false;
        var entries = session.ToEntries();
        LoadPlaylist(session.Path, entries, session.FileTicks, session.Unsaved);
        if (session.Current >= 0 && session.Current < entries.Count) _lastEntry = entries[session.Current];
        _ = CheckRestored();
        return session.Continue;
    }
    /// <summary>Another program may have changed or deleted the file in the meantime.</summary>
    private async Task CheckRestored()
    {
        var entries = _playlist.Entries;
        if (_playlist is { Path: { } path, Unsaved: false })
        {
            long before = _playlistTicks;
            var (ticks, gone, read) = await Task.Run(() =>
            {
                long now = Ticks(path);
                List<PlaylistEntry>? changed = null;
                if (now != 0 && now != before) try { changed = PlaylistFile.Read(path); } catch (Exception ex) when (IsFileError(ex)) { }
                return (now, now == 0 && Directory.Exists(Path.GetDirectoryName(path)), changed);
            });
            // Whoever has already begun to use the list keeps what is there.
            if (_closing || !ReferenceEquals(entries, _playlist.Entries) || _inPlaylist) return;
            int last = _playlist.IndexOf(_lastEntry);
            if (read is not null) LoadPlaylist(path, read, ticks);
            else if (gone) LoadPlaylist(path, entries, 0, true); // only Luma still has it, so it counts as not saved
            if (last >= 0 && last < _playlist.Entries.Count) _lastEntry = _playlist.Entries[last];
        }
        await LookFor(_playlist.Entries);
    }
    private void SaveSessionLater()
    {
        if (_sessionQueued || !_sessionLoaded) return;
        _sessionQueued = true;
        Dispatcher.BeginInvoke(() => { _sessionQueued = false; if (!_closing) SavePlaylistSession(); }, DispatcherPriority.Background);
    }
    private void SavePlaylistSession()
    {
        if (!_sessionLoaded) return; // never replace what was not read yet
        bool goesOn = _restartAfterUpdate && _inPlaylist && _index >= 0;
        int current = _preferences.History || goesOn ? _playlist.IndexOf(_lastEntry) : -1;
        var state = (_playlist.Entries, _playlist.Path, _playlist.Unsaved, current, goesOn);
        if (state == _sessionState && !_lengthsAdded) return;
        if (_playlist.Path is { } path && _preferences.Playlists.Exists(p => p.Path == path)) RememberPlaylist();
        var session = PlaylistSession.Of(_playlist, current, _playlistTicks);
        session.Continue = goesOn;
        if (session.Save(SessionFile, ref _sessionText)) (_sessionState, _lengthsAdded) = (state, false);
    }

    // ---- Files on disk ----
    private DateTime _lastLook;
    private bool _looking, _filling;
    private readonly HashSet<PlaylistEntry> _measuredEntries = [];
    /// <summary>Files may have come or gone while another program was used.</summary>
    private Task CheckPlaylistFiles() => (DateTime.UtcNow - _lastLook).TotalSeconds > 3 ? LookFor(_playlist.Entries) : Task.CompletedTask;
    private void CheckMissingAgain()
    {
        if (!_inPlaylist && !(_playlistShown && ListVisible)) return;
        var missing = _playlist.Entries.Where(e => e.IsLocal && e.Missing).ToList();
        if (missing.Count > 0) _ = LookFor(missing);
    }
    internal async Task LookFor(IReadOnlyList<PlaylistEntry> entries)
    {
        // One disconnected drive must not pile up requests; a single entry is one the user has clicked.
        if (entries.Count == 0 || (_looking && entries.Count > 1)) return;
        _looking = true;
        try
        {
            var found = await Task.Run(() => PlaylistFile.Look(entries));
            _lastLook = DateTime.UtcNow;
            if (_closing || !PlaylistFile.Apply(found)) return;
            _playlist.RefreshFiles();
            PlaylistView.Refresh();
            UpdateNavigation();
            _ = FillLengths();
        }
        finally { _looking = false; }
    }
    /// <summary>Lengths come from Windows and are only read for videos whose playlist did not name them.</summary>
    private async Task FillLengths()
    {
        if (_filling) return;
        _filling = true;
        try
        {
            while (!_closing && _playlist.Entries.Where(e => e.Length == 0 && e.Playable && !_measuredEntries.Contains(e)).Take(40).ToList() is { Count: > 0 } open)
            {
                _measuredEntries.UnionWith(open);
                var files = await Task.Run(() => MediaDurations.Fill(open.Select(e => e.File)));
                if (_closing) return;
                foreach (var (entry, file) in open.Zip(files)) if (file.Duration is { } length && entry.Length == 0) (entry.Length, _lengthsAdded) = ((long)length.TotalMilliseconds, true);
                PlaylistView.Refresh();
            }
            _measuredEntries.IntersectWith(_playlist.Entries);
        }
        finally { _filling = false; }
    }
}

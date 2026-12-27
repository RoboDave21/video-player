using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using LibVLCSharp.Shared;

namespace Luma;
// The user's playlist: files, the two lists side by side, adding, editing, playing, saving and restoring.
internal sealed partial class SmokeTest
{
    private Playlist List => window.TestPlaylist;
    private string[] Names => List.Entries.Select(e => e.Name).ToArray();
    private bool Is(params string[] names) => Names.SequenceEqual(names);

    private async Task Playlists()
    {
        var home = Path.Combine(Path.GetDirectoryName(reportPath)!, "playlist");
        var sample = Path.Combine(folder, "Episode 1.mp4");
        string Make(string name) { var path = Path.Combine(home, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.Copy(sample, path, true); return path; }
        await PlaylistFiles(Path.Combine(home, "files"), sample);
        await PlaylistEditing(Make);
        await PlaylistPlaying(home, Make);
        await PlaylistKeeping(home, Make);
    }

    // ---- Files ----
    private async Task PlaylistFiles(string home, string sample)
    {
        string Make(string name) { var path = Path.Combine(home, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); if (!File.Exists(path)) File.Copy(sample, path); return path; }
        var lists = Path.Combine(home, "Listen");
        string[] below = [Make(@"Listen\Größe & Übung 1.mp4"), Make(@"Listen\Unter ordner\100% #1.mp4"), Make(@"Listen\ä%20b.mp4"), Make(@"Listen\#Anfang.mp4")];
        string above = Make("Oben #2 ß.mp4"), missing = Path.Combine(lists, "fehlt.mp4");
        var file = Path.Combine(lists, "Meine Übersicht.m3u8");
        List<PlaylistEntry> entries = [.. below.Select(p => new PlaylistEntry(p)), new(above) { Title = "Eigener Titel, mit Komma", Length = 61400, Extra = ["#EXTVLCOPT:start-time=5"] }, new(missing), new("https://example.org/a%20b.mp4") { Title = "Netz" }];
        PlaylistFile.Write(file, entries);
        var bytes = File.ReadAllBytes(file);
        var text = Encoding.UTF8.GetString(bytes);
        Check(bytes[0] == '#' && text.StartsWith("#EXTM3U\r\n") && !File.Exists(file + ".tmp"), "A playlist is written as UTF-8 without a mark in front");
        Check(text.Contains("\r\nGröße & Übung 1.mp4\r\n") && text.Contains("\r\nUnter%20ordner/100%25%20%231.mp4\r\n") && text.Contains($"\r\n{above}\r\n"), "Files below the playlist are relative, others absolute");
        Check(text.Contains("#EXTINF:61,Eigener Titel, mit Komma\r\n#EXTVLCOPT:start-time=5\r\n"), "Titles, lengths and unknown lines are written back");
        var read = PlaylistFile.Read(file);
        Check(read.Select(e => e.Location).SequenceEqual(entries.Select(e => e.Location)), "A saved playlist reads back with the same files in the same order");
        Check(read[4] is { Title: "Eigener Titel, mit Komma", Length: 61000, Extra.Count: 1 } && read[5].Missing && !read[0].Missing && read[0].File.Size > 0 && read[6] is { IsLocal: false, Playable: false, Name: "Netz" }, "Titles, missing files and internet addresses are recognised");

        // VLC's own reader has to find the same files.
        using (var media = new Media(window.TestVlc, file, FromType.FromPath))
        {
            await media.Parse(MediaParseOptions.ParseLocal, 10000);
            using var items = media.SubItems;
            await WaitFor(() => items.Count == entries.Count, "VLC reads the saved playlist");
            var seen = new List<string>();
            for (int i = 0; i < items.Count; i++) { using var item = items[i]!; seen.Add(PlaylistFile.Locate(item.Mrl, "C:\\")); }
            _results.Add("INFO VLC sees " + string.Join(" | ", seen.Select(Path.GetFileName)));
            Check(seen.Take(6).SequenceEqual(entries.Take(6).Select(e => e.Location), StringComparer.OrdinalIgnoreCase), "VLC finds every file, with umlauts, # and % in the name");
        }

        // As VLC writes them: percent-encoded, relative or as file:/// addresses.
        string Uri(string path) => new Uri("file:///" + System.Uri.EscapeDataString(path.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":")).AbsoluteUri;
        var vlc = Path.Combine(lists, "vlc.m3u8");
        File.WriteAllText(vlc, $"#EXTM3U\n#EXTINF:32,{"Größe"}\nGr%C3%B6%C3%9Fe%20%26%20%C3%9Cbung%201.mp4\n#EXTINF:-1,x\n{Uri(above)}\n#EXTINF:12 tvg-id=\"a,b\",Name\n{Uri(below[1])}\n\n{below[2]}\n");
        read = PlaylistFile.Read(vlc);
        Check(read.Select(e => e.Location).SequenceEqual([below[0], above, below[1], below[2]]) && read.All(e => !e.Missing), "A playlist from VLC is read, with encoded names and file addresses");
        Check(read[0].Length == 32000 && read[1].Length == 0 && read[2] is { Length: 12000, Title: "Name" }, "Its lengths and titles are taken over");
        var old = Path.Combine(lists, "alt.m3u");
        File.WriteAllBytes(old, CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes("Größe & Übung 1.mp4\r\n.\\Unter ordner\\100% #1.mp4\r\n..\\Oben #2 ß.mp4"));
        Check(PlaylistFile.Read(old).Select(e => e.Location).SequenceEqual([below[0], below[1], above]), "An old .m3u without UTF-8 is read");
        var xspf = Path.Combine(lists, "liste.xspf");
        File.WriteAllText(xspf, $"<?xml version=\"1.0\" encoding=\"UTF-8\"?><playlist xmlns=\"http://xspf.org/ns/0/\" version=\"1\"><title>x</title><trackList><track><location>{Uri(below[0])}</location><title>Eins</title><duration>32100</duration></track><track><location>{Uri(above)}</location></track></trackList></playlist>");
        read = PlaylistFile.Read(xspf);
        Check(read.Count == 2 && read[0] is { Title: "Eins", Length: 32100 } && read[0].Location == below[0] && read[1].Location == above, "VLC's .xspf is read");
        Check(PlaylistFile.Locate(@"\\server\Filme\a #1.mkv", lists) == @"\\server\Filme\a #1.mkv" && PlaylistFile.Locate("file://server/Filme/a%20b.mkv", lists) == @"\\server\Filme\a b.mkv" && PlaylistFile.Locate("file:////server/Filme/a.mkv", lists) == @"\\server\Filme\a.mkv" && PlaylistFile.Locate("rtsp://cam/1", lists) == "rtsp://cam/1", "Network paths and addresses are understood");
        static bool Refused(string path) { try { PlaylistFile.Read(path); return false; } catch (InvalidDataException ex) { return ex.Message.Length > 10; } }
        var stream = Path.Combine(lists, "stream.m3u8");
        File.WriteAllText(stream, "#EXTM3U\n#EXT-X-TARGETDURATION:10\n#EXTINF:9,\na.ts\n");
        var broken = Path.Combine(lists, "kaputt.xspf");
        File.WriteAllText(broken, "<playlist><trackList>");
        Check(Refused(stream) && Refused(broken), "Stream descriptions and damaged files are refused with a reason");

        // The place tells videos of the same name apart.
        var places = Playlist.Places([new(@"C:\Serie\Staffel 1\Folge.mkv"), new(@"C:\Serie\Staffel 2\Folge.mkv"), new(@"D:\A\DVD\Film.mkv"), new(@"D:\B\DVD\Film.mkv")]);
        Check(places.SequenceEqual([@"Staffel 1", @"Staffel 2", @"A\DVD", @"B\DVD"]), "Videos of the same name show as much of their folder as needed");
    }

    // ---- Adding and editing ----
    private async Task PlaylistEditing(Func<string, string> make)
    {
        string[] a = [make(@"Filme\Film 1.mp4"), make(@"Filme\Film 2.mp4"), make(@"Filme\Film 10.mp4")];
        string sub = make(@"Filme\Extras\Zugabe.mp4"), other = make(@"Andere\Film 1.mp4");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(a[0])!, "text.txt"), "x");
        await Open("Episode 2.mp4");
        Check(!window.PlaylistShown && window.Library.IsVisible && !window.InPlaylist && window.FolderPlays.Visibility == Visibility.Visible && window.PlaylistPlays.Visibility != Visibility.Visible, "A video opens its folder, and the folder tab shows that it plays");
        int starts = 0;
        EventHandler<EventArgs> onPlaying = (_, _) => Interlocked.Increment(ref starts);
        Player.Playing += onPlaying;
        long before = Player.Time;
        Click(window.PlaylistTab);
        window.UpdateLayout();
        Check(window.PlaylistShown && window.PlaylistView.IsVisible && !window.Library.IsVisible && window.PlaylistView.Empty.IsVisible, "The other tab shows the empty playlist and explains it");
        Check(!window.InPlaylist && window.CurrentIndex == 1 && window.FolderPlays.Visibility == Visibility.Visible, "It still says that the folder plays");
        await WaitFor(() => Player.Time > before + 500, "Looking at the other list does not interrupt the video");
        Check(starts == 0 && !List.Unsaved, "Nothing was started again");

        Click(window.FolderTab);
        window.UpdateLayout();
        var row = window.Library.Rows[2];
        Check(row.ActionIcon == "\uE710" && !row.Included, "Videos of the folder offer a plus");
        window.Library.FileList.TestAction(row);
        Check(Is("Episode 10") && row.Included && List.Unsaved && window.PlaylistCount.Text == "1", "The plus adds the video and becomes a tick");
        window.UpdateLayout();
        Check(row.IncludedTip.Length > 0, "A sign in the row shows it all the time");
        window.Library.FileList.TestAction(row);
        Check(Is() && !row.Included && window.StatusAction.IsVisible, "The tick takes it out again and offers to undo that");
        Click(window.StatusAction);
        Check(Is("Episode 10") && row.Included, "Undo in the message brings it back");
        window.Execute(PlayerCommand.AddToPlaylist);
        Check(Is("Episode 10", "Episode 2") && !window.InPlaylist, "Q adds the current video and changes nothing about playback");
        window.Execute(PlayerCommand.AddToPlaylist);
        Check(List.Entries.Count == 2, "Q does not add it twice");
        window.Library.FileList.Select(window.Library.Rows);
        var all = window.FolderRowMenu();
        Check(all.Items.OfType<MenuItem>().Count() == 2, "Several selected videos can be added together");
        Choose(all, 0);
        Check(Is("Episode 10", "Episode 2", "Episode 1") && window.StatusLabel.Text.Contains('2'), "Videos that are already there are left out and counted");
        Choose(all, 0);
        Check(List.Entries.Count == 3 && window.StatusAction.IsVisible, "Adding the same again asks first");
        Click(window.StatusAction);
        Check(List.Entries.Count == 6, "They can be added a second time on request");
        window.Execute(PlayerCommand.UndoPlaylist);
        Check(List.Entries.Count == 3, "Ctrl+Z undoes it");
        Check(Player.IsPlaying && starts == 0 && window.CurrentIndex == 1, "Editing the playlist does not touch the folder that plays");

        window.ShowList(true);
        List.Clear();
        await window.AddPaths([a[2], a[0], a[1]]);
        Check(Is("Film 1", "Film 2", "Film 10"), "Files dropped together keep the order of their folder");
        List.Clear();
        await window.AddPaths([Path.GetDirectoryName(a[0])!]);
        Check(Is("Film 1", "Film 2", "Film 10", "Zugabe"), "A folder brings its videos and those of its subfolders");
        await window.AddPaths([other], List.Entries[1]);
        Check(Is("Film 1", "Film 1", "Film 2", "Film 10", "Zugabe") && List.Entries[1].Location == other, "Videos are put where they are dropped");
        window.UpdateLayout();
        Check(window.PlaylistView.Rows[0].Detail.StartsWith("Filme") && window.PlaylistView.Rows[1].Detail.StartsWith("Andere"), "Every row names its folder");
        await window.AddPaths([Path.Combine(Path.GetDirectoryName(a[0])!, "text.txt")]);
        Check(List.Entries.Count == 5 && window.StatusToast.IsVisible, "Other files are refused with a message");
        await WaitFor(() => List.Entries.All(e => e.Length > 20000), "The lengths appear by themselves");

        // The list as such: selection, reordering, removing.
        var view = window.PlaylistView.FileList;
        view.Select([window.PlaylistView.Rows[0], window.PlaylistView.Rows[2]]);
        Check(List.Step(window.PlaylistView.Selected, 1) && Is("Film 1", "Film 10", "Film 1", "Film 2", "Zugabe"), "A selection moves down together");
        Check(window.PlaylistView.Selected.Select(e => e.Name).SequenceEqual(["Film 1", "Film 2"]), "The selection stays on the moved videos");
        window.Execute(PlayerCommand.UndoPlaylist);
        List.Move([List.Entries[4]], 0);
        Check(Is("Zugabe", "Film 1", "Film 1", "Film 2", "Film 10") && !List.Step([List.Entries[0]], -1), "The first one cannot go further up");
        window.UpdateLayout();
        await Task.Delay(100);
        ListBoxItem Item(int i) => (ListBoxItem)view.ItemContainerGenerator.ContainerFromIndex(i);
        Func<IInputElement, Point> At(int i, double part) { var point = Item(i).TranslatePoint(new(40, Item(i).ActualHeight * part), window.PlaylistView); return to => window.PlaylistView.TranslatePoint(point, (UIElement)to); }
        window.TestDrag([window.PlaylistView.Rows[0]]);
        Check(window.OverList(false, false, At(2, .2)) == DragDropEffects.Move && window.PlaylistView.GapLine.IsVisible, "Dragging shows where the video will be");
        await window.DropOnList(null, false, At(2, .2));
        Check(Is("Film 1", "Zugabe", "Film 1", "Film 2", "Film 10") && !window.PlaylistView.GapLine.IsVisible, "Dropping moves it there");
        window.UpdateLayout();
        window.TestDrag([window.PlaylistView.Rows[1]]);
        await window.DropOnList(null, false, At(4, .9));
        Check(Is("Film 1", "Film 1", "Film 2", "Film 10", "Zugabe"), "It can be dropped behind the last one");
        window.TestDrag(null);
        // From outside, over the folder's list.
        window.ShowList(false);
        Check(window.OverList(true, false, _ => new(50, 20)) == DragDropEffects.Copy && window.PlaylistShown, "Holding files over the list shows the playlist");
        window.TestEndDrag();
        Check(!window.PlaylistShown, "Going away again shows the folder as before");
        window.OverList(true, false, _ => new(50, 20));
        await window.DropOnList([Path.Combine(folder, "Episode 1.mp4")], false, _ => new(50, 5000));
        Check(window.PlaylistShown && Names[^1] == "Episode 1" && window.CurrentIndex == 1 && !window.InPlaylist, "Dropping on the list adds without starting anything");
        window.ShowList(false);
        window.TestDrag([window.Library.Rows[2]]);
        Check(window.OverList(false, false, _ => new(50, 20)) == DragDropEffects.None && window.OverList(false, true, _ => new(50, -20)) == DragDropEffects.Copy, "Videos of the folder are dragged to the playlist's tab");
        await window.DropOnList(null, true, _ => new(50, -20));
        window.TestDrag(null);
        Check(!window.PlaylistShown && Names[^1] == "Episode 10", "Dropped on the tab they are added and the folder stays in view");

        window.ShowList(true);
        window.PlaylistView.FilterBox.Text = "film 1";
        Check(window.PlaylistView.VisibleCount == 3 && List.Entries.Count == 7, "The filter only changes what is shown");
        List.Step([List.Entries[1]], 1, window.PlaylistView.VisibleEntries);
        Check(Names[3] == "Film 1", "With a filter, moving passes over what is hidden");
        window.PlaylistView.FilterBox.Clear();
        List.SortByName();
        Check(Is("Episode 1", "Episode 10", "Film 1", "Film 1", "Film 2", "Film 10", "Zugabe"), "Sorting by name is a single step");
        window.Execute(PlayerCommand.UndoPlaylist);
        Check(!Is("Episode 1", "Episode 10", "Film 1", "Film 1", "Film 2", "Film 10", "Zugabe"), "and can be undone");

        // Real key messages, if the window can have the focus right now.
        window.UpdateLayout();
        view.SelectedIndex = 0;
        SetFocus(MainHandle);
        view.FocusRow(window.PlaylistView.Rows[0]);
        if (view.IsKeyboardFocusWithin)
        {
            var (first, second) = (List.Entries[0], List.Entries[1]);
            await Press(Key.Down, ModifierKeys.Alt);
            Check(List.Entries[1] == first && List.Entries[0] == second, "Alt+Down moves the selected video");
            await Task.Delay(100);
            await Press(Key.Up, ModifierKeys.Alt);
            Check(List.Entries[0] == first, "Alt+Up moves it back, the focus stays in the list");
            await Task.Delay(100);
            int count = List.Entries.Count;
            await Press(Key.Delete);
            Check(List.Entries.Count == count - 1 && List.Entries[0] == second && window.PlaylistView.Selected.SequenceEqual([second]), "Delete removes it and selects the next one");
            await Press(Key.Z, ModifierKeys.Control);
            Check(List.Entries[0] == first, "Ctrl+Z brings it back");
            double volume = window.Volume.Value;
            await Press(Key.Down);
            Check(window.Volume.Value == volume - 5, "The arrow keys alone still control the player");
        }
        else _results.Add("SKIP keys in the playlist: another program has the focus");
        var menu = window.PlaylistMenu();
        Choose(menu, menu.Items.OfType<MenuItem>().Count() - 1);
        Check(Is() && window.StatusAction.IsVisible && List.Undoable == PlaylistEdit.Clear, "Clearing offers to undo it");
        Click(window.StatusAction);
        Check(List.Entries.Count == 7, "Undo brings the whole list back");
        Check(Player.IsPlaying && starts == 0, "All of this did not interrupt the video");
        Player.Playing -= onPlaying;
    }
    private static void Choose(ContextMenu menu, int index) => menu.Items.OfType<MenuItem>().ElementAt(index).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    // ---- Playing ----
    private async Task PlaylistPlaying(string home, Func<string, string> make)
    {
        List.Clear();
        await window.AddPaths([Path.Combine(folder, "Episode 2.mp4")]);
        string one = make(@"Spiel\Eins.mp4"), two = make(@"Spiel\Zwei.mp4"), three = make(@"Spiel\Drei.mp4");
        await window.AddPaths([one]);
        await window.AddPaths([two]);
        await window.AddPaths([three]);
        Check(Is("Episode 2", "Eins", "Zwei", "Drei"), "A playlist with videos from two folders");
        await WaitFor(() => Playing, "The folder plays");
        int starts = 0;
        EventHandler<EventArgs> onPlaying = (_, _) => Interlocked.Increment(ref starts);
        Player.Playing += onPlaying;
        long time = Player.Time;
        ((Action)(() => ClickRow(0)))();
        Check(window.InPlaylist && window.CurrentIndex == 0 && window.Files.Count == 4 && window.PlaylistPlays.IsVisible && window.FolderPlays.Visibility != Visibility.Visible, "Clicking the running video in the playlist goes on from there");
        await WaitFor(() => Player.Time > time + 300, "The video runs on");
        Check(starts == 0 && window.PlaylistView.Rows[0].IsPlaying && window.Library.Rows.All(r => !r.IsPlaying), "It was not started again, and only the playlist marks it");
        Check(window.SourceText.Text.Contains("1") && window.SourceText.Text.Contains(List.Name) && window.SourceIcon.Text == "\uE8FD", "The title bar names the playlist");
        Player.Playing -= onPlaying;
        window.ShowList(false);
        Check(window.Library.IsVisible && window.InPlaylist && window.Library.Rows.Count == 3, "The folder can be looked at while the playlist plays");
        window.ShowList(true);
        window.Execute(PlayerCommand.Next);
        await WaitFor(() => Playing && window.CurrentPath == one, "Next goes on in the playlist, into another folder");
        await window.RefreshFolder(true);
        Check(window.InPlaylist && window.CurrentIndex == 1 && window.Files.Count == 4, "Changes in the folder do not affect the playlist");
        window.AutoNext.IsChecked = true;
        Player.Position = .98f;
        await WaitFor(() => Playing && window.CurrentPath == two, "At the end the next video of the playlist follows");

        // A file that is gone is marked and passed over.
        var away = three + ".weg";
        File.Move(three, away);
        var extra = make(@"Spiel\Vier.mp4");
        await window.AddPaths([extra]);
        window.Execute(PlayerCommand.Next);
        await WaitFor(() => Playing && window.CurrentPath == extra, "A missing file is skipped");
        Check(List.Entries[3] is { Missing: true } && List.Entries.Count == 5 && window.PlaylistView.Rows[3].Unplayable && window.StatusLabel.Text.Contains("Drei"), "It stays in the list, marked, and the message names it");
        await window.ChooseFromPlaylist(List.Entries[3]);
        Check(window.CurrentPath == extra && Player.IsPlaying && window.StatusLabel.Text.Contains(three), "Clicking a missing file explains it and interrupts nothing");
        window.Execute(PlayerCommand.Previous);
        await WaitFor(() => Playing && window.CurrentPath == two, "Backwards it is skipped as well");
        File.Move(away, three);
        await window.LookFor(List.Entries);
        Check(!List.Entries[3].Missing && !window.PlaylistView.Rows[3].Unplayable, "Once it is back it can be played again");
        List.Insert(5, [new("https://example.org/film.mp4")]);
        window.PlayIndex(4);
        await WaitFor(() => Playing && window.CurrentPath == extra, "The last video that can be played");
        Check(!window.NextButton.IsEnabled && !window.Navigate(1), "Behind it there is only an internet address, so this is the end");
        window.AutoNext.IsChecked = false;
        window.TestPreferences.Repeat = RepeatMode.Off;
        Click(window.RepeatButton);
        Check(((string)window.RepeatButton.ToolTip).StartsWith(Loc.T("Repeat all", "Alle wiederholen")) && window.NextButton.IsEnabled, "Repeat all names both lists");
        Player.Position = .98f;
        await WaitFor(() => Playing && window.CurrentIndex == 0 && window.InPlaylist, "Repeat all starts the playlist again");
        Click(window.RepeatButton);
        Click(window.RepeatButton);
        window.AutoNext.IsChecked = true;

        // Moving and removing the video that plays.
        window.PlayIndex(1, true);
        await WaitFor(() => Playing && window.CurrentPath == one, "Another video of the playlist");
        time = Player.Time;
        List.Move([List.Entries[1]], 4);
        Check(window.CurrentIndex == 3 && window.CurrentPath == one && window.PlaylistView.Rows[3].IsPlaying, "The playing video can be moved");
        window.RemoveEntries([List.Entries[3]]);
        Check(window.CurrentPath == one && window.TitleLabel.Text == "Eins" && window.PlaylistView.Rows.All(r => !r.IsPlaying) && window.NextButton.IsEnabled, "Removed from the list, it plays on");
        await WaitFor(() => Player.Time > time + 300, "without a break");
        window.Execute(PlayerCommand.UndoPlaylist);
        Check(window.CurrentIndex == 3 && window.PlaylistView.Rows[3].IsPlaying, "Undo puts it back in its place");
        window.RemoveEntries([List.Entries[3]]);
        Player.Position = .98f;
        await WaitFor(() => Playing && window.CurrentPath == extra && window.CurrentIndex == 3, "At its end the video that followed it comes next");
        window.RemoveEntries(List.Entries.ToList());
        Check(List.Entries.Count == 0 && Player.IsPlaying && !window.NextButton.IsEnabled && !window.PreviousButton.IsEnabled, "Even an emptied playlist lets the video finish");
        window.Execute(PlayerCommand.AddToPlaylist);
        Check(Is("Vier") && window.CurrentIndex == 0 && window.PlaylistView.Rows[0].IsPlaying, "Adding the video again attaches it");
        // Its folder has never been open.
        await window.TestStop();
        Check(window.PlaylistShown || !window.Library.Head.IsVisible, "The start screen has no folder");
        await window.StartPlaylist();
        await WaitFor(() => Playing && window.InPlaylist, "The playlist starts without a folder");
        Click(window.FolderTab);
        await WaitFor(() => window.Library.Rows.Count == 4 && window.InPlaylist, "The folder tab then shows the folder of the playing video");
        int index = window.Library.Rows.ToList().FindIndex(r => r.Path == extra);
        window.UpdateLayout();
        var item = (ListBoxItem)window.Library.FileList.ItemContainerGenerator.ContainerFromIndex(index);
        SendMouse(item, Mouse.PreviewMouseDownEvent);
        SendMouse(item, Mouse.PreviewMouseUpEvent);
        Check(!window.InPlaylist && window.CurrentIndex == index && window.Files.Count == 4 && List.Entries.Count == 1, "From there the folder takes over, the playlist stays as it is");

        void ClickRow(int i)
        {
            window.UpdateLayout();
            var clicked = (ListBoxItem)window.PlaylistView.FileList.ItemContainerGenerator.ContainerFromIndex(i);
            SendMouse(clicked, Mouse.PreviewMouseDownEvent);
            SendMouse(clicked, Mouse.PreviewMouseUpEvent);
        }
    }

    // ---- Saving, opening, restoring ----
    private async Task PlaylistKeeping(string home, Func<string, string> make)
    {
        string one = make(@"Spiel\Eins.mp4"), two = make(@"Spiel\Zwei.mp4"), three = make(@"Spiel\Drei.mp4");
        int asked = 0, answer = 2;
        window.TestAnswer = _ => { asked++; return answer; };
        List.Clear();
        await window.AddPaths([one]);
        await window.AddPaths([two]);
        Check(List is { Unsaved: true, Path: null } && window.PlaylistView.SaveButton.IsVisible | !window.PlaylistShown, "A new list counts as not saved");
        window.ShowList(true);
        var file = Path.Combine(home, "Spiel", "Abend.m3u8");
        Check(await window.WritePlaylist(file) && !List.Unsaved && List.Name == "Abend" && window.PlaylistView.SaveButton.Visibility != Visibility.Visible, "Once saved it carries the name of its file");
        Check(File.ReadAllText(file).Contains("\nEins.mp4\r\n") && window.TestPreferences.Playlists[0].Path == file, "The file is written and remembered");
        await window.AddPaths([three]);
        Check(List.Unsaved && window.PlaylistView.SaveButton.IsVisible, "A change is shown as not saved");
        window.Execute(PlayerCommand.UndoPlaylist);
        Check(!List.Unsaved, "Undoing it makes the list the saved one again");
        window.Execute(PlayerCommand.UndoPlaylist);
        window.Execute(PlayerCommand.UndoPlaylist);
        await window.AddPaths([one]);
        await window.AddPaths([two]);
        await window.AddPaths([three]);
        Check(await window.SavePlaylist() && PlaylistFile.Read(file).Count == 3 && !List.Unsaved, "Ctrl+S writes the same file again");

        // Another program has written the file meanwhile.
        var ours = File.ReadAllText(file);
        File.WriteAllText(file, "#EXTM3U\r\nEins.mp4\r\n");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddSeconds(5));
        window.RemoveEntries([List.Entries[2]]);
        (asked, answer) = (0, 2);
        Check(!await window.SavePlaylist() && asked == 1 && List.Unsaved && PlaylistFile.Read(file).Count == 1, "Changes of another program are not replaced without asking");
        answer = 1;
        Check(await window.SavePlaylist() && asked == 2 && !List.Unsaved && PlaylistFile.Read(file).Count == 2, "They are replaced when the user wants that");
        window.Execute(PlayerCommand.UndoPlaylist);
        Check(await window.SavePlaylist() && asked == 2 && File.ReadAllText(file) == ours, "Luma's own saving does not count as another program");
        answer = 2;
        asked = 0;

        // Another playlist never takes unsaved changes away silently.
        var second = Path.Combine(home, "Zweite.m3u");
        File.WriteAllText(second, "Spiel\\Drei.mp4\r\nSpiel\\gibt es nicht.mp4\r\nSpiel\\Eins.mp4\r\n");
        window.RemoveEntries([List.Entries[2]]);
        Check(!await window.OpenVideo(second) && asked == 1 && List.Name == "Abend" && List.Entries.Count == 2, "Before unsaved changes are lost Luma asks, and cancelling keeps everything");
        answer = 0;
        Check(await window.OpenVideo(second) && asked == 2 && List.Name == "Zweite" && window.PlaylistShown && window.InPlaylist && window.CurrentPath == three && PlaylistFile.Read(file).Count == 2, "Saving first writes the old one and then opens the new one");
        await WaitFor(() => Playing, "An opened playlist starts playing");
        Check(List.Entries[1].Missing && !List.Unsaved, "A file that is missing in it is marked");
        window.Execute(PlayerCommand.Next);
        await WaitFor(() => Playing && window.CurrentPath == one, "and skipped");
        Check(!await window.OpenVideo(Path.Combine(home, "nicht da.m3u8")) && window.StatusToast.IsVisible && List.Name == "Zweite" && window.InPlaylist, "A playlist that cannot be opened changes nothing");
        window.RemoveEntries([List.Entries[1]]);
        answer = 1;
        Check(await window.OpenVideo(file) && asked == 3 && List.Name == "Abend" && PlaylistFile.Read(second).Count == 3, "Without saving, the old file stays as it was");
        await WaitFor(() => Playing && window.CurrentPath == one, "The playlist starts with its first video");
        window.Execute(PlayerCommand.Next);
        await WaitFor(() => Playing && window.CurrentPath == two && Player.Time > 2500, "Its second video plays");
        window.SavePreferences();
        Check(window.TestPreferences.Playlists[0] is { Count: 2, Current: 1 } && window.TestPreferences.Playlists.Count == 2, "Luma remembers how far the playlist was watched");

        // A single video leaves the playlist alone.
        await window.OpenVideo(Path.Combine(folder, "Episode 1.mp4"));
        await WaitFor(() => Playing, "A video opened in between");
        Check(!window.InPlaylist && !window.PlaylistShown && List.Name == "Abend" && List.Entries.Count == 2 && window.Files.Count == 3, "opens its folder and leaves the playlist as it is");

        // From Explorer, while Luma is running.
        string pipe = "Luma-test-" + Guid.NewGuid().ToString("N");
        using (var primary = new SingleInstance(pipe))
        {
            primary.Listen(args => { window.Dispatcher.BeginInvoke(() => window.Receive(args)); return true; });
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            start.ArgumentList.Add("--forward-test"); start.ArgumentList.Add(pipe); start.ArgumentList.Add(file);
            using var other = Process.Start(start)!;
            await other.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(20)).Token);
            Check(other.ExitCode == 0, "A second start hands over the playlist");
        }
        await WaitFor(() => window.InPlaylist && Playing && window.CurrentPath == two && Player.Time > 2000, "The running window opens it and goes on where it was");
        await WaitFor(() => window.StatusLabel.Text.Contains(Loc.T("video 2 of 2", "Video 2 von 2")) && window.StatusAction.IsVisible, "It says so and offers the beginning");
        Click(window.StatusAction);
        await WaitFor(() => Playing && window.CurrentPath == one && Player.Time < 2500, "From the beginning");

        // What is kept until the next start.
        await window.AddPaths([three]);
        window.SavePreferences();
        var kept = PlaylistSession.Load(window.TestSessionFile)!;
        Check(kept is { Unsaved: true, Current: 0, Entries.Count: 3, Continue: false } && kept.Path == file, "Closing without saving keeps the list, its file and the place");
        var session = File.ReadAllText(window.TestSessionFile);
        await window.TestStop();
        List.Load(null, []);
        await Idle();
        Check(PlaylistSession.Load(window.TestSessionFile)!.Entries.Count == 0, "Every change is kept at once");
        File.WriteAllText(window.TestSessionFile, session);
        window.RestorePlaylist();
        Check(Is("Eins", "Zwei", "Drei") && List is { Unsaved: true, Name: "Abend" }, "The next start has the unsaved playlist back");
        List.Load(null, List.Entries.Take(2).ToList());
        window.SavePreferences();
        window.RestorePlaylist();
        Check(Is("Eins", "Zwei") && List is { Unsaved: true, Path: null }, "The same goes for one that never had a file");
        // The file changed while Luma was closed.
        List.Load(null, []);
        await window.OpenVideo(file);
        await WaitFor(() => Playing, "The saved playlist plays");
        window.SavePreferences();
        session = File.ReadAllText(window.TestSessionFile);
        await window.TestStop();
        List.Load(null, []);
        await Idle();
        File.WriteAllText(file, "#EXTM3U\nDrei.mp4\n");
        File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        File.WriteAllText(window.TestSessionFile, session);
        window.RestorePlaylist();
        await WaitFor(() => Is("Drei") && !List.Unsaved, "A playlist changed by another program is read again");
        File.WriteAllText(window.TestSessionFile, "{\"Entries\":[{");
        Check(!window.RestorePlaylist() && File.Exists(window.TestSessionFile + ".bak"), "A damaged file is kept as a copy and stops nothing");

        // Start screen.
        await window.OpenVideo(file);
        await WaitFor(() => Playing, "The playlist plays once more");
        await window.TestStop();
        await WaitFor(() => window.Welcome.PlaylistCardCount == 2 && window.Welcome.Playlists.IsVisible, "The start screen offers the playlists");
        Check(!window.PlaylistView.IsVisible && !window.Library.IsVisible, "The list is closed there");
        window.Execute(PlayerCommand.SwitchList);
        window.UpdateLayout();
        Check(window.PlaylistView.IsVisible && window.CurrentIndex == -1, "but can be opened to put a playlist together");
        await window.AddPaths([one]);
        Check(Is("Drei", "Eins") && window.CurrentIndex == -1, "Adding there starts nothing");
        await window.ChooseFromPlaylist(List.Entries[1]);
        await WaitFor(() => Playing && window.CurrentPath == one && window.PlaylistView.IsVisible, "A click starts it, and the list stays open");
        window.TestLayoutFullscreen(true);
        window.Execute(PlayerCommand.SwitchList);
        window.UpdateLayout();
        Check(window.FullscreenSidebarOpen && window.PlaylistView.IsVisible, "The playlist is there in fullscreen as well");
        window.TestLayoutFullscreen(false);
        window.ShowPanel("settings");
        var switches = (SettingsPanel)window.OpenPanel!.Body;
        int remembered = window.TestPreferences.Playlists.Count;
        switches.History.IsChecked = false;
        await WaitFor(() => window.Welcome.Playlists.Visibility == Visibility.Visible, "With the history off the start screen keeps the playlists");
        switches.ShowPlaylists.IsChecked = false;
        await WaitFor(() => window.Welcome.Playlists.Visibility == Visibility.Collapsed, "They have a switch of their own");
        Check(remembered > 0 && window.TestPreferences.Playlists.Count == remembered && List.Entries.Count == 2, "Neither switch forgets a playlist");
        switches.ShowPlaylists.IsChecked = true;
        switches.History.IsChecked = true;
        await WaitFor(() => window.Welcome.Playlists.Visibility == Visibility.Visible, "The playlists come back");
        window.ClosePanel();
        foreach (var german in new[] { false, true })
        {
            UiLanguage.Current.Apply(german ? "de" : "en");
            window.RefreshTexts();
            Check(window.PlaylistView.CountLabel.Text.Contains(german ? "ungespeichert" : "not saved") && window.PlaylistMenu().Items.OfType<MenuItem>().Any(i => (string)i.Header == (german ? "Neue Playlist" : "New playlist")), $"The playlist speaks {(german ? "German" : "English")}");
        }
        // The real question, answered with its own buttons.
        window.TestAnswer = null;
        foreach (var (button, opens) in new[] { (2, false), (1, true) })
        {
            NoticeWindow? question = null;
            var opening = window.Dispatcher.InvokeAsync(() => window.OpenVideo(second)).Task.Unwrap();
            await WaitFor(() => (question = Application.Current.Windows.OfType<NoticeWindow>().FirstOrDefault(w => w.IsLoaded)) is not null, "Luma's own question appears");
            var row = (StackPanel)((StackPanel)question!.Content).Children[^1];
            Check(row.Children.Count == 3 && question.Owner == window && ((Button)row.Children[0]).IsDefault && ((Button)row.Children[2]).IsCancel, "It offers saving, not saving and cancelling");
            Click((Button)row.Children[button]);
            Check(await opening == opens && List.Name == (opens ? "Zweite" : "Abend"), opens ? "Not saving opens the other playlist" : "Cancelling keeps the playlist");
        }
        async Task Idle() => await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }
}

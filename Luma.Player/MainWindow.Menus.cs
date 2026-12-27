using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace Luma;
// Button texts and states, menus, floating panels and settings.
public partial class MainWindow
{
    // ---- Texts and button states ----
    internal void RefreshTexts()
    {
        Ui.Describe(OpenButton, Loc.T("Open a video or playlist", "Video oder Playlist öffnen"), PlayerCommand.Open);
        Ui.Describe(SettingsButton, Loc.T("Settings", "Einstellungen"));
        foreach (var list in new[] { SidebarButton, FullscreenListButton }) Ui.Describe(list, Loc.T("List: folder and playlist", "Liste: Ordner und Playlist"), PlayerCommand.ToggleSidebar);
        Ui.Describe(HideListButton, Loc.T("Hide list", "Liste ausblenden"), PlayerCommand.ToggleSidebar);
        Ui.Describe(PinButton, Loc.T("Always on top – click to turn off", "Immer im Vordergrund – zum Ausschalten klicken"), PlayerCommand.AlwaysOnTop);
        Ui.Describe(MinimizeButton, Loc.T("Minimize", "Minimieren"));
        Ui.Describe(CloseButton, Loc.T("Close", "Schließen"));
        Ui.Describe(MiniCloseButton, Loc.T("Close", "Schließen"));
        Ui.Describe(PreviousButton, Loc.T("Previous video", "Vorheriges Video"), PlayerCommand.Previous);
        Ui.Describe(NextButton, Loc.T("Next video", "Nächstes Video"), PlayerCommand.Next);
        foreach (var back in new[] { BackButton, MiniBackButton }) Ui.Describe(back, Loc.T("Back 10 seconds", "10 Sekunden zurück"), PlayerCommand.SeekBack);
        foreach (var forward in new[] { ForwardButton, MiniForwardButton }) Ui.Describe(forward, Loc.T("Forward 10 seconds", "10 Sekunden vor"), PlayerCommand.SeekForward);
        foreach (var play in new[] { PlayButton, MiniPlayButton }) Ui.Describe(play, Loc.T("Play or pause", "Wiedergabe oder Pause"), PlayerCommand.PlayPause);
        Ui.Describe(MuteButton, Loc.T("Mute", "Ton aus"), PlayerCommand.Mute);
        Ui.Describe(FrameButton, Loc.T("One frame forward", "Ein Bild vor"), PlayerCommand.FrameForward);
        Ui.Describe(PreviousChapterButton, Loc.T("Previous chapter", "Voriges Kapitel"), PlayerCommand.PreviousChapter);
        Ui.Describe(NextChapterButton, Loc.T("Next chapter", "Nächstes Kapitel"), PlayerCommand.NextChapter);
        Ui.Describe(SubtitleButton, Loc.T("Subtitles", "Untertitel"));
        Ui.Describe(AudioButton, Loc.T("Audio", "Ton"));
        Ui.Describe(MoreButton, Loc.T("More", "Mehr"));
        System.Windows.Automation.AutomationProperties.SetName(Volume, Loc.T("Volume", "Lautstärke"));
        foreach (var bar in new[] { Seek, MiniSeek }) System.Windows.Automation.AutomationProperties.SetName(bar, Loc.T("Video position", "Videoposition"));
        Ui.Describe(LengthButton, Loc.T("Switch between remaining and total time", "Zwischen Rest- und Gesamtzeit wechseln"));
        RefreshButtonTexts();
        UpdateRepeat();
        UpdateSpeed();
        UpdateCaptionButtons();
        ShowUpdateState();
        UpdateTitles();
        Library.RefreshTexts();
        PlaylistView.RefreshTexts();
        UpdateListTabs();
    }
    private void RefreshButtonTexts()
    {
        Ui.Describe(FullscreenButton, _fullscreen ? Loc.T("Exit fullscreen", "Vollbild beenden") : Loc.T("Fullscreen", "Vollbild"), PlayerCommand.Fullscreen);
        Ui.Describe(MiniButton, Loc.T("Mini player", "Mini-Player"), PlayerCommand.MiniPlayer);
        Ui.Describe(MiniRestoreButton, Loc.T("Back to the large window", "Zurück zum großen Fenster"), PlayerCommand.MiniPlayer);
        UpdatePin();
    }
    private void UpdateTitles()
    {
        var file = _index < 0 ? null : _detached ? _entry?.File : _index < _files.Count ? _files[_index] : null;
        TitleLabel.Text = file?.Name ?? "Luma";
        TitleLabel.ToolTip = file?.Path;
        Title = file is null ? "Luma" : file.Name + " — Luma";
        FullscreenTitle.Text = MiniTitle.Text = file?.Name;
        var place = _detached ? "" : "  ·  " + Loc.T($"{_index + 1} of {_files.Count}", $"{_index + 1} von {_files.Count}");
        FullscreenSubtitle.Text = SourceText.Text = file is null ? "" : (_inPlaylist ? PlaylistTitle() : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file.Path))) + place;
        SourceLabel.Visibility = file is null ? Visibility.Collapsed : Visibility.Visible;
        SourceIcon.Text = _inPlaylist ? "\uE8FD" : "\uE8B7";
        SourceLabel.ToolTip = _inPlaylist ? Loc.T("Plays from the playlist", "Spielt aus der Playlist") : Loc.T("Plays from the folder", "Spielt aus dem Ordner");
    }
    private void UpdateNavigation()
    {
        bool wrap = _repeat == RepeatMode.Folder && _files.Count > 1;
        PreviousButton.IsEnabled = _index >= 0 && NextIndex(-1, wrap) is >= 0 and var previous && previous != _index;
        NextButton.IsEnabled = _index >= 0 && NextIndex(1, wrap) is >= 0 and var next && (next != _index || _detached);
    }
    private string RepeatName() => _repeat switch { RepeatMode.Folder => Loc.T("Repeat all", "Alle wiederholen"), RepeatMode.File => Loc.T("Repeat this video", "Dieses Video wiederholen"), _ => Loc.T("Repeat off", "Wiederholung aus") };
    private GlyphKind RepeatIcon => _repeat == RepeatMode.File ? GlyphKind.RepeatOne : GlyphKind.Repeat;
    private void UpdateRepeat()
    {
        RepeatGlyph.Kind = RepeatIcon;
        Ui.SetActive(RepeatButton, _repeat != RepeatMode.Off);
        Ui.Describe(RepeatButton, RepeatName(), PlayerCommand.CycleRepeat);
        AutoNext.IsEnabled = _repeat == RepeatMode.Off;
        UpdateNavigation();
    }
    private void UpdateSpeed()
    {
        SpeedButton.Content = SpeedLabel(_speed);
        Ui.SetActive(SpeedButton, _speed != 1);
        Ui.Describe(SpeedButton, Loc.T("Playback speed", "Geschwindigkeit") + " " + SpeedLabel(_speed));
    }
    private string VolumeIcon() => _muted || Volume.Value == 0 ? "\uE74F" : Volume.Value switch { < 34 => "\uE993", < 67 => "\uE994", _ => "\uE995" };
    private void UpdateMuteIcon()
    {
        _muted = _player.Mute;
        MuteButton.Content = VolumeIcon();
        Ui.SetActive(MuteButton, _muted);
        Volume.Opacity = VolumeLabel.Opacity = _muted ? .45 : 1;
    }
    private void UpdateSleepBadge()
    {
        bool on = _sleep.AtEndOfVideo || _sleep.Remaining is not null;
        if (Ui.GetActive(MoreButton) != on) { Ui.SetActive(MoreButton, on); Ui.Describe(MoreButton, on ? Loc.T("More – sleep timer is on", "Mehr – Schlaftimer läuft") : Loc.T("More", "Mehr")); }
    }

    // ---- Buttons ----
    private void OpenClick(object sender, RoutedEventArgs e) => ChooseVideo();
    private void SettingsClick(object sender, RoutedEventArgs e) => TogglePanel("settings");
    private void SidebarClick(object sender, RoutedEventArgs e) => ToggleSidebar();
    private void PinClick(object sender, RoutedEventArgs e) => ToggleAlwaysOnTop();
    private void PreviousClick(object sender, RoutedEventArgs e) => Navigate(-1);
    private void NextClick(object sender, RoutedEventArgs e) => Navigate(1);
    private void BackClick(object sender, RoutedEventArgs e) { SkipSeconds(-10); RevealControls(); }
    private void ForwardClick(object sender, RoutedEventArgs e) { SkipSeconds(10); RevealControls(); }
    private void PlayClick(object sender, RoutedEventArgs e) => TogglePlay();
    private void FrameClick(object sender, RoutedEventArgs e) => StepFrame();
    private void PreviousChapterClick(object sender, RoutedEventArgs e) { Chapter(-1); RevealControls(); }
    private void NextChapterClick(object sender, RoutedEventArgs e) { Chapter(1); RevealControls(); }
    private void RepeatClick(object sender, RoutedEventArgs e) => CycleRepeat();
    private void MuteClick(object sender, RoutedEventArgs e) => ToggleMute();
    private void MiniClick(object sender, RoutedEventArgs e) => ToggleMini();
    private void FullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void LengthClick(object sender, RoutedEventArgs e) { _preferences.ShowRemaining = !_preferences.ShowRemaining; if (!_switching) ShowTime(_clock.Time, _clock.Length); }
    private void SpeedClick(object sender, RoutedEventArgs e) => OpenMenu(Fill(new ContextMenu(), SpeedItems()), SpeedButton);
    private void SubtitleClick(object sender, RoutedEventArgs e) => OpenMenu(Fill(new ContextMenu(), SubtitleItems()), SubtitleButton);
    private void AudioClick(object sender, RoutedEventArgs e) => OpenMenu(Fill(new ContextMenu(), AudioItems()), AudioButton);
    private void MoreClick(object sender, RoutedEventArgs e) => OpenMenu(MoreMenu(), MoreButton);
    private void VideoRightClick(object sender, MouseButtonEventArgs e) { e.Handled = true; OpenMenu(VideoMenu(), null); }

    private void ChooseVideo()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Choose a video – the rest of its folder is added – or a playlist", "Video auswählen – der Rest des Ordners kommt dazu – oder eine Playlist"), Filter = FolderQueue.DialogFilter };
        if (_currentPath is not null) dialog.InitialDirectory = System.IO.Path.GetDirectoryName(_currentPath);
        if (dialog.ShowDialog(this) == true) _ = OpenVideo(dialog.FileName);
    }
    private void ChooseSubtitle()
    {
        var dialog = new OpenFileDialog { Title = Loc.T("Choose a subtitle file", "Untertiteldatei auswählen"), Filter = $"{Loc.T("Subtitles", "Untertitel")}|{string.Join(';', SubtitleExtensions.Select(x => "*" + x))}|{Loc.T("All files", "Alle Dateien")}|*.*" };
        var video = _currentPath;
        if (video is not null) dialog.InitialDirectory = System.IO.Path.GetDirectoryName(video);
        if (dialog.ShowDialog(this) == true) AddSubtitle(dialog.FileName, video);
    }

    // ---- Menus ----
    internal ContextMenu? OpenedMenu { get; private set; }
    private void OpenMenu(ContextMenu menu, Button? button)
    {
        _menuOpen = true;
        OpenedMenu = menu;
        RevealControls();
        menu.PlacementTarget = button is null ? VideoOverlay : button;
        menu.Placement = button is null ? PlacementMode.MousePoint : PlacementMode.Top;
        if (button is not null) menu.VerticalOffset = -6;
        menu.Closed += (_, _) => { if (ReferenceEquals(OpenedMenu, menu)) { _menuOpen = false; OpenedMenu = null; } RevealControls(); };
        menu.IsOpen = true;
    }
    private static TMenu Fill<TMenu>(TMenu menu, IEnumerable<Control> items) where TMenu : ItemsControl { foreach (var item in items) menu.Items.Add(item); return menu; }
    private static MenuItem Group(string text, object? icon, IEnumerable<Control> items)
    {
        var group = Fill(Ui.Item(text, icon: icon), items);
        group.IsEnabled = group.Items.Count > 0;
        return group;
    }
    private MenuItem CommandItem(string text, object? icon, PlayerCommand command, bool? check = null, bool enabled = true) => Ui.Item(text, () => Execute(command), icon, check, enabled, Shortcuts.KeyText(command));

    private IEnumerable<Control> SpeedItems() => Speeds.Reverse().Select(rate => Ui.Item(SpeedLabel(rate) + (rate == 1 ? "  " + Loc.T("Normal", "Normal") : ""), () => SetSpeed(rate), check: _speed == rate));
    private static string TrackName(int id, string? name, bool audio) => id < 0 ? audio ? Loc.T("Sound off", "Ton aus") : Loc.T("Subtitles off", "Untertitel aus") : string.IsNullOrWhiteSpace(name) ? $"{Loc.T("Track", "Spur")} {id}" : Loc.German ? System.Text.RegularExpressions.Regex.Replace(name, "^Track (?=[0-9])", "Spur ") : name;
    private IEnumerable<Control> SubtitleItems()
    {
        var tracks = HasPicture ? _player.SpuDescription ?? [] : [];
        int current = HasPicture ? _player.Spu : -1;
        foreach (var track in tracks) yield return Ui.Item(TrackName(track.Id, track.Name, false), () => _player.SetSpu(track.Id), check: current == track.Id);
        if (tracks.Length == 0) yield return Ui.Item(Loc.T("No subtitles in this video", "Keine Untertitel in diesem Video"), enabled: false);
        yield return new Separator();
        yield return Ui.Item(Loc.T("Add subtitle file…", "Untertiteldatei hinzufügen…"), ChooseSubtitle, "\uE8E5", enabled: _index >= 0);
        yield return Ui.Item(Loc.T("Adjust timing…", "Zeitversatz anpassen…"), () => ShowPanel("adjust", AdjustTab.Sync), "\uE895", enabled: _index >= 0);
    }
    private IEnumerable<Control> AudioItems()
    {
        var tracks = HasPicture ? _player.AudioTrackDescription ?? [] : [];
        int current = HasPicture ? _player.AudioTrack : -1;
        foreach (var track in tracks) yield return Ui.Item(TrackName(track.Id, track.Name, true), () => _player.SetAudioTrack(track.Id), check: current == track.Id);
        if (tracks.Length == 0) yield return Ui.Item(Loc.T("No sound in this video", "Kein Ton in diesem Video"), enabled: false);
        yield return new Separator();
        var selected = _features.AudioDevice ?? "";
        yield return Group(Loc.T("Play sound through", "Ton ausgeben über"), "\uE7F5", _features.AudioDevices.Select(d => Ui.Item(d.Name, () => _features.AudioDevice = d.Id.Length == 0 ? null : d.Id, check: d.Id == selected)));
        yield return Ui.Item("Equalizer…", () => ShowPanel("adjust", AdjustTab.Equalizer), "\uE9E9");
        yield return Ui.Item(Loc.T("Adjust timing…", "Zeitversatz anpassen…"), () => ShowPanel("adjust", AdjustTab.Sync), "\uE895", enabled: _index >= 0);
    }
    private MenuItem ChapterMenu()
    {
        long now = _switching ? 0 : _clock.Time;
        var chapters = _switching ? [] : _features.Chapters;
        int current = chapters.ToList().FindLastIndex(c => c.StartMs <= now + 250);
        return Group(Loc.T("Chapters", "Kapitel"), "\uE8FD", chapters.Count < 2 ? [] : chapters.Select(c => { var item = Ui.Item(c.Name, () => { _features.GoToChapter(c.Index); Sought(c.StartMs); }, check: c.Index == current); item.InputGestureText = Ui.Time(c.StartMs); return item; }));
    }
    private MenuItem AspectMenu() => Group(Loc.T("Aspect ratio", "Seitenverhältnis"), "\uE799", AdjustPanel.Names(AdjustPanel.Aspects).Select(o => Ui.Item(o.Text, () => _features.AspectRatio = o.Value, check: _features.AspectRatio == o.Value)));
    private MenuItem CropMenu() => Group(Loc.T("Crop", "Zuschneiden"), "\uE7A8", AdjustPanel.Names(AdjustPanel.Crops).Select(o => Ui.Item(o.Text, () => _features.Crop = o.Value, check: _features.Crop == o.Value)));
    private MenuItem ZoomMenu() => Group("Zoom", "\uE71E", AdjustPanel.Zooms.Select(z => Ui.Item(AdjustPanel.ZoomName(z), () => _features.Zoom = z, check: _features.Zoom == z)));
    private MenuItem SleepMenu()
    {
        var items = new List<Control> { Ui.Item(Loc.T("Off", "Aus"), () => _sleep.Start(null), check: _sleep.Remaining is null && !_sleep.AtEndOfVideo) };
        foreach (int minutes in new[] { 15, 30, 45, 60, 90, 120 }) items.Add(Ui.Item($"{minutes} {Loc.T("minutes", "Minuten")}", () => { _sleep.Start(TimeSpan.FromMinutes(minutes)); ShowOsd("\uE708", Loc.T($"Pauses in {minutes} minutes", $"Pause in {minutes} Minuten")); }));
        items.Add(Ui.Item(Loc.T("At the end of this video", "Am Ende dieses Videos"), () => { _sleep.AtEndOfVideo = true; ShowOsd("\uE708", Loc.T("Stops after this video", "Stoppt nach diesem Video")); }, check: _sleep.AtEndOfVideo));
        var menu = Group(Loc.T("Sleep timer", "Schlaftimer"), "\uE708", items);
        if (_sleep.Remaining is { } left) menu.InputGestureText = Loc.T($"{Math.Ceiling(left.TotalMinutes)} min left", $"noch {Math.Ceiling(left.TotalMinutes)} Min.");
        return menu;
    }
    private MenuItem LoopItem() => CommandItem(_features.LoopB is not null ? Loc.T("Stop repeating section", "Abschnitt nicht mehr wiederholen") : _features.LoopA is not null ? Loc.T("Section ends here (B)", "Abschnitt endet hier (B)") : Loc.T("Repeat section from here (A)", "Abschnitt ab hier wiederholen (A)"), "\uE8EE", PlayerCommand.LoopAB, enabled: CanSeek);

    internal ContextMenu MoreMenu()
    {
        var menu = new ContextMenu();
        // Buttons without room in the bar appear here first.
        if (FrameButton.Visibility != Visibility.Visible) menu.Items.Add(CommandItem(Loc.T("One frame forward", "Ein Bild vor"), Ui.Icon(GlyphKind.Frame), PlayerCommand.FrameForward, enabled: HasPicture));
        if (SpeedButton.Visibility != Visibility.Visible) menu.Items.Add(Group(Loc.T("Speed", "Geschwindigkeit"), "\uEC57", SpeedItems()));
        if (SubtitleButton.Visibility != Visibility.Visible) menu.Items.Add(Group(Loc.T("Subtitles", "Untertitel"), "\uED1E", SubtitleItems()));
        if (AudioButton.Visibility != Visibility.Visible) menu.Items.Add(Group(Loc.T("Audio", "Ton"), Ui.AudioTrackIcon(), AudioItems()));
        if (MiniButton.Visibility != Visibility.Visible) menu.Items.Add(CommandItem(Loc.T("Mini player", "Mini-Player"), "\uEE49", PlayerCommand.MiniPlayer));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        return Fill(menu, [
            ChapterMenu(),
            CommandItem(Loc.T("Jump to time…", "Zu Zeitpunkt springen…"), "\uE916", PlayerCommand.JumpToTime, enabled: CanSeek),
            LoopItem(),
            new Separator(),
            Ui.Item("Equalizer…", () => ShowPanel("adjust", AdjustTab.Equalizer), "\uE9E9"),
            Ui.Item(Loc.T("Picture and format…", "Bild und Format…"), () => ShowPanel("adjust", AdjustTab.Picture), "\uE790"),
            CommandItem(Loc.T("Take snapshot", "Standbild speichern"), "\uE722", PlayerCommand.Snapshot, enabled: HasPicture),
            CommandItem(Loc.T("Media information", "Medieninformationen"), "\uE946", PlayerCommand.MediaInfo),
            new Separator(),
            SleepMenu(),
            AddCurrentItem(),
            CommandItem(Loc.T("Always on top", "Immer im Vordergrund"), "\uE718", PlayerCommand.AlwaysOnTop, Topmost),
            CommandItem(Loc.T("Keyboard shortcuts", "Tastenkürzel"), "\uE765", PlayerCommand.ShowShortcuts),
            Ui.Item(Loc.T("Settings", "Einstellungen"), () => ShowPanel("settings"), "\uE713")]);
    }
    internal ContextMenu VideoMenu()
    {
        bool playing = !_switching && _player.IsPlaying;
        return Fill(new ContextMenu(), [
            CommandItem(playing ? "Pause" : Loc.T("Play", "Wiedergabe"), playing ? "\uE769" : "\uE768", PlayerCommand.PlayPause),
            CommandItem(Loc.T("Next video", "Nächstes Video"), "\uE893", PlayerCommand.Next, enabled: NextButton.IsEnabled),
            CommandItem(Loc.T("Previous video", "Vorheriges Video"), "\uE892", PlayerCommand.Previous, enabled: PreviousButton.IsEnabled),
            new Separator(),
            Group(Loc.T("Audio", "Ton"), Ui.AudioTrackIcon(), AudioItems()),
            Group(Loc.T("Subtitles", "Untertitel"), "\uED1E", SubtitleItems()),
            Group(Loc.T("Picture", "Bild"), "\uE790", [AspectMenu(), CropMenu(), ZoomMenu(),
                Ui.Item(Loc.T("Remove interlacing", "Zeilenflimmern entfernen"), () => { _features.Deinterlace = !_features.Deinterlace; (OpenPanel?.Body as AdjustPanel)?.Reload(); }, check: _features.Deinterlace),
                new Separator(),
                Ui.Item(Loc.T("Brightness and colours…", "Helligkeit und Farben…"), () => ShowPanel("adjust", AdjustTab.Picture), "\uE790")]),
            Group(Loc.T("Playback options", "Wiedergabeoptionen"), "\uEC57", [Group(Loc.T("Speed", "Geschwindigkeit"), "\uEC57", SpeedItems()), ChapterMenu(),
                CommandItem(Loc.T("Jump to time…", "Zu Zeitpunkt springen…"), "\uE916", PlayerCommand.JumpToTime, enabled: CanSeek), LoopItem(), SleepMenu(),
                CommandItem(Loc.T("Stop", "Stopp"), "\uE71A", PlayerCommand.Stop)]),
            CommandItem(Loc.T("Take snapshot", "Standbild speichern"), "\uE722", PlayerCommand.Snapshot, enabled: HasPicture),
            new Separator(),
            CommandItem(_fullscreen ? Loc.T("Exit fullscreen", "Vollbild beenden") : Loc.T("Fullscreen", "Vollbild"), _fullscreen ? "\uE73F" : "\uE740", PlayerCommand.Fullscreen),
            CommandItem(_mini ? Loc.T("Back to the large window", "Zurück zum großen Fenster") : Loc.T("Mini player", "Mini-Player"), _mini ? "\uEE47" : "\uEE49", PlayerCommand.MiniPlayer),
            CommandItem(Loc.T("Always on top", "Immer im Vordergrund"), "\uE718", PlayerCommand.AlwaysOnTop, Topmost),
            AddCurrentItem(),
            CommandItem(Loc.T("List: folder and playlist", "Liste: Ordner und Playlist"), "\uE90D", PlayerCommand.ToggleSidebar, _fullscreen ? _fullscreenSidebar : _sidebarVisible, !_mini),
            new Separator(),
            CommandItem(Loc.T("Open video or playlist…", "Video oder Playlist öffnen…"), "\uE838", PlayerCommand.Open),
            CommandItem(Loc.T("Media information", "Medieninformationen"), "\uE946", PlayerCommand.MediaInfo, enabled: !_mini),
            Ui.Item(Loc.T("Settings", "Einstellungen"), () => ShowPanel("settings"), "\uE713", enabled: !_mini)]);
    }

    // ---- Panels ----
    internal PanelFrame? OpenPanel => PanelHost.Children.Count > 0 ? (PanelFrame)PanelHost.Children[0] : null;
    private void TogglePanel(string id) { if (OpenPanel?.Id == id) ClosePanel(); else ShowPanel(id); }
    internal void ShowPanel(string id, AdjustTab tab = AdjustTab.Equalizer)
    {
        if (_mini) ToggleMini(); // no room for a panel in the small window
        if (_fullscreenSidebar) ShowFullscreenSidebar(false);
        PanelFrame panel;
        switch (id)
        {
            case "adjust": panel = new(id, Loc.T("Sound and picture", "Ton und Bild"), new AdjustPanel(_features, tab), 400, ClosePanel); break;
            case "shortcuts": panel = new(id, Loc.T("Keyboard shortcuts", "Tastenkürzel"), new ShortcutsPanel(), 400, ClosePanel); break;
            case "info": panel = new(id, Loc.T("Media information", "Medieninformationen"), new MediaInfoPanel(MediaInfo()), 400, ClosePanel); break;
            case "jump": panel = new(id, Loc.T("Jump to time", "Zu Zeitpunkt springen"), new JumpPanel(_clock.Time, _clock.Length, time => { SeekToTime(time); ClosePanel(); ShowPositionOsd(time, ""); }, ClosePanel), 330, ClosePanel); break;
            case "settings":
                panel = new(id, Loc.T("Settings", "Einstellungen"), new SettingsPanel(_preferences, AutomaticScale(), AutoNext.IsChecked == true,
                    scale => { _preferences.UiScale = scale; Dispatcher.BeginInvoke(() => ApplyScale()); },
                    language => { _preferences.Language = language; UiLanguage.Current.Apply(language); RefreshTexts(); if (_index < 0) _ = Welcome.Show(_preferences); Dispatcher.BeginInvoke(() => { if (OpenPanel?.Id == "settings") ShowPanel("settings"); }); },
                    next => AutoNext.IsChecked = next,
                    history => { _preferences.History = history; ClearHistory(); },
                    playlists => { _preferences.ShowPlaylists = playlists; SavePreferences(); _ = Welcome.Show(_preferences); },
                    ForgetPositions, _updater, () => _ = InstallUpdate()), 400, ClosePanel); break;
            default: return;
        }
        bool replacing = PanelHost.Children.Count > 0;
        PanelHost.Children.Clear();
        PanelHost.Children.Add(panel);
        UpdatePanelBounds();
        RevealControls();
        if (!replacing)
        {
            panel.RenderTransform = new TranslateTransform();
            panel.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
            panel.RenderTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(24, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase() });
        }
        if (panel.Body is not JumpPanel jump) return;
        // The panel sits in the overlay window, which only receives typed text once it is the active window.
        Dispatcher.BeginInvoke(() => { if (!_testing || IsActive) Window.GetWindow(jump)?.Activate(); jump.Input.Focus(); }, System.Windows.Threading.DispatcherPriority.Input);
    }
    private IReadOnlyList<(string Label, string Value)> MediaInfo() =>
        !_switching ? _features.MediaInfo(_stamp?.Size ?? 0) // while switching, only the names are known
        : _currentPath is { } path ? [(Loc.T("File", "Datei"), System.IO.Path.GetFileName(path)), (Loc.T("Folder", "Ordner"), System.IO.Path.GetDirectoryName(path) ?? "")] : [];
    internal void ClosePanel()
    {
        if (PanelHost.Children.Count == 0) return;
        PanelHost.Children.Clear();
        if (_index >= 0) VideoOverlay.Focus(); else Focus();
        RevealControls();
    }
    private void UpdatePanelBounds()
    {
        double scale = Luma.UiScale.Value;
        double barHeight = _fullscreen ? Controls.ActualHeight + 22 / scale + 12 : 0;
        double height = (_fullscreen ? ActualHeight : Stage.ActualHeight) / scale, width = (_fullscreen ? ActualWidth : Stage.ActualWidth) / scale;
        // On a wide screen the bar is narrower than the space left of the panel, so both can use the full height.
        bool besides = _fullscreen && (width - Math.Min(900, width - 48)) / 2 > 440;
        PanelHost.MaxHeight = Math.Max(160, height - 32 - (besides ? 0 : barHeight));
        PanelHost.MaxWidth = Math.Max(240, width - 32);
        if (OpenPanel is { } panel) panel.Width = Math.Min(panel.Body is JumpPanel ? 330 : 400, PanelHost.MaxWidth);
        StatusToast.Margin = new(16, 0, 16, _fullscreen ? barHeight + 12 : 24);
    }
    /// <summary>Empties the start screen; where each video was stopped stays known.</summary>
    private void ClearHistory()
    {
        _preferences.HideHistory();
        _preferences.Save(_settingsPath);
        _ = Welcome.Show(_preferences);
    }
    private void ForgetPositions()
    {
        _preferences.ForgetPositions();
        ReadHistory();
        _preferences.Save(_settingsPath);
        _ = Welcome.Show(_preferences);
    }
}

using System.Globalization;
using System.IO;
using System.Windows;
using LibVLCSharp.Shared;

namespace Luma;
// Folder queue, starting and ending videos, seeking, speed and volume.
public partial class MainWindow
{
    internal static readonly float[] Speeds = [.25f, .5f, .75f, 1f, 1.25f, 1.5f, 1.75f, 2f, 2.5f, 3f, 4f];
    private static readonly string[] SubtitleExtensions = [".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx", ".smi"];
    private readonly SemaphoreSlim _transport = new(1);
    private IReadOnlyList<VideoFile> _files = [];
    private int _index = -1, _openRequest, _playRequest, _listRequest;
    private string? _currentPath;
    private (string Subtitle, string? Video) _pendingSubtitle;
    private FileStamp? _stamp;
    private long _pendingResume;
    // Where playback really was. The player itself no longer says so once a file has ended or its drive is gone. LibVLC threads write _lastTime.
    private long _lastTime, _lastLength, _soughtTo;
    private DateTime _soughtAt;
    private float _speed = 1;
    private RepeatMode _repeat;
    /// <summary>True from choosing a video until LibVLC has it: the player still belongs to the old file and may block, so nothing else touches it.</summary>
    private bool _switching;
    private bool _syncing, _seeking, _ended, _interrupted, _applyOnPlay, _infoStale, _resumeAfterScrub, _unmuteOnPlay;
    private DateTime _lastScrubSeek, _scrubHoldUntil, _lastListing;

    // ---- Folder ----
    /// <summary>Opens a video or a folder; a subtitle file is added to the current video. False when it did not start or another one was chosen meanwhile.</summary>
    internal async Task<bool> OpenVideo(string path)
    {
        int request = ++_openRequest;
        try
        {
            path = Path.GetFullPath(path);
            if (SubtitleExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)) { AddSubtitle(path, _currentPath); return true; }
            var requested = _preferences.Sort;
            // Sorting by length has to open every file. Play first and sort afterwards.
            var read = Task.Run(() =>
            {
                if (Directory.Exists(path))
                {
                    var any = Directory.EnumerateFiles(path).FirstOrDefault(FolderQueue.IsVideo) ?? throw new FileNotFoundException(Loc.T("There is no video in this folder.", "In diesem Ordner ist kein Video."));
                    var folder = FolderQueue.Read(any, requested, Remembered(any), true);
                    return (folder, folder.Files[0].Path);
                }
                return (FolderQueue.Read(path, requested, Remembered(path), true), path);
            });
            string waiting = Loc.T("Reading the folder…", "Der Ordner wird gelesen…");
            if (await Task.WhenAny(read, Task.Delay(500)) != read && request == _openRequest && !_closing) { ShowStatus(waiting); _statusTimer.Stop(); }
            try { await read; } finally { if (StatusLabel.Text == waiting) HideStatus(); }
            var (listing, file) = await read;
            if (_closing || request != _openRequest) return false;
            ShowListing(listing, file, requested);
            await Play(IndexOf(file), false);
            if (listing.Incomplete) _ = RefreshFolder(true);
            return string.Equals(_currentPath, file, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            if (request == _openRequest) ShowStatus(Loc.T("Could not open the video: ", "Das Video konnte nicht geöffnet werden: ") + ex.Message);
            return false;
        }
    }
    private SortOrder? Remembered(string file) => _preferences.FolderSorts.GetValueOrDefault(Path.GetDirectoryName(file)!);
    private int IndexOf(string? path) => _files.ToList().FindIndex(f => string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
    private void ShowListing(FolderListing listing, string file, SortOrder requested)
    {
        var folder = Path.GetDirectoryName(file)!;
        _lastListing = DateTime.UtcNow;
        if (listing.FromExplorer && _preferences.History)
        {
            _preferences.FolderSorts[folder] = listing.Applied;
            while (_preferences.FolderSorts.Count > 500) _preferences.FolderSorts.Remove(_preferences.FolderSorts.Keys.First());
        }
        _files = listing.Files;
        Library.Show(folder, _files, requested, listing.Applied, listing.FromExplorer, _preferences);
        _watcher.Watch(folder);
    }
    /// <summary>Reads the folder again for a new sort or changed files. The playing video stays selected and keeps running.</summary>
    internal async Task RefreshFolder(bool sortChanged)
    {
        if (_currentPath is not { } path || _index < 0 || _closing) return;
        int request = ++_listRequest;
        var requested = _preferences.Sort;
        var candidates = _files.Select(f => f.Path).Prepend(path).ToList();
        FolderListing? listing = null;
        try
        {
            var read = Task.Run(() => candidates.FirstOrDefault(File.Exists) is { } any ? FolderQueue.Read(any, requested, Remembered(path)) : null);
            if (sortChanged && await Task.WhenAny(read, Task.Delay(500)) != read && request == _listRequest) Library.SetSorting(true);
            listing = await read;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        _lastListing = DateTime.UtcNow;
        if (request == _listRequest) Library.SetSorting(false);
        if (listing is null || request != _listRequest || _closing || _index < 0 || !string.Equals(Path.GetDirectoryName(path), Path.GetDirectoryName(_currentPath), StringComparison.OrdinalIgnoreCase)) return;
        // A playing file that was deleted or renamed keeps its place until another one is chosen.
        if (!listing.Files.Any(f => string.Equals(f.Path, _currentPath, StringComparison.OrdinalIgnoreCase)))
        {
            var files = listing.Files.ToList();
            files.Insert(Math.Min(_index, files.Count), _files[_index]);
            listing = listing with { Files = files };
        }
        if (!sortChanged && _files.SequenceEqual(listing.Files)) return;
        ShowListing(listing, _currentPath!, requested);
        _index = IndexOf(_currentPath);
        Library.SetPlaying(_index, sortChanged);
        UpdateNavigation();
        UpdateTitles();
    }

    // ---- Starting and ending ----
    internal void PlayIndex(int index, bool fromStart = false) => _ = Play(index, fromStart);
    private async Task Play(int index, bool fromStart)
    {
        if (index < 0 || index >= _files.Count || _closing) return;
        SavePreferences();
        int request = ++_playRequest;
        ++_openRequest;
        var path = _files[index].Path;
        long interruptedAt = _interrupted && path == _currentPath && !fromStart ? _lastTime : 0;
        (_index, _currentPath, _stamp, _pendingResume, _ended, _interrupted, _seeking, _switching, _applyOnPlay, _infoStale) = (index, path, null, 0, false, false, false, true, true, true);
        if (fromStart) _preferences.Positions.Remove(path);
        _features.Suspend();
        ShowPlayingState();
        await _transport.WaitAsync();
        try
        {
            if (request != _playRequest || _closing) return; // a newer choice is already waiting
            // Stop() waits for the file to close; on a slow drive that would freeze the window.
            var (stamp, reading) = await Task.Run(() =>
            {
                if (_player.State is not VLCState.NothingSpecial and not VLCState.Stopped) _player.Stop();
                var file = FileStamp.Of(path);
                var length = Task.Run(() => StreamLength.Read(path));
                length.Wait(1500); // a few milliseconds; a slow drive must not hold up the start
                return (file, length);
            });
            if (request != _playRequest || _closing) return;
            _stamp = stamp;
            UseMeasured(reading.IsCompleted ? reading.Result : null);
            _pendingResume = interruptedAt > 2000 ? interruptedAt : fromStart || !_preferences.Resume ? 0 : _preferences.ResumeTime(path, stamp);
            (_lastTime, _lastLength, _soughtTo) = (0, 0, 0);
            // Without its native surface VLC opens a window of its own; right after start-up the surface may not exist yet.
            for (int i = 0; i < 300 && _player.Hwnd == 0; i++) await Task.Delay(10);
            if (request != _playRequest || _closing) return;
            using var media = new Media(_vlc, path, FromType.FromPath);
            // Otherwise VLC would read through the empty rest of the file before it reports the end.
            if (_measured is { Cut: true }) media.AddOption(":stop-time=" + (_measured.Ms / 1000d).ToString("0.###", CultureInfo.InvariantCulture));
            if (_player.Hwnd == 0 || !_player.Play(media)) ShowStatus(Loc.T("This video could not be opened. You can still try the next one.", "Dieses Video konnte nicht geöffnet werden. Das nächste lässt sich trotzdem abspielen."));
            _player.Volume = (int)Volume.Value;
            _switching = false;
            _features.MediaChanged(path);
            _preview?.SetMedia(path, _measured);
            if (_measured is { Cut: true }) ShowStatus(Loc.T($"This file is incomplete. The video ends at {Ui.Time(_measured.Ms)}.", $"Diese Datei ist unvollständig. Das Video endet bei {Ui.Time(_measured.Ms)}."));
            if (!reading.IsCompleted) _ = UseLate(reading, request);
        }
        finally { _transport.Release(); }
    }
    private StreamLength? _measured;
    private void UseMeasured(StreamLength? length) { _measured = length; _clock.Reset(length); }
    private async Task UseLate(Task<StreamLength?> reading, int request)
    {
        var length = await reading;
        if (request != _playRequest || _closing) return;
        UseMeasured(length);
        _preview?.SetMedia(_currentPath, length);
    }
    private void ShowPlayingState()
    {
        HideStatus();
        SetSeek(0);
        Seek.IsEnabled = MiniSeek.IsEnabled = FrameButton.IsEnabled = false;
        Seek.SetMarks([]); Seek.SetLoop(null, null);
        Library.SetPlaying(_index, true);
        UpdateNavigation();
        UpdateTitles();
        UpdateLayoutState();
        if (OpenedMenu is { } menu) menu.IsOpen = false; // its tracks and chapters belong to the previous video
        if (OpenPanel?.Body is AdjustPanel adjust) adjust.Reload();
        else if (OpenPanel?.Body is JumpPanel) ClosePanel();
        else if (OpenPanel?.Id == "info") ShowPanel("info");
        RevealControls();
    }
    /// <summary>Stops and returns to the start screen; the position is kept for "continue watching".</summary>
    internal async Task StopPlayback()
    {
        if (_index < 0) return;
        if (_mini) ToggleMini();
        if (_fullscreen) ToggleFullscreen();
        SavePreferences();
        int request = ++_playRequest;
        ++_openRequest; ++_listRequest;
        (_index, _currentPath, _switching, _interrupted, _files) = (-1, null, true, false, []);
        _features.Suspend();
        Library.SetSorting(false);
        _watcher.Watch(null);
        _preview?.SetMedia(null, null);
        ClosePanel();
        UpdateTitles();
        UpdateLayoutState();
        _ = Welcome.Show(_preferences);
        await _transport.WaitAsync();
        try { if (request == _playRequest) { await Task.Run(_player.Stop); if (request == _playRequest) { _switching = false; _features.Resume(); } } }
        finally { _transport.Release(); }
    }
    private void PlaybackEnded()
    {
        if (_closing || _switching || _index < 0) return;
        // LibVLC reports a drive that disappeared like the end of the video. That must cost neither the bookmark nor the place in the folder.
        long reached = Volatile.Read(ref _lastTime);
        if ((DateTime.UtcNow - _soughtAt).TotalSeconds < 5) reached = Math.Max(reached, _soughtTo); // a jump to the very end may end before a new time was reported
        if (_lastLength - reached > 10000 || (_lastLength <= 0 && _stamp is null)) { PlaybackInterrupted(reached); return; }
        _ended = true;
        RememberPosition();
        Library.ReadHistory(_preferences);
        bool sleep = _sleep.AtEndOfVideo;
        _sleep.AtEndOfVideo = false;
        if (sleep) RevealControls();
        else if (_repeat == RepeatMode.File) PlayIndex(_index, true);
        else if (_repeat == RepeatMode.Folder) PlayIndex((_index + 1) % _files.Count, true);
        else if (Library.AutoNext.IsChecked == true && _index + 1 < _files.Count) PlayIndex(_index + 1);
        else RevealControls();
    }
    private void PlaybackInterrupted(long time)
    {
        if (_pendingResume == 0 && time >= 2000) _preferences.Remember(_currentPath!, _stamp, time, _lastLength, false);
        _lastTime = _pendingResume > 0 ? _pendingResume : time;
        _interrupted = true;
        _sleep.AtEndOfVideo = false;
        Library.ReadHistory(_preferences);
        ShowStatus(Loc.T("The video stopped before its end. Is the drive still connected?", "Das Video ist vorzeitig abgebrochen. Ist das Laufwerk noch verbunden?"), Loc.T("Try again", "Erneut versuchen"), () => { if (_interrupted) PlayIndex(_index); });
        RevealControls();
    }
    private void PlaybackFailed()
    {
        if (_closing || _index < 0) return;
        ShowStatus(Loc.T("This video could not be played.", "Dieses Video konnte nicht abgespielt werden."), _index + 1 < _files.Count ? Loc.T("Next video", "Nächstes Video") : null, () => Navigate(1));
        RevealControls();
    }
    private void RememberPosition()
    {
        if (_currentPath is null || _switching || _interrupted || _pendingResume != 0) return;
        _preferences.Remember(_currentPath, _stamp, _clock.Time, _clock.Length, _ended);
    }
    private void Restart()
    {
        _pendingResume = 0;
        if (_currentPath is not null) _preferences.Positions.Remove(_currentPath);
        if (!_switching && _clock.CanSeek) _clock.Seek(0);
        HideStatus();
    }
    internal bool Navigate(int direction)
    {
        if (_files.Count == 0 || _index < 0) return false;
        int target = _index + direction;
        if (_repeat == RepeatMode.Folder) target = (target + _files.Count) % _files.Count;
        if (target < 0 || target >= _files.Count) return false;
        PlayIndex(target);
        return true;
    }
    internal void TogglePlay()
    {
        if (_index < 0) { ChooseVideo(); return; }
        if (_switching) return;
        if (_ended || (!_player.IsPlaying && _player.State != VLCState.Paused)) PlayIndex(_index);
        else _player.Pause();
        RevealControls();
    }
    private bool HasPicture => _index >= 0 && !_switching && !_ended && (_player.IsPlaying || _player.State == VLCState.Paused);
    internal bool StepFrame()
    {
        if (!HasPicture) return false;
        _player.NextFrame();
        RevealControls();
        return true;
    }

    // ---- Position ----
    internal bool SkipSeconds(int seconds)
    {
        if (_index < 0 || _switching || !_clock.CanSeek) return false;
        return SeekToTime(_clock.Time + seconds * 1000L);
    }
    internal bool SeekToTime(long time)
    {
        if (_index < 0 || _switching || !_clock.CanSeek) return false;
        _pendingResume = 0;
        Sought(_clock.Seek(time));
        return true;
    }
    private void Sought(long time) => (_soughtTo, _soughtAt) = (time, DateTime.UtcNow);
    internal void BeginScrub()
    {
        if (_switching || !_clock.CanSeek) return;
        _seeking = true;
        _pendingResume = 0;
        _resumeAfterScrub = _player.IsPlaying;
        if (_resumeAfterScrub) _player.SetPause(true);
        _lastScrubSeek = DateTime.MinValue;
        RevealControls();
    }
    internal void ScrubTo(double position)
    {
        if (!_seeking) return;
        SetSeek(position);
        if ((DateTime.UtcNow - _lastScrubSeek).TotalMilliseconds >= 80)
        {
            _clock.SeekTo(Seek.Value);
            _lastScrubSeek = DateTime.UtcNow;
        }
        ShowTime((long)(Seek.Value * _clock.Length), _clock.Length);
    }
    internal void EndScrub()
    {
        if (!_seeking) return;
        _seeking = false;
        Sought(_clock.SeekTo(Seek.Value));
        _scrubHoldUntil = DateTime.UtcNow.AddMilliseconds(600);
        if (_resumeAfterScrub) _player.SetPause(false);
        RevealControls();
    }
    private void SetSeek(double position)
    {
        _syncing = true;
        Seek.Value = MiniSeek.Value = Math.Clamp(position, 0, 1);
        _syncing = false;
    }

    // ---- Speed and volume ----
    internal bool SetSpeed(float speed)
    {
        if (!Speeds.Contains(speed)) return false;
        if (_index >= 0 && !_switching && _player.SetRate(speed) == -1) { ShowStatus(Loc.T("This video does not support this playback speed.", "Dieses Video unterstützt diese Geschwindigkeit nicht.")); return false; }
        _speed = speed;
        UpdateSpeed();
        return true;
    }
    private bool StepSpeed(int direction)
    {
        int next = Math.Clamp(Array.IndexOf(Speeds, _speed) + direction, 0, Speeds.Length - 1);
        return SetSpeed(Speeds[next]);
    }
    private static string SpeedLabel(float speed) => speed.ToString("0.##", CultureInfo.CurrentCulture) + "×";
    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_player is null) return; // still loading the window
        VolumeLabel.Text = $"{e.NewValue:0} %";
        _player.Volume = (int)Math.Round(e.NewValue);
        UpdateMuteIcon();
    }
    internal void ChangeVolume(double delta)
    {
        Volume.Value = Math.Clamp(Math.Round(Volume.Value + delta), 0, 125);
        if (delta > 0 && _player.Mute) _player.Mute = false;
        UpdateMuteIcon();
    }
    private void ToggleMute() { _unmuteOnPlay = false; _player.Mute = !_player.Mute; _muted = _player.Mute; UpdateMuteIcon(); }

    // ---- Subtitles ----
    /// <param name="video">The video it was chosen for; the next one may have started in the meantime.</param>
    private void AddSubtitle(string path, string? video)
    {
        if (_index < 0) { ShowStatus(Loc.T("Open a video first, then add its subtitles.", "Zuerst ein Video öffnen, dann die Untertitel hinzufügen.")); return; }
        if (video != _currentPath) { ShowStatus(Loc.T("Subtitles not added: another video is playing now.", "Untertitel nicht hinzugefügt: Inzwischen läuft ein anderes Video.")); return; }
        if (!HasPicture) { _pendingSubtitle = (path, video); return; }
        if (_player.AddSlave(MediaSlaveType.Subtitle, new Uri(path).AbsoluteUri, true)) ShowStatus(Loc.T("Subtitles added: ", "Untertitel hinzugefügt: ") + Path.GetFileName(path));
        else ShowStatus(Loc.T("This subtitle file could not be loaded.", "Diese Untertiteldatei konnte nicht geladen werden."));
    }

    // ---- Every 250 ms ----
    private void UpdatePlayback()
    {
        if (_closing) return;
        UpdateSleepBadge();
        if (_switching || _index < 0) return;
        bool playing = _player.IsPlaying;
        if (playing && _applyOnPlay)
        {
            _applyOnPlay = false;
            _player.SetRate(_speed);
            _player.Volume = (int)Volume.Value; // earlier values are lost when the sound output did not exist yet
            // Windows remembers "muted" per program; a new start must not be silent because of an earlier session.
            if (_unmuteOnPlay) _player.Mute = false;
            _unmuteOnPlay = false;
            var (subtitle, video) = _pendingSubtitle;
            _pendingSubtitle = default;
            if (subtitle is not null && video == _currentPath) AddSubtitle(subtitle, video);
        }
        _clock.Tick();
        long length = _clock.Length, known = _clock.KnownLength;
        if (known > 0) _lastLength = known;
        bool seekable = _clock.CanSeek;
        if (_infoStale && playing && length > 0) { _infoStale = false; if (OpenPanel?.Id == "info") ShowPanel("info"); }
        if (_pendingResume > 0 && seekable && length > 0)
        {
            long resume = _pendingResume;
            _pendingResume = 0;
            if (known <= 0 || resume < known - 2000)
            {
                _clock.Seek(resume);
                Sought(resume);
                ShowStatus(Loc.T("Resumed at ", "Weiter bei ") + Ui.Time(resume), Loc.T("Start over", "Von vorn"), Restart);
            }
        }
        _features.Tick();
        if ((DateTime.UtcNow - _lastSave).TotalSeconds >= 5) { SavePreferences(); if (Library.IsVisible) Library.ReadHistory(_preferences); }
        PlayGlyph.Kind = MiniPlayGlyph.Kind = playing ? GlyphKind.Pause : GlyphKind.Play;
        // A hidden bar needs no repainting; the overlay is expensive to update at 4K.
        if (!(_controlsHidden || WindowState == WindowState.Minimized)) UpdateBar(length, seekable);
        double rest = (DateTime.UtcNow - _lastMovement).TotalSeconds;
        // The pointer may never have been over the mini player, so leaving it is not enough to hide its buttons.
        if (playing && !_seeking && !_menuOpen && !PointerBusy && (_mini ? rest > 2.5 : _fullscreen && !Controls.IsMouseOver && rest > 3)) SetControlsHidden(true);
        if (_mini) FitMiniToVideo();
    }
    private void UpdateBar(long length, bool seekable)
    {
        if (Controls.IsVisible && Math.Abs(Controls.ActualWidth - _arrangedWidth) > .5) ArrangeBar(); // a scale change does not always raise SizeChanged
        Seek.IsEnabled = MiniSeek.IsEnabled = seekable;
        FrameButton.IsEnabled = HasPicture;
        UpdateMuteIcon();
        if (_interrupted) { SetSeek(_lastLength > 0 ? (double)_lastTime / _lastLength : 0); ShowTime(_lastTime, _lastLength); return; }
        if (!_seeking)
        {
            if (DateTime.UtcNow >= _scrubHoldUntil) SetSeek(_ended ? 1 : _clock.Position);
            ShowTime(_ended ? length : _clock.Time, length);
        }
        if (length <= 0) return;
        var chapters = _features.Chapters;
        Seek.SetMarks(chapters.Count > 1 ? chapters.Select(c => (double)c.StartMs / length) : []);
        Seek.SetLoop(_features.LoopA / (double)length, _features.LoopB / (double)length);
    }
    private void ShowTime(long time, long length)
    {
        TimeLabel.Text = Ui.Time(time);
        LengthButton.Content = _preferences.ShowRemaining ? Ui.Time(length - time, true) : Ui.Time(length);
    }
}

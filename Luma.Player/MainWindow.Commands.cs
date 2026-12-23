using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace Luma;
// Every keyboard command, the on-screen display, messages and the preview above the timeline.
public partial class MainWindow
{
    /// <summary>The single entry point for keyboard and media keys. False means "not for the player right now".</summary>
    internal bool Execute(PlayerCommand command)
    {
        if (_closing) return false;
        switch (command)
        {
            case PlayerCommand.Open: ChooseVideo(); return true;
            case PlayerCommand.ShowShortcuts: TogglePanel("shortcuts"); return true;
            case PlayerCommand.AlwaysOnTop: ToggleAlwaysOnTop(); return true;
            case PlayerCommand.Mute: ToggleMute(); ShowVolumeOsd(); return true;
            case PlayerCommand.VolumeUp: ChangeVolume(5); ShowVolumeOsd(); return true;
            case PlayerCommand.VolumeDown: ChangeVolume(-5); ShowVolumeOsd(); return true;
            case PlayerCommand.ExitFullscreen: return Escape();
            case PlayerCommand.ToggleSidebar: ToggleSidebar(); return true;
            case PlayerCommand.SwitchList: SwitchList(); return true;
            case PlayerCommand.SavePlaylist: _ = SavePlaylist(); return true;
            case PlayerCommand.UndoPlaylist: UndoPlaylist(); return true;
            case PlayerCommand.PlayPause when _index < 0: return Welcome.RecentPaths.Count > 0 && ResumeLatest();
        }
        if (_index < 0) return false;
        switch (command)
        {
            case PlayerCommand.PlayPause:
                bool wasPlaying = !_switching && _player.IsPlaying;
                TogglePlay();
                ShowOsd(wasPlaying ? "\uE769" : "\uE768", wasPlaying ? "Pause" : Loc.T("Play", "Wiedergabe"));
                return true;
            case PlayerCommand.Stop: _ = StopPlayback(); return true;
            case PlayerCommand.Next: return Step(1);
            case PlayerCommand.Previous: return Step(-1);
            case PlayerCommand.SeekForward: return Skip(10);
            case PlayerCommand.SeekBack: return Skip(-10);
            case PlayerCommand.SeekForwardSmall: return Skip(3);
            case PlayerCommand.SeekBackSmall: return Skip(-3);
            case PlayerCommand.SeekForwardLarge: return Skip(60);
            case PlayerCommand.SeekBackLarge: return Skip(-60);
            case PlayerCommand.JumpToTime: if (!CanSeek) return false; TogglePanel("jump"); return true;
            case >= PlayerCommand.SeekPercent0 and <= PlayerCommand.SeekPercent9:
                if (!CanSeek) return false;
                _pendingResume = 0;
                long target = _clock.SeekTo((command - PlayerCommand.SeekPercent0) / 10d);
                Sought(target);
                ShowPositionOsd(target, "");
                return true;
            case PlayerCommand.FrameForward: return StepFrame();
            case PlayerCommand.Fullscreen: return ToggleFullscreen();
            case PlayerCommand.MiniPlayer: return ToggleMini();
            case PlayerCommand.AddToPlaylist: AddCurrentToPlaylist(); return true;
            case PlayerCommand.SpeedUp: return SpeedOsd(StepSpeed(1));
            case PlayerCommand.SpeedDown: return SpeedOsd(StepSpeed(-1));
            case PlayerCommand.SpeedReset: return SpeedOsd(SetSpeed(1));
            case PlayerCommand.CycleAudioTrack: return CycleTrack(true);
            case PlayerCommand.CycleSubtitle: return CycleTrack(false);
            case PlayerCommand.AudioDelayUp: return Delay(true, 50);
            case PlayerCommand.AudioDelayDown: return Delay(true, -50);
            case PlayerCommand.SubtitleDelayUp: return Delay(false, 50);
            case PlayerCommand.SubtitleDelayDown: return Delay(false, -50);
            case PlayerCommand.NextChapter: return Chapter(1);
            case PlayerCommand.PreviousChapter: return Chapter(-1);
            case PlayerCommand.LoopAB: return CycleLoop();
            case PlayerCommand.Snapshot: _ = TakeSnapshot(); return true;
            case PlayerCommand.CycleAspectRatio: CycleFormat(true); return true;
            case PlayerCommand.CycleCrop: CycleFormat(false); return true;
            case PlayerCommand.CycleRepeat: CycleRepeat(); ShowOsd(_repeat == RepeatMode.File ? "\uE8ED" : "\uE8EE", RepeatName()); return true;
            case PlayerCommand.MediaInfo: TogglePanel("info"); return true;
            default: return false;
        }
    }
    /// <summary>For everything that needs a place on the timeline.</summary>
    private bool CanSeek => _index >= 0 && !_switching && _clock.CanSeek && _clock.Length > 0;
    /// <summary>Skipping must also work when the length is unknown.</summary>
    private bool CanSkip => _index >= 0 && !_switching && _clock.CanSeek;
    private bool ResumeLatest() { _ = OpenVideo(Welcome.RecentPaths[0]); return true; }
    /// <summary>Escape closes one thing at a time, the topmost first.</summary>
    private bool Escape()
    {
        if (PanelHost.Children.Count > 0) { ClosePanel(); return true; }
        if (_fullscreen && _fullscreenSidebar) { ShowFullscreenSidebar(false); return true; }
        if (_fullscreen) return ToggleFullscreen();
        return _mini && ToggleMini();
    }
    private bool Step(int direction)
    {
        if (!Navigate(direction)) { ShowOsd(direction > 0 ? "\uE893" : "\uE892", direction > 0 ? Loc.T("This is the last video", "Das ist das letzte Video") : Loc.T("This is the first video", "Das ist das erste Video")); return true; }
        ShowOsd(direction > 0 ? "\uE893" : "\uE892", _files[_index].Name);
        return true;
    }
    private bool Skip(int seconds)
    {
        if (!CanSkip) return false;
        SkipSeconds(seconds);
        long target = _soughtTo;
        ShowPositionOsd(target, seconds % 60 == 0 ? $"{(seconds > 0 ? "+" : "−")}1 min   " : $"{(seconds > 0 ? "+" : "−")}{Math.Abs(seconds)} s   ");
        return true;
    }
    /// <summary>Only where the docked timeline does not already show the same.</summary>
    private void ShowPositionOsd(long target, string prefix)
    {
        if (_fullscreen || _mini) ShowOsd("\uE916", $"{prefix}{Ui.Time(target)} / {Ui.Time(_clock.Length)}", Math.Min(1, (double)target / Math.Max(1, _clock.Length)));
    }
    private bool SpeedOsd(bool done) { if (done) ShowOsd("\uEC57", SpeedLabel(_speed)); return done; }
    private bool CycleTrack(bool audio)
    {
        if (!HasPicture) return false;
        object icon = audio ? Ui.AudioTrackIcon(18) : "\uED1E";
        var tracks = ((audio ? _player.AudioTrackDescription : _player.SpuDescription) ?? []).Where(t => !audio || t.Id >= 0).ToArray();
        if (tracks.Length == 0 || (audio && tracks.Length == 1) || tracks.All(t => t.Id < 0)) { ShowOsd(icon, audio ? Loc.T("No other audio track", "Keine weitere Tonspur") : Loc.T("No subtitles", "Keine Untertitel")); return true; }
        int current = Array.FindIndex(tracks, t => t.Id == (audio ? _player.AudioTrack : _player.Spu));
        var next = tracks[(current + 1) % tracks.Length];
        if (audio) _player.SetAudioTrack(next.Id); else _player.SetSpu(next.Id);
        ShowOsd(icon, TrackName(next.Id, next.Name, audio));
        return true;
    }
    private bool Delay(bool audio, int step)
    {
        if (!HasPicture) return false;
        long value = audio ? _features.AudioDelayMs += step : _features.SubtitleDelayMs += step;
        ShowOsd("\uE895", $"{(audio ? Loc.T("Sound", "Ton") : Loc.T("Subtitles", "Untertitel"))}  {value / 1000d:+0.00;−0.00;0} s");
        (OpenPanel?.Body as AdjustPanel)?.Reload();
        return true;
    }
    private bool Chapter(int direction)
    {
        if (!CanSeek) return false;
        var chapters = _features.Chapters;
        if (chapters.Count < 2) { ShowOsd("\uE8FD", Loc.T("No chapters", "Keine Kapitel")); return true; }
        long before = _clock.Time;
        _features.StepChapter(direction);
        // The player reports the new time a moment later, so name the chapter the step leads to.
        var target = direction > 0 ? chapters.FirstOrDefault(c => c.StartMs > before + 250) ?? chapters[^1] : chapters.LastOrDefault(c => c.StartMs < before - 3000) ?? chapters[0];
        Sought(target.StartMs);
        ShowOsd("\uE8FD", target.Name);
        return true;
    }
    internal bool CycleLoop()
    {
        if (!CanSkip) return false;
        var state = _features.CycleLoop();
        ShowOsd("\uE8EE", state switch
        {
            LoopState.WaitingForB => Loc.T($"Start {Ui.Time(_features.LoopA ?? 0)} – choose the end next", $"Anfang {Ui.Time(_features.LoopA ?? 0)} – jetzt das Ende wählen"),
            LoopState.Active => Loc.T($"Repeats {Ui.Time(_features.LoopA ?? 0)} – {Ui.Time(_features.LoopB ?? 0)}", $"Wiederholt {Ui.Time(_features.LoopA ?? 0)} – {Ui.Time(_features.LoopB ?? 0)}"),
            _ => Loc.T("Section repeat off", "Abschnitt nicht mehr wiederholen")
        });
        UpdateBar(_clock.Length, true);
        return true;
    }
    private void CycleFormat(bool aspect)
    {
        if (_switching) return;
        var options = aspect ? AdjustPanel.Aspects : AdjustPanel.Crops;
        int next = (Array.FindIndex(options, o => o.Value == (aspect ? _features.AspectRatio : _features.Crop)) + 1) % options.Length;
        if (aspect) _features.AspectRatio = options[next].Value; else _features.Crop = options[next].Value;
        ShowOsd(aspect ? "\uE799" : "\uE7A8", $"{(aspect ? Loc.T("Aspect ratio", "Seitenverhältnis") : Loc.T("Crop", "Zuschnitt"))}  {AdjustPanel.Names(options)[next].Text}");
        (OpenPanel?.Body as AdjustPanel)?.Reload();
    }
    private void CycleRepeat()
    {
        _repeat = (RepeatMode)(((int)_repeat + 1) % 3);
        UpdateRepeat();
        RevealControls();
    }
    internal async Task TakeSnapshot()
    {
        var path = _switching ? null : await _features.SnapshotAsync();
        if (_closing) return;
        if (path is null) ShowStatus(Loc.T("There is no picture to save right now.", "Gerade gibt es kein Bild zum Speichern."));
        else ShowStatus(Loc.T("Snapshot saved in Pictures", "Standbild gespeichert unter Bilder") + "\\" + Path.GetFileName(Path.GetDirectoryName(path)), Loc.T("Show in folder", "Im Ordner zeigen"), () => ShowInFolder(path));
        LastSnapshot = path;
    }
    internal string? LastSnapshot { get; private set; }
    private static void ShowInFolder(string path) { using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"")); }
    private void ToggleAlwaysOnTop()
    {
        bool on = !Topmost;
        Topmost = on;
        UpdatePin();
        ShowOsd("\uE718", on ? Loc.T("Always on top", "Immer im Vordergrund") : Loc.T("No longer on top", "Nicht mehr im Vordergrund"));
    }
    private void UpdatePin() => PinButton.Visibility = Topmost && !_mini ? Visibility.Visible : Visibility.Collapsed;

    // ---- On-screen display ----
    private readonly DispatcherTimer _osdTimer = new() { Interval = TimeSpan.FromMilliseconds(1300) };
    private bool _osdWired;
    private void ShowVolumeOsd()
    {
        bool muted = _muted || Volume.Value == 0;
        ShowOsd(VolumeIcon(), muted ? Loc.T("Muted", "Stumm") : $"{Volume.Value:0} %", muted ? 0 : Volume.Value / 125);
    }
    internal void ShowOsd(object icon, string text, double? level = null)
    {
        if (!_osdWired) { _osdWired = true; _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); Osd.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180))); }; }
        (OsdIcon.Content, OsdText.Text) = (icon, text);
        OsdLevel.Visibility = level is null || _mini ? Visibility.Collapsed : Visibility.Visible;
        OsdLevel.Value = level ?? 0;
        Osd.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    // ---- Messages ----
    private readonly DispatcherTimer _statusTimer = new();
    private Action? _statusAction;
    private bool _statusWired;
    internal void ShowStatus(string text, string? action = null, Action? run = null)
    {
        if (!_statusWired) { _statusWired = true; _statusTimer.Tick += (_, _) => HideStatus(); }
        StatusLabel.Text = text;
        _statusAction = run;
        StatusAction.Content = action;
        StatusAction.Visibility = action is null ? Visibility.Collapsed : Visibility.Visible;
        StatusToast.Visibility = Visibility.Visible;
        StatusToast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150)));
        _statusTimer.Stop();
        _statusTimer.Interval = TimeSpan.FromSeconds(action is null ? 5 : 8);
        _statusTimer.Start();
        System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(StatusLabel)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
    }
    private void HideStatus() { _statusTimer.Stop(); StatusToast.Visibility = Visibility.Collapsed; }
    private void StatusActionClick(object sender, RoutedEventArgs e) { HideStatus(); _statusAction?.Invoke(); }

    // ---- Preview above the timeline ----
    private SeekPreview? _preview;
    private CancellationTokenSource? _bubbleRequest;
    private double _bubbleRatio, _bubbleShown = -1;
    private async void ShowSeekBubble(double? position)
    {
        if (position is not { } p || !CanSeek || _controlsHidden)
        {
            SeekBubble.IsOpen = false;
            _bubbleRequest?.Cancel();
            _bubbleRequest = null;
            _bubbleShown = -1;
            return;
        }
        long length = _clock.Length, time = (long)(p * length);
        BubbleTime.Text = Ui.Time(time);
        var chapter = _features.Chapters is { Count: > 1 } chapters ? chapters.LastOrDefault(c => c.StartMs <= time) : null;
        BubbleChapter.Text = chapter?.Name;
        BubbleChapter.Visibility = chapter is null ? Visibility.Collapsed : Visibility.Visible;
        _bubbleRatio = Seek.X(p) / Math.Max(1, Seek.ActualWidth);
        if (!SeekBubble.IsOpen) { BubbleFrame.Background = Ui.Brush("Stage"); SeekBubble.IsOpen = true; }
        SeekBubble.HorizontalOffset = _bubbleRatio / 1000; // any change makes the popup ask for its place again
        if (Math.Abs(p - _bubbleShown) * length < 400) return;
        _bubbleShown = p;
        // One token until the pointer leaves: SeekPreview drops outdated requests itself. Cancelling on every move would show no picture until the pointer rests.
        var request = _bubbleRequest ??= new CancellationTokenSource();
        if (_preview is null) { _preview = new SeekPreview(_vlc); _preview.SetMedia(_currentPath, _measured); }
        BitmapSource? frame = null;
        try { frame = await _preview.GetFrameAsync(time, request.Token); } catch (OperationCanceledException) { }
        if (frame is not null && SeekBubble.IsOpen && !request.IsCancellationRequested) BubbleFrame.Background = new System.Windows.Media.ImageBrush(frame) { Stretch = System.Windows.Media.Stretch.Uniform };
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace Luma;
// Start-up, settings and shutdown. Playback, View, Commands and Menus are the other parts of this class.
public partial class MainWindow : Window
{
    private readonly LibVLC _vlc;
    private readonly LibVLCSharp.Shared.MediaPlayer _player;
    private readonly VideoClock _clock;
    private readonly PlaybackFeatures _features;
    private readonly SleepTimer _sleep = new();
    private readonly FolderWatcher _watcher = new();
    private readonly KeyboardRouter _keyboard;
    private readonly Preferences _preferences;
    private readonly DispatcherTimer _timer;
    private readonly WindowChrome? _normalChrome;
    private readonly WindowAppearance _appearance;
    private readonly string? _settingsPath;
    private readonly bool _testing;
    private volatile bool _closing;
    private bool _stopped;
    private WindowState _shownState;
    private DateTime _lastSave = DateTime.UtcNow;

    public MainWindow(string[] args)
    {
        bool smoke = args.Length >= 3 && args[0] == "--smoke-test", shots = args.Length >= 3 && args[0] == "--ui-shots";
        _testing = smoke || shots;
        _unmuteOnPlay = !_testing;
        _settingsPath = smoke ? Path.GetFullPath(args[2]) + ".settings.json" : shots ? Path.Combine(Path.GetFullPath(args[2]), $"settings-{args.ElementAtOrDefault(3)}.json") : null;
        _preferences = _testing ? new Preferences() : Preferences.Load();
        UiLanguage.Current.Apply(_preferences.Language);
        InitializeComponent();
        _normalChrome = WindowChrome.GetWindowChrome(this);
        _appearance = new WindowAppearance(this, () => _fullscreen, () => _mini ? _miniAspect : null) { AllowAnySize = shots };
        RestoreWindowSize();
        if (_testing) { ShowActivated = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -12000; Top = 0; }

        Core.Initialize();
        // The Windows NuGet runtime omits libsamplerate and otherwise chooses the
        // low-quality "ugly" resampler. Ship the matching official VLC plugin:
        // TrueHD/48 kHz -> Windows/44.1 kHz otherwise caused cyclic clock corrections.
        // The last two keep VLC from drawing a thumbnail and the file path over the video after a snapshot.
        _vlc = new LibVLC("--no-video-title-show", "--audio-resampler=samplerate", "--no-snapshot-preview", "--no-osd");
        if (_testing) _vlc.Log += (_, e) => { if (e.Message.Contains("using audio resampler module")) TestAudioResampler = e.Message; };
        _player = new LibVLCSharp.Shared.MediaPlayer(_vlc) { EnableKeyInput = false, EnableMouseInput = false };
        Video.MediaPlayer = _player;
        _features = new PlaybackFeatures(_vlc, _player, _clock = new(_player));
        if (_preferences.Equalizer is { Bands.Length: 10 } equalizer) _features.Equalizer = equalizer;
        _player.TimeChanged += (_, e) => Volatile.Write(ref _lastTime, e.Time);
        _player.EndReached += (_, _) => { int finished = Volatile.Read(ref _playRequest); Dispatcher.BeginInvoke(() => { if (finished == _playRequest) PlaybackEnded(); }); };
        _player.EncounteredError += (_, _) => { int failed = Volatile.Read(ref _playRequest); Dispatcher.BeginInvoke(() => { if (failed == _playRequest) PlaybackFailed(); }); };

        _speed = Speeds.Contains(_preferences.Speed) ? _preferences.Speed : 1;
        _repeat = Enum.IsDefined(_preferences.Repeat) ? _preferences.Repeat : RepeatMode.Off;
        _sidebarVisible = _preferences.SidebarVisible;
        Volume.Value = Math.Clamp(_preferences.Volume, 0, 125);
        VolumeLabel.Text = $"{Volume.Value:0} %";
        AutoNext.IsChecked = _preferences.AutoNext;
        ConnectParts();
        StartUpdates(new(_testing ? new NoUpdates() : new UpdateService()));
        _keyboard = new KeyboardRouter(this, Execute);
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdatePlayback();
        _timer.Start();

        SourceInitialized += (_, _) => ApplyScale();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(() => { ApplyScale(); AlignOverlay(); }, DispatcherPriority.Loaded);
        Loaded += async (_, _) =>
        {
            RefreshTexts();
            UpdateLayoutState();
            bool goOn = RestorePlaylist();
            if (smoke) { await SmokeTest.Run(this, args[1], args[2], args.Length > 3 ? args[3] : null); return; }
            if (shots) { await UiShots.Run(this, args[1], args[2], args.Length > 3 ? args[3] : null); return; }
            _ = CheckForUpdatesLater();
            if (args.Length > 0) await OpenVideo(args[0]); else if (!goOn || !await StartPlaylist()) await Welcome.Show(_preferences);
        };
    }

    private void ConnectParts()
    {
        foreach (var bar in new[] { Seek, MiniSeek })
        {
            bar.ScrubStarted += BeginScrub;
            bar.Scrubbed += ScrubTo;
            bar.ScrubEnded += EndScrub;
        }
        Seek.Hovered += ShowSeekBubble;
        // Keyboard and accessibility tools change the value directly instead of dragging.
        Seek.ValueChanged += (_, e) => { if (!_syncing && !_seeking && !_switching && _clock.CanSeek) { Sought(_clock.SeekTo(e.NewValue)); } };
        SeekBubble.CustomPopupPlacementCallback = (popup, target, _) => [new(new Point(target.Width * _bubbleRatio - popup.Width / 2, -popup.Height - 8), System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        Library.Chosen += ChooseFromFolder;
        Library.SortChosen += order => { _preferences.Sort = order; _ = RefreshFolder(true); };
        ConnectPlaylist();
        Welcome.OpenRequested += ChooseVideo;
        Welcome.VideoChosen += path => _ = OpenVideo(path);
        Welcome.ClearRequested += ClearHistory;
        Welcome.RemoveRequested += path => { _preferences.Positions.Remove(path); SavePreferences(); _ = Welcome.Show(_preferences); };
        _watcher.Changed += () => Dispatcher.BeginInvoke(() => _ = RefreshFolder(false));
        // Follow a sort order changed in Explorer as soon as the player is used again.
        Activated += (_, _) => { if (_preferences.Sort.Key == SortKey.Explorer && (DateTime.UtcNow - _lastListing).TotalSeconds > 3) _ = RefreshFolder(false); _ = CheckPlaylistFiles(); };
        _sleep.Elapsed += () => { if (!_switching && _player.IsPlaying) _player.SetPause(true); ShowStatus(Loc.T("Sleep timer: playback paused", "Schlaftimer: Wiedergabe pausiert")); RevealControls(); };
        SizeChanged += (_, _) => { UpdateSidebarWidth(); UpdatePanelBounds(); AlignOverlayLater(); };
        LocationChanged += (_, _) => AlignOverlayLater();
        _shownState = WindowState;
        StateChanged += (_, _) => { if (WindowState != WindowState.Minimized) _shownState = WindowState; UpdateFrame(); UpdateCaptionButtons(); AlignOverlayLater(); };
    }

    // ---- Second start ----
    /// <summary>Settings are saved and no video is accepted any more: a new Luma may start while this one still closes its file.</summary>
    internal event Action? Leaving;
    /// <summary>Any thread.</summary>
    internal bool IsLeaving => _closing;
    /// <summary>Luma was started again, perhaps with a video or a playlist.</summary>
    internal void Receive(string[] args)
    {
        if (_closing) return;
        if (WindowState == WindowState.Minimized) WindowState = _shownState; // maximized and fullscreen stay what they were
        Activate();
        if (args.Length > 0) _ = OpenVideo(args[0]);
    }

    private void RestoreWindowSize()
    {
        var area = SystemParameters.WorkArea;
        (MinWidth, MinHeight) = (640, 460);
        double width = _preferences.WindowWidth, height = _preferences.WindowHeight;
        // Never resized: start with a size that suits the screen instead of the fixed default.
        if (!_testing && width == 1180 && height == 760) (width, height) = (Math.Max(1180, area.Width * .66), Math.Max(760, area.Height * .72));
        Width = double.IsFinite(width) ? Math.Clamp(width, MinWidth, Math.Max(MinWidth, area.Width)) : 1180;
        Height = double.IsFinite(height) ? Math.Clamp(height, MinHeight, Math.Max(MinHeight, area.Height)) : 760;
        if (_preferences.Maximized) WindowState = WindowState.Maximized;
    }

    internal void SavePreferences()
    {
        RememberPosition();
        _preferences.Volume = (int)Math.Round(Volume.Value);
        _preferences.AutoNext = AutoNext.IsChecked == true;
        _preferences.SidebarVisible = _sidebarVisible;
        _preferences.Speed = _speed;
        _preferences.Repeat = _repeat;
        _preferences.Equalizer = _features.Equalizer == EqualizerSettings.Off ? null : _features.Equalizer;
        SavePlaylistSession();
        if (_mini) _preferences.MiniWidth = ActualWidth;
        var size = _mini ? _beforeMini.Size : RestoreBounds.Size;
        if (!size.IsEmpty) (_preferences.WindowWidth, _preferences.WindowHeight) = (size.Width, size.Height);
        _preferences.Maximized = (_mini ? _beforeMini.State : _fullscreen ? _previousState : _shownState) == WindowState.Maximized;
        _preferences.Save(_settingsPath);
        _lastSave = DateTime.UtcNow;
    }

    // Closing a file on a slow or lost network drive can block for a long time. Hide at once, stop in the background, then really close.
    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_stopped || e.Cancel) return;
        e.Cancel = true;
        if (_closing) return;
        SavePreferences();
        _closing = true;
        Leaving?.Invoke();
        _timer.Stop();
        _features.ClearLoop();
        _keyboard.Dispose();
        _watcher.Dispose();
        SeekBubble.IsOpen = false;
        Hide();
        HandOverUpdate();
        // Previews and a running snapshot use LibVLC, so they end before the player stops.
        var shutdown = Task.Run(async () => { await _transport.WaitAsync(); _preview?.Dispose(); _features.Dispose(); _player.Stop(); });
        if (await Task.WhenAny(shutdown, Task.Delay(4000)) != shutdown) { Process.GetCurrentProcess().Kill(); return; } // settings are already saved
        Video.MediaPlayer = null;
        _player.Dispose();
        _vlc.Dispose();
        _stopped = true;
        Close();
    }
}

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Controls.Primitives;
using LibVLCSharp.Shared;
using Microsoft.Win32;

namespace Luma;
public partial class MainWindow : Window
{
    private readonly LibVLC _vlc;
    private readonly LibVLCSharp.Shared.MediaPlayer _player;
    private readonly Preferences _preferences;
    private readonly DispatcherTimer _timer;
    private List<VideoFile> _files = [];
    private int _index = -1;
    private bool _syncing, _seeking, _fullscreen, _closing, _ended, _sidebarVisible = true;
    private WindowState _previousState;
    private DateTime _lastMovement = DateTime.UtcNow;
    private int _openRequest;
    private string? _currentPath;
    private readonly string? _settingsPath;
    private DateTime _lastSave = DateTime.UtcNow;
    private bool _applySpeed;
    private long _pendingResume;
    private float _speed = 1;
    private bool _menuOpen, _controlsHidden;
    private readonly WindowChrome? _normalChrome;
    private readonly WindowAppearance _appearance;
    private RepeatMode _repeat;
    private bool _resumeAfterScrub;
    private DateTime _lastScrubSeek, _scrubHoldUntil;
    internal static readonly float[] Speeds = [.25f, .5f, .75f, 1f, 1.25f, 1.5f, 1.75f, 2f];
    public MainWindow(string[] args)
    {
        InitializeComponent();
        _normalChrome = WindowChrome.GetWindowChrome(this);
        _appearance = new WindowAppearance(this, () => _fullscreen);
        bool testing = args.Length >= 3 && args[0] == "--smoke-test";
        _settingsPath = testing ? Path.GetFullPath(args[2]) + ".settings.json" : null;
        _preferences = testing ? new Preferences() : Preferences.Load();
        Width = double.IsFinite(_preferences.WindowWidth) ? Math.Clamp(_preferences.WindowWidth, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width)) : 1180;
        Height = double.IsFinite(_preferences.WindowHeight) ? Math.Clamp(_preferences.WindowHeight, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height)) : 760;
        if (_preferences.Maximized) WindowState = WindowState.Maximized;
        _sidebarVisible = _preferences.SidebarVisible;
        UpdateSidebar();
        _speed = Speeds.Contains(_preferences.Speed) ? _preferences.Speed : 1;
        SpeedButton.Content = SpeedLabel(_speed);
        Core.Initialize();
        // The Windows NuGet runtime omits libsamplerate and otherwise chooses the
        // low-quality "ugly" resampler. Ship the matching official VLC plugin:
        // TrueHD/48 kHz -> Windows/44.1 kHz otherwise caused cyclic clock corrections.
        _vlc = new LibVLC("--no-video-title-show", "--audio-resampler=samplerate");
        if (testing) _vlc.Log += (_, e) =>
        {
            if (e.Message.Contains("using audio resampler module")) TestAudioResampler = e.Message;
        };
        _player = new LibVLCSharp.Shared.MediaPlayer(_vlc);
        Video.MediaPlayer = _player;
        _player.EnableKeyInput = false;
        _player.EnableMouseInput = false;
        Volume.Value = Math.Clamp(_preferences.Volume, 0, 100);
        _player.Volume = (int)Volume.Value;
        AutoNext.IsChecked = _preferences.AutoNext;
        _repeat = Enum.IsDefined(_preferences.Repeat) ? _preferences.Repeat : RepeatMode.Off;
        UpdateRepeat();
        _player.EndReached += (_, _) =>
        {
            var finished = Volatile.Read(ref _openRequest);
            Dispatcher.BeginInvoke(() =>
            {
                if (_closing || finished != _openRequest) return;
                _ended = true;
                if (_currentPath is not null) _preferences.Positions.Remove(_currentPath);
                if (_repeat == RepeatMode.File) PlayIndex(_index, true);
                else if (_repeat == RepeatMode.Folder) PlayIndex((_index + 1) % _files.Count, true);
                else if (AutoNext.IsChecked == true && _index + 1 < _files.Count) PlayIndex(_index + 1);
                else { PlayButton.Content = "\uE768"; RevealControls(); }
            });
        };
        _player.EncounteredError += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!_closing) { ShowStatus("This video could not be played. Try another file, or use Next to continue."); RevealControls(); }
        });
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdatePlayback();
        _timer.Start();
        Closed += (_, _) =>
        {
            _closing = true;
            _timer.Stop();
            SavePreferences();
            Video.MediaPlayer = null;
            _player.Stop();
            _player.Dispose();
            _vlc.Dispose();
        };
        Loaded += async (_, _) =>
        {
            if (args.Length >= 3 && args[0] == "--smoke-test") { await SmokeTest.Run(this, args[1], args[2]); return; }
            if (args.Length > 0) await OpenVideo(args[0]);
        };
    }
    internal async Task OpenVideo(string path)
    {
        int request = ++_openRequest;
        try
        {
            var fullPath = Path.GetFullPath(path);
            ShowStatus("Finding videos in this folder…");
            var files = await Task.Run(() => FolderQueue.Read(fullPath));
            if (_closing || request != _openRequest) return;
            _files = files;
            _syncing = true;
            FileList.ItemsSource = _files;
            _syncing = false;
            FolderLabel.Text = Path.GetFileName(Path.GetDirectoryName(fullPath));
            FolderLabel.ToolTip = Path.GetDirectoryName(fullPath);
            PlayIndex(_files.FindIndex(f => string.Equals(f.Path, fullPath, StringComparison.OrdinalIgnoreCase)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        {
            if (request == _openRequest) ShowStatus("Could not open the video: " + ex.Message);
        }
    }
    internal void PlayIndex(int index, bool fromStart = false)
    {
        if (index < 0 || index >= _files.Count || _closing) return;
        SavePreferences();
        ++_openRequest;
        _player.Stop();
        _index = index;
        _ended = false;
        var file = _files[index];
        _currentPath = file.Path;
        _pendingResume = fromStart ? 0 : _preferences.ResumeTime(file.Path);
        if (fromStart) _preferences.Positions.Remove(file.Path);
        _applySpeed = true;
        _syncing = true;
        FileList.SelectedIndex = index;
        FileList.ScrollIntoView(file);
        Seek.Value = 0;
        _syncing = false;
        TitleLabel.Text = file.Name;
        Title = file.Name + " — Luma";
        CountLabel.Text = $"{index + 1} of {_files.Count} videos";
        UpdateNavigation();
        Welcome.Visibility = Visibility.Collapsed;
        QueueEmpty.Visibility = Visibility.Collapsed;
        Video.Visibility = Visibility.Visible;
        StatusLabel.Visibility = Visibility.Collapsed;
        RestartButton.Visibility = Visibility.Collapsed;
        using var media = new Media(_vlc, file.Path, FromType.FromPath);
        if (!_player.Play(media)) ShowStatus("This video could not be opened. You can still try the next video.");
        _player.Volume = (int)Volume.Value;
        RevealControls();
    }
    internal void SavePreferences()
    {
        if (_currentPath is not null && _pendingResume == 0)
            _preferences.Remember(_currentPath, _player.Time, _player.Length, _ended);
        _preferences.Volume = (int)Volume.Value;
        _preferences.AutoNext = AutoNext.IsChecked == true;
        _preferences.SidebarVisible = _sidebarVisible;
        _preferences.Speed = _speed;
        _preferences.Repeat = _repeat;
        var bounds = RestoreBounds;
        if (!bounds.IsEmpty)
        {
            _preferences.WindowWidth = bounds.Width;
            _preferences.WindowHeight = bounds.Height;
        }
        _preferences.Maximized = (_fullscreen ? _previousState : WindowState) == WindowState.Maximized;
        _preferences.Save(_settingsPath);
        _lastSave = DateTime.UtcNow;
    }
    private void RestartClick(object sender, RoutedEventArgs e)
    {
        _pendingResume = 0;
        if (_currentPath is not null) _preferences.Positions.Remove(_currentPath);
        if (_player.IsSeekable) _player.Time = 0;
        RestartButton.Visibility = Visibility.Collapsed;
        StatusLabel.Visibility = Visibility.Collapsed;
    }
    private void FrameClick(object sender, RoutedEventArgs e) => StepFrame();
    internal void StepFrame()
    {
        if (_index < 0 || _ended || (!_player.IsPlaying && _player.State != VLCState.Paused)) return;
        _player.NextFrame();
        RevealControls();
    }
    internal void SkipSeconds(int seconds)
    {
        if (!_player.IsSeekable) return;
        _pendingResume = 0;
        _player.Time = Math.Clamp(_player.Time + seconds * 1000L, 0, Math.Max(0, _player.Length - 1));
        RevealControls();
    }
    internal void SetSpeed(float speed)
    {
        if (!Speeds.Contains(speed)) return;
        if (_index >= 0 && _player.SetRate(speed) == -1) { ShowStatus("This video does not support this playback speed."); return; }
        _speed = speed;
        SpeedButton.Content = SpeedLabel(speed);
    }
    private static string SpeedLabel(float speed) => speed.ToString("0.##", CultureInfo.CurrentCulture) + "×";
    private void SpeedClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var rate in Speeds)
        {
            var item = new MenuItem { Header = SpeedLabel(rate) + (rate == 1 ? "  Normal" : ""), IsCheckable = true, IsChecked = _speed == rate };
            item.Click += (_, _) => SetSpeed(rate);
            menu.Items.Add(item);
        }
        OpenMenu(menu, SpeedButton);
    }
    private async void OpenClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a video — its folder will be added automatically", Filter = "Video files|*.mp4;*.mkv;*.avi;*.mov;*.wmv;*.webm;*.m4v;*.mpg;*.mpeg;*.ts;*.mts;*.m2ts;*.vob;*.flv;*.ogv;*.3gp;*.m2v;*.divx;*.asf|All files|*.*" };
        if (dialog.ShowDialog(this) == true) await OpenVideo(dialog.FileName);
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths) await OpenVideo(paths[0]);
    }
    private void FileSelected(object sender, SelectionChangedEventArgs e) { if (!_syncing && FileList.SelectedIndex >= 0) PlayIndex(FileList.SelectedIndex); }
    private void PreviousClick(object sender, RoutedEventArgs e) => Navigate(-1);
    private void NextClick(object sender, RoutedEventArgs e) => Navigate(1);
    private void Navigate(int direction)
    {
        if (_files.Count == 0) return;
        int target = _index + direction;
        if (_repeat == RepeatMode.Folder) target = (target + _files.Count) % _files.Count;
        PlayIndex(target);
    }
    private void RepeatClick(object sender, RoutedEventArgs e)
    {
        _repeat = (RepeatMode)(((int)_repeat + 1) % 3);
        UpdateRepeat();
        RevealControls();
    }
    private void UpdateNavigation()
    {
        bool wrap = _repeat == RepeatMode.Folder && _files.Count > 1;
        PreviousButton.IsEnabled = _index > 0 || wrap;
        NextButton.IsEnabled = (_index >= 0 && _index + 1 < _files.Count) || wrap;
    }
    private void UpdateRepeat()
    {
        RepeatButton.Content = _repeat == RepeatMode.File ? "\uE8ED" : "\uE8EE";
        RepeatButton.Foreground = _repeat == RepeatMode.Off ? new SolidColorBrush(Color.FromRgb(151, 156, 166)) : (Brush)FindResource("Accent");
        RepeatButton.Background = _repeat == RepeatMode.Off ? Brushes.Transparent : new SolidColorBrush(Color.FromArgb(45, 87, 157, 255));
        RepeatButton.ToolTip = _repeat switch { RepeatMode.Folder => "Repeat folder · Click to repeat one video", RepeatMode.File => "Repeat this video · Click to turn off", _ => "Repeat off · Click to repeat folder" };
        System.Windows.Automation.AutomationProperties.SetName(RepeatButton, _repeat switch { RepeatMode.Folder => "Repeat folder", RepeatMode.File => "Repeat video", _ => "Repeat off" });
        AutoNext.IsEnabled = _repeat == RepeatMode.Off;
        AutoNext.Opacity = AutoNext.IsEnabled ? 1 : .4;
        UpdateNavigation();
    }
    private void PlayClick(object sender, RoutedEventArgs e) => TogglePlay();
    private void TogglePlay()
    {
        if (_index < 0) { OpenClick(this, new RoutedEventArgs()); return; }
        if (_ended || (!_player.IsPlaying && _player.State != VLCState.Paused)) PlayIndex(_index);
        else _player.Pause();
        RevealControls();
    }
    private void MuteClick(object sender, RoutedEventArgs e) { _player.Mute = !_player.Mute; UpdatePlayback(); }
    private void VolumeChanged(object sender, RoutedPropertyChangedEventArgs<double> e) { if (_player is not null) _player.Volume = (int)e.NewValue; }
    private void SeekStart(object sender, MouseButtonEventArgs e)
    {
        if (!_player.IsSeekable) return;
        e.Handled = true;
        Seek.Focus();
        BeginScrub();
        Seek.CaptureMouse();
        ScrubAt(e.GetPosition(Seek).X);
    }
    internal void BeginScrub()
    {
        _seeking = true;
        _pendingResume = 0;
        _resumeAfterScrub = _player.IsPlaying;
        if (_resumeAfterScrub) _player.SetPause(true);
        _lastScrubSeek = DateTime.MinValue;
        RevealControls();
    }
    private void ScrubAt(double x) => ScrubTo(Math.Clamp((x - 6) / Math.Max(1, Seek.ActualWidth - 12), 0, 1));
    internal void ScrubTo(double position)
    {
        _syncing = true;
        Seek.Value = Math.Clamp(position, 0, 1);
        _syncing = false;
        if ((DateTime.UtcNow - _lastScrubSeek).TotalMilliseconds >= 80)
        {
            _player.Position = (float)Math.Min(Seek.Value, .99999);
            _lastScrubSeek = DateTime.UtcNow;
        }
        TimeLabel.Text = $"{FormatTime((long)(Seek.Value * _player.Length))} / {FormatTime(_player.Length)}";
    }
    private void SeekMove(object sender, MouseEventArgs e)
    { if (_seeking && Seek.IsMouseCaptured) { ScrubAt(e.GetPosition(Seek).X); e.Handled = true; } }
    private void SeekEnd(object sender, MouseButtonEventArgs e)
    {
        if (!_seeking) return;
        ScrubAt(e.GetPosition(Seek).X);
        EndScrub();
        Seek.ReleaseMouseCapture();
        e.Handled = true;
    }
    private void SeekCaptureLost(object sender, MouseEventArgs e) { if (_seeking) EndScrub(); }
    internal void EndScrub()
    {
        if (!_seeking) return;
        _player.Position = (float)Math.Min(Seek.Value, .99999);
        _seeking = false;
        _scrubHoldUntil = DateTime.UtcNow.AddMilliseconds(600);
        if (_resumeAfterScrub) _player.SetPause(false);
        RevealControls();
    }
    private void SeekChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (!_syncing && !_seeking && _player is not null && _player.IsSeekable) _player.Position = (float)e.NewValue; }
    private void UpdatePlayback()
    {
        if (_closing) return;
        if (_player.IsPlaying && _applySpeed) { _applySpeed = false; _player.SetRate(_speed); }
        if (_pendingResume > 0 && _player.IsSeekable && _player.Length > 0)
        {
            long resume = _pendingResume;
            _pendingResume = 0;
            if (resume < _player.Length - 2000)
            {
                _player.Time = resume;
                ShowStatus("Resumed at " + FormatTime(resume));
                RestartButton.Visibility = Visibility.Visible;
            }
        }
        if ((DateTime.UtcNow - _lastSave).TotalSeconds >= 5) SavePreferences();
        if (!_seeking && DateTime.UtcNow >= _scrubHoldUntil) { _syncing = true; Seek.Value = Math.Clamp(_player.Position, 0, 1); _syncing = false; }
        Seek.IsEnabled = _player.IsSeekable;
        FrameButton.IsEnabled = !_ended && (_player.IsPlaying || _player.State == VLCState.Paused);
        if (!_seeking) TimeLabel.Text = $"{FormatTime(_player.Time)} / {FormatTime(_player.Length)}";
        PlayButton.Content = _player.IsPlaying ? "\uE769" : "\uE768";
        MuteButton.Content = _player.Mute ? "\uE74F" : "\uE767";
        if (_fullscreen && _player.IsPlaying && !_seeking && !_menuOpen && !Controls.IsMouseOver && (DateTime.UtcNow - _lastMovement).TotalSeconds > 3)
            SetControlsHidden(true);
    }
    private static string FormatTime(long ms) => TimeSpan.FromMilliseconds(Math.Max(0, ms)).ToString(ms >= 3600000 ? @"h\:mm\:ss" : @"m\:ss");
    private void ShowStatus(string text) { StatusLabel.Text = text; StatusLabel.Visibility = Visibility.Visible; }
    private void SidebarClick(object sender, RoutedEventArgs e)
    { _sidebarVisible = !_sidebarVisible; UpdateSidebar(); }
    private void UpdateSidebar()
    { bool show = _sidebarVisible && !_fullscreen; Sidebar.Visibility = show ? Visibility.Visible : Visibility.Collapsed; SidebarColumn.Width = new GridLength(show ? 270 : 0); }
    private void FullscreenClick(object sender, RoutedEventArgs e) => ToggleFullscreen();
    private void ToggleFullscreen()
    {
        if (_index < 0) return;
        _fullscreen = !_fullscreen;
        if (_fullscreen)
        {
            _previousState = WindowState;
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, null);
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            Header.Visibility = Visibility.Collapsed;
            DockedControlsHost.Children.Remove(Controls);
            FullscreenControlsHost.Children.Add(Controls);
            Controls.CornerRadius = new CornerRadius(20);
            Controls.BorderThickness = new Thickness(1);
            Controls.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 32, ShadowDepth = 8, Opacity = .4, Color = Colors.Black };
        }
        else
        {
            FullscreenControlsHost.Children.Remove(Controls);
            DockedControlsHost.Children.Add(Controls);
            Controls.CornerRadius = new CornerRadius(0);
            Controls.BorderThickness = new Thickness(0, 1, 0, 0);
            Controls.Effect = null;
            WindowState = WindowState.Normal;
            WindowChrome.SetWindowChrome(this, _normalChrome);
            ResizeMode = ResizeMode.CanResize;
            WindowState = _previousState;
            Header.Visibility = Visibility.Visible;
        }
        FullscreenButton.Content = _fullscreen ? "\uE73F" : "\uE740";
        WindowFrame.BorderThickness = new Thickness(_fullscreen ? 0 : 1);
        _appearance.UpdateCorners();
        UpdateSidebar();
        RevealControls();
    }
    private void MinimizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
    private void SetControlsHidden(bool hidden)
    {
        if (_controlsHidden == hidden) return;
        _controlsHidden = hidden;
        Controls.IsHitTestVisible = !hidden;
        Controls.BeginAnimation(OpacityProperty, new DoubleAnimation(hidden ? 0 : 1, TimeSpan.FromMilliseconds(180)));
        FullscreenHint.Visibility = _fullscreen && !hidden ? Visibility.Visible : Visibility.Collapsed;
        VideoOverlay.Cursor = hidden ? Cursors.None : Cursors.Arrow;
        Video.Cursor = hidden ? Cursors.None : Cursors.Arrow;
    }
    private void RevealControls()
    { _lastMovement = DateTime.UtcNow; SetControlsHidden(false); FullscreenHint.Visibility = _fullscreen ? Visibility.Visible : Visibility.Collapsed; }
    private void ControlsMouseMove(object sender, MouseEventArgs e) => RevealControls();
    private void VideoMouseMove(object sender, MouseEventArgs e) => RevealControls();
    private void VideoMouseDown(object sender, MouseButtonEventArgs e)
    { if (Controls.IsMouseOver) return; if (e.ClickCount == 2) ToggleFullscreen(); else { VideoOverlay.Focus(); } }
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) OpenClick(this, new RoutedEventArgs());
        else if (e.Key == Key.Space) TogglePlay();
        else if (e.Key == Key.N) Navigate(1);
        else if (e.Key == Key.P) Navigate(-1);
        else if (e.Key == Key.F || e.Key == Key.F11) ToggleFullscreen();
        else if (e.Key == Key.Escape && _fullscreen) ToggleFullscreen();
        else if (e.Key == Key.M) MuteClick(this, new RoutedEventArgs());
        else if (e.Key == Key.E) StepFrame();
        else if (e.Key == Key.Right) SkipSeconds(10);
        else if (e.Key == Key.Left) SkipSeconds(-10);
        else return;
        e.Handled = true;
        RevealControls();
    }
    private void TracksClick(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var audio = new MenuItem { Header = "Audio track" };
        foreach (var track in _player.AudioTrackDescription ?? [])
        {
            int id = track.Id;
            var item = new MenuItem { Header = track.Name, IsCheckable = true, IsChecked = _player.AudioTrack == id };
            item.Click += (_, _) => _player.SetAudioTrack(id);
            audio.Items.Add(item);
        }
        audio.IsEnabled = audio.Items.Count > 0;
        menu.Items.Add(audio);
        var subtitles = new MenuItem { Header = "Subtitles" };
        foreach (var track in _player.SpuDescription ?? [])
        {
            int id = track.Id;
            var item = new MenuItem { Header = track.Name, IsCheckable = true, IsChecked = _player.Spu == id };
            item.Click += (_, _) => _player.SetSpu(id);
            subtitles.Items.Add(item);
        }
        var load = new MenuItem { Header = "Load subtitle file…", IsEnabled = _index >= 0 };
        load.Click += (_, _) =>
        {
            var dialog = new OpenFileDialog { Filter = "Subtitles|*.srt;*.ass;*.ssa;*.vtt;*.sub|All files|*.*" };
            if (dialog.ShowDialog(this) == true && !_player.AddSlave(MediaSlaveType.Subtitle, new Uri(dialog.FileName).AbsoluteUri, true)) ShowStatus("This subtitle file could not be loaded.");
        };
        subtitles.Items.Add(load);
        menu.Items.Add(subtitles);
        OpenMenu(menu, (Button)sender);
    }
    private void OpenMenu(ContextMenu menu, Button button)
    {
        _menuOpen = true;
        RevealControls();
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Top;
        menu.Closed += (_, _) => { _menuOpen = false; RevealControls(); };
        menu.IsOpen = true;
    }
    internal LibVLCSharp.Shared.MediaPlayer TestPlayer => _player;
    internal int CurrentIndex => _index;
    internal IReadOnlyList<VideoFile> Files => _files;
    internal void TestFullscreen() => ToggleFullscreen();
    internal Preferences TestPreferences => _preferences;
    internal string? TestSettingsPath => _settingsPath;
    internal string? TestAudioResampler { get; private set; }
    internal void TestHideControls(bool hidden) => SetControlsHidden(hidden);
}

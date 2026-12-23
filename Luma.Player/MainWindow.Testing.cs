namespace Luma;
// Access for SmokeTest and UiShots only.
public partial class MainWindow
{
    internal LibVLCSharp.Shared.MediaPlayer TestPlayer => _player;
    internal PlaybackFeatures TestFeatures => _features;
    internal Preferences TestPreferences => _preferences;
    internal SleepTimer TestSleep => _sleep;
    internal string? TestSettingsPath => _settingsPath;
    internal string? TestAudioResampler { get; private set; }
    internal int CurrentIndex => _index;
    internal float Speed => _speed;
    internal bool IsSwitching => _switching;
    internal bool IsFullscreen => _fullscreen;
    internal bool IsMini => _mini;
    internal bool ControlsHidden => _controlsHidden;
    internal bool FullscreenSidebarOpen => _fullscreenSidebar;
    internal IReadOnlyList<VideoFile> Files => _files;
    internal nint TestOverlayHandle => OverlayHandle;
    internal void TestFullscreen() => ToggleFullscreen();
    internal void TestHideControls(bool hidden) => SetControlsHidden(hidden);
    internal void TestBubble(double? position) => ShowSeekBubble(position);
    internal Task TestStop() => StopPlayback();
    internal void ApplyScaleForTest(double scale) => ApplyScale(scale);
    internal void TestLayoutFullscreen(bool on) { _keepBounds = true; if (_fullscreen != on) ToggleFullscreen(); _keepBounds = false; }
    internal double TestVideoAspect() => VideoAspect();
    internal void TestUnmuteOnPlay() => _unmuteOnPlay = true;
    internal void TestUpdates(Updater updater) { _updater.Changed -= ShowUpdateState; StartUpdates(updater); }
    internal VideoClock TestClock => _clock;
    internal bool TestEnded => _ended;
    internal bool Interrupted => _interrupted;
    internal LibVLCSharp.Shared.LibVLC TestVlc => _vlc;
    internal Playlist TestPlaylist => _playlist;
    internal bool PlaylistShown => _playlistShown;
    internal bool InPlaylist => _inPlaylist;
    internal string? CurrentPath => _currentPath;
    internal string TestSessionFile => SessionFile;
    internal void TestDrag(IReadOnlyList<VideoRow>? rows) => _dragged = rows;
    internal void TestEndDrag() => EndListDrag(true);
}

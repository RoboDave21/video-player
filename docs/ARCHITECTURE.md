# Luma 2 architecture

Luma is a .NET 10 WPF app on LibVLC 3.0.24 (LibVLCSharp.WPF 3.10.2). It is not an Electron app. Namespace `Luma` everywhere.
Every user-visible string goes through `Loc.T("English", "Deutsch")`. Each file belongs to one of the parts below; the others use only the interface shown here.

## A. Library: `FolderQueue.cs`, `Library/*`

```csharp
public enum SortKey { Explorer, Name, DateModified, DateCreated, Size, Type, Duration }
public sealed record SortOrder(SortKey Key, bool Descending);
public sealed record VideoFile(string Path)      // plus init: long Size; DateTime Modified, Created; TimeSpan? Duration; Name; Extension
public sealed record FolderListing(IReadOnlyList<VideoFile> Files, SortOrder Applied, bool FromExplorer);
public static class FolderQueue {
    public static bool IsVideo(string path);
    public static string DialogFilter { get; }    // OpenFileDialog filter string, videos and playlists
    public static string AddFilter { get; }       // videos only
    public static FolderListing ReadFolder(string folder, SortOrder requested, SortOrder? remembered = null, bool quick = false);
    // requested.Key == Explorer: the exact item order of an open Explorer window/tab showing this folder. Without one:
    // `remembered` (the sort Explorer last had for this folder, stored by the caller), else natural name order.
    // Applied is always the concrete sort (never Explorer) that the UI can display and remember.
    public static FolderListing Read(string selected, SortOrder requested, SortOrder? remembered = null);
    public static List<VideoFile> Sort(IEnumerable<VideoFile> files, SortOrder order);
}
public sealed class FolderWatcher : IDisposable { public event Action? Changed; public void Watch(string? folder); }  // debounced, any thread
public static class ShellThumbnails { public static Task<BitmapSource?> GetAsync(string path, int pixelWidth, CancellationToken ct); } // frozen
```

## B. Playback features: `Playback/*`

```csharp
public sealed class PlaybackFeatures : IDisposable {      // UI thread only
    public PlaybackFeatures(LibVLC vlc, MediaPlayer player, VideoClock clock);
    public void MediaChanged(string path);                // reset per-file state, reapply persistent state (EQ, picture) when playing
    public void Tick();                                   // every 250 ms from the UI timer; drives the A-B loop
    public long AudioDelayMs { get; set; }  public long SubtitleDelayMs { get; set; }
    public string? AspectRatio { get; set; }              // null = default, "16:9", ...
    public string? Crop { get; set; }
    public float Zoom { get; set; }                       // 0 = fit window
    public bool Deinterlace { get; set; }
    public PictureSettings Picture { get; set; }          // record: Brightness, Contrast, Saturation, Gamma, Hue; .Default
    public EqualizerSettings Equalizer { get; set; }      // record: Enabled, Preamp, float[10] Bands; .Off
    public static IReadOnlyList<(string Name, EqualizerSettings Settings)> EqualizerPresets { get; }
    public static IReadOnlyList<string> BandLabels { get; }
    public long? LoopA { get; }  public long? LoopB { get; }  public LoopState CycleLoop();  public void ClearLoop();
    public IReadOnlyList<ChapterMark> Chapters { get; }   // record ChapterMark(int Index, string Name, long StartMs)
    public void GoToChapter(int index);  public void StepChapter(int direction);
    public Task<string?> SnapshotAsync();                 // full resolution into Pictures\Luma, returns the path
    public IReadOnlyList<(string Id, string Name)> AudioDevices { get; }  public string? AudioDevice { get; set; }
    public IReadOnlyList<(string Label, string Value)> MediaInfo();
}
public enum LoopState { Off, WaitingForB, Active }
public sealed class SeekPreview : IDisposable {           // small frame for hovering the timeline; own silent MediaPlayer
    public SeekPreview(LibVLC vlc);  public void SetMedia(string? path);
    public Task<BitmapSource?> GetFrameAsync(long timeMs, CancellationToken ct);   // frozen, about 320 px wide; latest request wins
}
public sealed class SleepTimer { public event Action? Elapsed; public TimeSpan? Remaining { get; } public bool AtEndOfVideo { get; set; } public void Start(TimeSpan? time); }
```

`VideoClock` is the only source for length, position and jumps of the current video; `StreamLength` helps it with formats that store no length. See "Arrow keys without effect" in HANDOFF.md.

## C. Input: `Input/*`

```csharp
public enum PlayerCommand { Open, PlayPause, Next, Previous, SeekForward, SeekBack, SeekForwardSmall, SeekBackSmall, SeekForwardLarge, SeekBackLarge,
    JumpToTime, SeekPercent0 /* ... */, SeekPercent9, FrameForward, VolumeUp, VolumeDown, Mute, Fullscreen, ExitFullscreen, SpeedUp, SpeedDown, SpeedReset,
    CycleAudioTrack, CycleSubtitle, SubtitleDelayUp, SubtitleDelayDown, AudioDelayUp, AudioDelayDown, NextChapter, PreviousChapter, LoopAB, Snapshot,
    CycleAspectRatio, CycleCrop, CycleRepeat, ToggleSidebar, MiniPlayer, AlwaysOnTop, MediaInfo, ShowShortcuts, Stop,
    AddToPlaylist, SwitchList, SavePlaylist, UndoPlaylist }
public sealed record Shortcut(PlayerCommand Command, Key Key, ModifierKeys Modifiers, bool AllowRepeat);
public static class Shortcuts { public static IReadOnlyList<Shortcut> All { get; }  public static Shortcut? Find(Key key, ModifierKeys modifiers);
    public static string KeyText(PlayerCommand command);  // "Leertaste", "Strg+O"; localized, "" when unbound
    public static IReadOnlyList<(string Group, IReadOnlyList<(string Label, string Keys)> Items)> Help { get; } }
// Works wherever keyboard focus is: main window, LibVLCSharp's separate overlay window, the native video child, or nowhere.
public sealed class KeyboardRouter : IDisposable { public KeyboardRouter(Window main, Func<PlayerCommand, bool> execute); }
```

## D. Interface: `App.xaml`, `Themes/*`, `MainWindow*`, `Controls/*`, `Panels/*`, `Preferences.cs`, `WindowAppearance.cs`

Uses A, B and C. Owns all layout, state and persistence.

- `MainWindow.xaml.cs` start-up and wiring, `.Playback.cs` opening, switching, bookmarks, `.View.cs` fullscreen, mini player, folder list, `.Commands.cs` what each `PlayerCommand` does, `.Menus.cs` menus, `.Playlist.cs` everything about the playlist, `.Testing.cs` access for tests
- `Panels/LibraryPanel` shows the folder, `Panels/PlaylistPanel` the playlist. Both use `Panels/VideoList` (selection, dragging, list keys) with `VideoRow`
- `SmokeTest.cs` integration checks, `UiShots.cs` pictures of every window state

## E. Playlists: `Playlists/*`

```csharp
public sealed class PlaylistEntry(string location) { string Location; bool IsLocal, Missing, Playable; string Name; string? Title; long Length; VideoFile File; }
public sealed class Playlist {                            // UI thread only; every edit can be undone
    public event Action<IReadOnlyList<PlaylistEntry>>? Changed;      // the entries before the change
    public IReadOnlyList<PlaylistEntry> Entries { get; }  public string? Path { get; }  public string Name { get; }  public bool Unsaved { get; }
    public void Load(string? path, IEnumerable<PlaylistEntry> entries, bool unsaved = false);  public void Saved(string path, IReadOnlyList<PlaylistEntry> written);
    public void Insert(...); Remove(...); Clear(); Move(...); Step(...); SortByName();  public bool Undo();
}
public static class PlaylistFile {                        // any thread
    public static bool IsPlaylist(string path);  public static List<PlaylistEntry> Read(string path);  // .m3u8, .m3u, .xspf
    public static void Write(string path, IReadOnlyList<PlaylistEntry> entries);                       // always .m3u8
}
```

`PlaylistSession` keeps the current playlist between starts, `VideoCollector` turns dropped files and folders into entries.

`MainWindow` plays from one list at a time: `_inPlaylist` says which. Which tab is visible is separate from that, so looking at the other list changes nothing. An entry, not its position or path, identifies what plays from the playlist, because entries move and a video may be in it twice.

## F. Updates: `Program.cs`, `Updates/*`, `MainWindow.Updates.cs`

`Program.Main` first runs Velopack, because the installer starts the program with its own arguments, then the WPF app. `UpdateService` is the only class that talks to Velopack and GitHub; `Updater` holds the state (checking, available, downloading, ready) for the title bar and the settings. Test runs use `NoUpdates` or a fake and never contact GitHub. Closing the window hands a finished download to Velopack, which waits for the end of the process.

`AppRegistration` is called by the installer only. It lists Luma under "Open with" and in Windows' default apps (playlist files under "Open with" only), below `HKEY_CURRENT_USER`, and removes this when uninstalling. It never makes Luma the default.

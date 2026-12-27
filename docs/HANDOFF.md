# Project handoff: Luma 2

Start here if you continue without the earlier conversation. Then read [ARCHITECTURE.md](ARCHITECTURE.md), [DEVELOPMENT.md](DEVELOPMENT.md) and [AGENTS.md](../AGENTS.md). Describes the state of December 27, 2026.

## Purpose

Luma is a personal Windows player for local videos. Original reason: VLC does not queue the other videos of a folder when one is opened. The owner is not a programmer, speaks German, uses two 4K monitors at 150 % and has folders with hundreds of files of 10 GB and more. Explain outcomes plainly and deliver a runnable build. Reliable playback and a clear interface matter more than many functions.

Luma is native .NET 10 WPF on LibVLC. It is not an Electron app.

## The December 2026 overhaul

The owner asked for a new design sized for 4K at 150 %, Explorer's sort order, a keyboard that works in fullscreen, useful VLC functions and current versions. The code was split into Library, Playback, Input and Interface, see ARCHITECTURE.md.

- **Engine:** LibVLC 3.0.24 and LibVLCSharp 3.10.2, with the matching samplerate plugin.
- **Scaling:** per-monitor DPI awareness (`app.manifest`) plus an own control scale (`UiScale`). Automatic gives 100 % on a 4K screen at 150 % Windows scaling. The owner tried 125 % and 110 %, found both too big, and called 100 % right.
- **Look:** "projector light in a dark cinema", because the owner found blue worn out. All colours are in `Themes/Palette.xaml`. The played part of the timeline runs from ember to gold; the A-B range is teal so that it stands out. The icon (`Assets/Luma.ico`) is drawn by `Controls/LumaMark.cs`; after changing it run `Luma.exe --make-icon Luma.Player\Assets\Luma.ico` and build again.
- **Owner's rules for the bar:** a gap between timeline and play button, so that neither is hit by mistake; the skip message appears only in fullscreen and the mini player; a maximized window has no edge.
- **Icons of the bar** share one stroke and one height. The owner noticed the repeat icon of the icon font, a third higher than its neighbours, and the outlined frame button at once; both are drawn in `Controls/Glyph.cs` now. Only fullscreen may be bigger. Chapter buttons are there only while a video has chapters.
- **Start screen** (since 2.2.0): two separate switches, watched videos and playlists. The owner does not want to see what was watched last, but resuming must work whatever the switches say. So positions are always stored; `PlaybackBookmark.Hidden` keeps one off the start screen.
- **Nothing in the look of Windows:** the owner notices every foreign window. Menus, text field menus and lists are styled in `Themes/`; messages without the main window use `Controls/NoticeWindow`; updates run without the installer's own window. Only the file dialog belongs to Windows; it is dark when Windows is. The first installation shows `Assets/Luma.splash.png`, made by `--make-icon` as well.
- **Language:** `Loc.T(english, german)` everywhere.

## Playlists (since 2.1.0)

The owner wanted the folder to stay the normal playlist, plus playlists of their own that are filled by dragging, saved as a file as in VLC, and easy to switch to. Decisions:

- Two tabs, **Ordner** and **Playlist**. The selected tab is what you see; the gold triangle is what plays. Looking never changes playback, choosing a video does. If the chosen video is already playing from the other list, it goes on without interruption and only the list changes.
- Opening a video means its folder and leaves the playlist alone. Opening a playlist file means the playlist, and it goes on with the entry watched last. Dropping on the video opens, dropping on the list adds.
- There is one current playlist. It is kept in `playlist.json` next to the settings, so nothing is lost without saving. The question about unsaved changes comes only when another playlist would take its place.
- Removing the entry that is playing does not stop it; its follower comes next. Missing files stay, are marked and skipped. Duplicates are left out, with "add anyway".
- Sorting belongs to the folder. The playlist has its own order, a filter, and "sort by name" as a single step that can be undone.
- Saving always writes `.m3u8` in UTF-8 without asking for a format. `.m3u` and `.xspf` are read; saving one leads to "save as". Files below the playlist's folder are written relative, others absolute.
- VLC treats a relative line as part of an address: `%20` is decoded and `#` cuts the rest off, while drive and network paths are taken literally. `PlaylistFile` writes and reads accordingly; keep that when changing it.

Accepted limits: internet addresses are kept but not played; a folder adds at most 5000 videos. When another program has changed the playlist file meanwhile, saving asks before it replaces those changes.

## Problems and their causes

**Keyboard dead in fullscreen.** One click on the video was enough. LibVLCSharp puts overlay content into a separate top-level window; the click activated it, and handlers on the main window never saw a key. `KeyboardRouter` now takes key messages from the thread before WPF dispatches them, whichever window has the focus. Do not add `KeyDown` handlers for player commands. The router also stops Alt and F10 from starting Windows' invisible menu mode and gives the focus back when VLC's own video window takes it.

**Explorer order.** Windows stores no simple "current sort" for a folder. `ExplorerView` asks an open Explorer window or tab for its actual item order through the shell's COM interfaces, on its own thread with a 1.5 s limit, read-only. Without an open window the remembered sort of that folder is used, then the name. Files opened from the desktop, a library or search results have no matching window either.

**M2TS sound with changing pitch** (September). The NuGet runtime lacks `libsamplerate_plugin.dll` and falls back to a poor resampler. Keep the plugin, its copy rule and `--audio-resampler=samplerate` together, and replace the plugin with every LibVLC update; see `Luma.Player/native/README.md`.

**VLC 3.0.24 limits.** Deinterlacing and picture adjustment together leak memory and crash, so each switches the other off. Snapshots with picture adjustment come out green, so the adjustment pauses for about 0.2 s. `--no-snapshot-preview` and `--no-osd` keep VLC from drawing over the video after a snapshot.

**Video in a window of its own.** Opened with a file, Luma called `Play` before `VideoView` had created its native surface (`MediaPlayer.Hwnd` was 0), and VLC opened its own "Direct3D11 output" window. This happened at every start by double-click. `Play` now waits for the surface; the first video of every test group checks it.

**Silent start.** Windows remembers "muted" per program file. Muted test runs left the real app silent, so the first playback of a session switches the sound on.

**Arrow keys without effect in an .m2ts file** (2.0.0, fixed in 2.1.0). Transport and program streams store no length. VLC reads it from the last time stamps of the file and reports 0 when the end is damaged or was never written, as after an interrupted download. Luma refused every jump without a length. For some .mpg and .vob files VLC reports a wrong length and lands in the wrong place. `StreamLength` now measures these files itself and finds the place for a time, and `VideoClock` decides when to use that. Never read `MediaPlayer.Length`, `Time` or `Position` directly in the interface, and never make skipping depend on a known length. An incomplete file says so when it is opened and ends where its video data ends.

**The first click on a slider did nothing** (until 2.1.0). WPF's `Slider` has a class handler that only takes the focus and marks the click as done when the slider does not have it yet, so `OnMouseLeftButtonDown` was never called. `LumaSlider` now registers its own class handler for `MouseDown`, which comes first. Checks that call `BeginScrub` directly cannot see such a problem; the playback group therefore also raises the mouse event itself.

**A lost drive looks like the end.** LibVLC reports `EndReached` when a network or USB drive disappears. An end far before the known length must not delete the bookmark or advance.

**`Stop()` and most setters can block** while a slow file closes. Stopping runs in the background, `_switching` is true meanwhile, and nothing else may touch the player.

**Video airspace.** VLC renders into a native child window; WPF elements beside it cannot cover it. Fullscreen controls, panels and messages therefore live in `VideoView`'s overlay or in popups. Hiding them changes only opacity, never the layout.

**Radeon Alt+R notice in fullscreen** is most likely AMD's own overlay detection. Not confirmed; do not change GPU settings.

## Installer and updates

Luma is public under the MIT license. Installed copies update from GitHub releases through Velopack; see "Releasing" in DEVELOPMENT.md and "Updates" in ARCHITECTURE.md. The owner uses Luma on several PCs, so finished changes should end in a release.

- The owner wants a hint and a click, not silent updates. While a video plays, a finished download only offers the restart; otherwise it is installed when Luma closes.
- `SetAutoApplyOnStartup(false)` is deliberate: every double-click in Explorer starts the program again, and applying a waiting update there would end the running player.
- New VLC versions are only reported, never shipped untested, because the samplerate plugin has to match.
- Luma is not signed; Windows warns when the installer is started. Signing costs money every month and was not wanted for now.

## Data

`%LOCALAPPDATA%\LumaPlayer\settings.json` holds settings, up to 300 positions (path, size, date), finished videos, recent playlists and the last Explorer sort per folder. `playlist.json` beside it holds the current playlist. Old files still load. Tests use their own file. Never publish or print the owner's settings, file names or media.

## Verification

State of December 27, 2026, Windows 11, one 4K monitor at 150 %.

**Automated:** `test.ps1` passes all 732 checks with real playback. They call the window's own functions and post key messages; they are not real mouse or keyboard input. Leave the mouse alone during the `window` group: a movement over its fullscreen window shows the controls again and very likely failed "Pointer and controls disappear together" once.

`test-install.ps1` installs a test copy, updates it with a small package and removes it; the change of versions takes about two seconds.

Release 2.2.0 is public. Its installer and small update package were downloaded again without signing in and are identical to the tested build, and applying the small package to 2.1.1 gives the files of 2.2.0. For 2.0.0, a program posing as version 1.9.0 found and downloaded the release from GitHub. Right after publishing it can take a minute until GitHub shows the new version.

The `playlist` group covers files, folders, editing, undo, playing, missing files, the question about unsaved changes and restoring after a start. It calls the drop functions directly; no drag from a real Explorer window took place. A playlist saved by the test was also opened in the installed VLC 3.0.24, which found every existing file in it, including names with umlauts, `#` and `%`.

The `formats` group converts the sample into ts, m2ts, mpg, vob, avi, wmv, mkv, mov and flv, cuts copies off, and checks skipping by key and by dragging in each of them. The changed length and seek code was also checked against a real 13 GB .m2ts whose last tenth is missing, in a small program outside Luma. WebM is not covered, because the shipped engine has no encoder for it. The crash at the end of a video with `--vout=dummy` is a VLC problem of that output only; Luma does not use it.

**Checked in the real window** (started as Explorer does, operated through Windows' accessibility interface): start with a file ten times, a second file handed to the running player, resume, fullscreen, mini player and back, folder list, folder repeat, settings, play/pause.

With the real mouse, on a video that was just opened: the first click on the timeline jumps, and the first click on the volume slider changes the volume.

**Not checked by hand yet:**

- Installing 2.0.0 by double-click with the Windows warning and the default player button. The installed copy did move from 2.1.0 to 2.1.1, but nobody watched it for the notes here.
- The chapter buttons and the start screen switches (2.2.0) with the real mouse.
- Real keys and mouse in this build: click into the fullscreen video, then arrows, Space and Escape; Alt+Tab; media keys; dragging the timeline or a maximized title bar.
- Playlists by real mouse: dragging from Explorer onto the list and the tab, reordering, the Windows dialogs for adding, opening and saving, "Open with" for a playlist file, and playlists on network drives.
- Changing the sort in an open Explorer window while Luma runs, by real mouse. The automated checks cover reading it.
- Monitors with different scaling, network shares, a drive that disappears, folders with hundreds of large files.
- How equalizer and audio delay sound; deinterlacing with interlaced material.

**Known:** a paused picture is black for about a second after leaving the mini player or toggling the folder list, until VLC redraws it. A damaged or half-downloaded file also stops automatic advance, because it looks like a lost drive.


## Possible next steps

1. Real network shares, very large files, other monitors with different scaling, HDR.
2. Code signing, if the Windows warning becomes a problem.
3. Continuous integration on Windows (playback tests need an interactive desktop).

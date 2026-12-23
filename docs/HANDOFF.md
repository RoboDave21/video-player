# Project handoff: Luma 2

Start here if you continue without the earlier conversation. Then read [ARCHITECTURE.md](ARCHITECTURE.md), [DEVELOPMENT.md](DEVELOPMENT.md) and [AGENTS.md](../AGENTS.md). Describes the state of December 23, 2026.

## Purpose

Luma is a personal Windows player for local videos. Original reason: VLC does not queue the other videos of a folder when one is opened. The owner is not a programmer, speaks German, uses two 4K monitors at 150 % and has folders with hundreds of files of 10 GB and more. Explain outcomes plainly and deliver a runnable build. Reliable playback and a clear interface matter more than many functions.

Luma is native .NET 10 WPF on LibVLC. It is not an Electron app.

## The December 2026 overhaul

The owner asked for a new design sized for 4K at 150 %, Explorer's sort order, a keyboard that works in fullscreen, useful VLC functions and current versions. The code was split into Library, Playback, Input and Interface, see ARCHITECTURE.md.

- **Engine:** LibVLC 3.0.24 and LibVLCSharp 3.10.2, with the matching samplerate plugin.
- **Scaling:** per-monitor DPI awareness (`app.manifest`) plus an own control scale (`UiScale`). Automatic gives 100 % on a 4K screen at 150 % Windows scaling. The owner tried 125 % and 110 %, found both too big, and called 100 % right.
- **Look:** "projector light in a dark cinema", because the owner found blue worn out. All colours are in `Themes/Palette.xaml`. The played part of the timeline runs from ember to gold; the A-B range is teal so that it stands out. The icon (`Assets/Luma.ico`) is drawn by `Controls/LumaMark.cs`; after changing it run `Luma.exe --make-icon Luma.Player\Assets\Luma.ico` and build again.
- **Owner's rules for the bar:** a gap between timeline and play button, so that neither is hit by mistake; the skip message appears only in fullscreen and the mini player; a maximized window has no edge.
- **Nothing in the look of Windows:** the owner notices every foreign window. Menus, text field menus and lists are styled in `Themes/`; messages without the main window use `Controls/NoticeWindow`; updates run without the installer's own window. Only the file dialog belongs to Windows; it is dark when Windows is. The first installation shows `Assets/Luma.splash.png`, made by `--make-icon` as well.
- **Language:** `Loc.T(english, german)` everywhere.

## Problems and their causes

**Keyboard dead in fullscreen.** One click on the video was enough. LibVLCSharp puts overlay content into a separate top-level window; the click activated it, and handlers on the main window never saw a key. `KeyboardRouter` now takes key messages from the thread before WPF dispatches them, whichever window has the focus. Do not add `KeyDown` handlers for player commands. The router also stops Alt and F10 from starting Windows' invisible menu mode and gives the focus back when VLC's own video window takes it.

**Explorer order.** Windows stores no simple "current sort" for a folder. `ExplorerView` asks an open Explorer window or tab for its actual item order through the shell's COM interfaces, on its own thread with a 1.5 s limit, read-only. Without an open window the remembered sort of that folder is used, then the name. Files opened from the desktop, a library or search results have no matching window either.

**M2TS sound with changing pitch** (September). The NuGet runtime lacks `libsamplerate_plugin.dll` and falls back to a poor resampler. Keep the plugin, its copy rule and `--audio-resampler=samplerate` together, and replace the plugin with every LibVLC update; see `Luma.Player/native/README.md`.

**VLC 3.0.24 limits.** Deinterlacing and picture adjustment together leak memory and crash, so each switches the other off. Snapshots with picture adjustment come out green, so the adjustment pauses for about 0.2 s. `--no-snapshot-preview` and `--no-osd` keep VLC from drawing over the video after a snapshot.

**Video in a window of its own.** Opened with a file, Luma called `Play` before `VideoView` had created its native surface (`MediaPlayer.Hwnd` was 0), and VLC opened its own "Direct3D11 output" window. This happened at every start by double-click. `Play` now waits for the surface; the first video of every test group checks it.

**Silent start.** Windows remembers "muted" per program file. Muted test runs left the real app silent, so the first playback of a session switches the sound on.

**Arrow keys without effect in an .m2ts file** (after 2.0.0). Transport and program streams store no length. VLC reads it from the last time stamps of the file and reports 0 when the end is damaged or was never written, as after an interrupted download. Luma refused every jump without a length. For some .mpg and .vob files VLC reports a wrong length and lands in the wrong place. `StreamLength` now measures these files itself and finds the place for a time, and `VideoClock` decides when to use that. Never read `MediaPlayer.Length`, `Time` or `Position` directly in the interface, and never make skipping depend on a known length. An incomplete file says so when it is opened and ends where its video data ends.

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

`%LOCALAPPDATA%\LumaPlayer\settings.json` holds settings, up to 300 positions (path, size, date), finished videos and the last Explorer sort per folder. Old files still load. Tests use their own file. Never publish or print the owner's settings, file names or media.

## Verification

State of December 23, 2026, Windows 11, one 4K monitor at 150 %.

**Automated:** `test.ps1` passes all 560 checks with real playback. They call the window's own functions and post key messages; they are not real mouse or keyboard input.

`test-install.ps1` installs a test copy, updates it with a small package and removes it; the change of versions takes about two seconds.

Release 2.0.0 is public. Its installer was downloaded again and is identical to the tested build; a program posing as version 1.9.0 found and downloaded it from GitHub without signing in. Right after publishing it can take a minute until GitHub shows the new version.

The `formats` group converts the sample into ts, m2ts, mpg, vob, avi, wmv, mkv, mov and flv, cuts copies off, and checks skipping by key and by dragging in each of them. The changed length and seek code was also checked against a real 13 GB .m2ts whose last tenth is missing, in a small program outside Luma. WebM is not covered, because the shipped engine has no encoder for it. The crash at the end of a video with `--vout=dummy` is a VLC problem of that output only; Luma does not use it.

**Checked in the real window** (started as Explorer does, operated through Windows' accessibility interface): start with a file ten times, a second file handed to the running player, resume, fullscreen, mini player and back, folder list, folder repeat, settings, play/pause.

**Not checked by hand yet:**

- Installing 2.0.0 by double-click with the Windows warning, the default player button, and the first real update from 2.0.0 to a later version in the main window.
- Real keys and mouse in this build: click into the fullscreen video, then arrows, Space and Escape; Alt+Tab; media keys; dragging the timeline or a maximized title bar.
- Changing the sort in an open Explorer window while Luma runs, by real mouse. The automated checks cover reading it.
- Monitors with different scaling, network shares, a drive that disappears, folders with hundreds of large files.
- How equalizer and audio delay sound; deinterlacing with interlaced material.

**Known:** a paused picture is black for about a second after leaving the mini player or toggling the folder list, until VLC redraws it. A damaged or half-downloaded file also stops automatic advance, because it looks like a lost drive.


## Possible next steps

1. Real network shares, very large files, other monitors with different scaling, HDR.
2. Code signing, if the Windows warning becomes a problem.
3. Continuous integration on Windows (playback tests need an interactive desktop).

# Luma

A lightweight Windows video player built on LibVLC that plays through a whole folder: open one video and the others next to it are there too, in the same order as in Windows Explorer.

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

## Download

Get **`Luma-win-Setup.exe`** from the [latest release](https://github.com/RoboDave21/video-player/releases/latest) and run it. It needs no administrator rights and no VLC, and adds Luma to the Start menu and the desktop. Windows 11 or 10, 64 bit.

Luma is not signed, so Windows warns about an unknown publisher: choose **More info → Run anyway**.

Installed copies look for updates when starting and show an **Update** button in the title bar; nothing is installed without a click. This can be switched off in the settings. `Luma-win-Portable.zip` runs without installing.

## Features

- **Folder and order.** All videos of the folder with thumbnails. "Like Explorer" takes over the exact order of the Explorer window that shows the folder and remembers it. Or sort by name, date, size, type or length, and filter by name. New and deleted files appear by themselves. Subfolders are not included.
- **Your own playlists.** Next to the folder list there is a **Playlist** tab. Fill it by dropping videos or whole folders on it, with the + next to a video in the folder list, or with the + above the playlist. Drag to reorder, remove with undo, and save it as an `.m3u8` file that VLC opens too. Luma reads `.m3u8`, `.m3u` and `.xspf`. Looking at one list never interrupts what plays from the other; a small gold triangle marks the list that is playing.
- **Playback.** Resume where you stopped, "continue watching" on the start screen, auto next, repeat all or one file, speed from 0.25× to 4×, single frames forward, chapters with their own buttons, A–B loop, jump to a time, a preview picture when hovering the timeline, sleep timer.
- **Sound and picture.** Volume to 125 %, audio tracks and devices, equalizer, subtitle files (also by dropping them on the window), sound and subtitle offset, brightness/contrast/colour, aspect ratio, crop, zoom, deinterlacing, snapshots to `Pictures\Luma`.
- **Window.** Fullscreen with a floating bar that never resizes the video, mini player, always on top, and a control size from 90 to 150 %.
- **Single instance.** A video opened from Explorer goes to the open window.

The interface is German on a German Windows and English elsewhere; this can be changed in the settings.

## Keyboard

Shortcuts work in every window state, whatever was clicked last. F1 shows them all.

| Keys | Action |
|---|---|
| Space, S | play/pause, stop |
| N / P | next / previous video |
| Left / Right | 10 seconds; with Shift 3 seconds, with Ctrl 1 minute |
| 0–9, Ctrl+T | jump to 0–90 %, jump to a time |
| Shift+P / Shift+N | previous / next chapter |
| Up / Down, M | volume, mute |
| + / − / = | faster, slower, normal speed |
| E, R, L | next frame, repeat mode, A–B loop |
| B, V | next audio track, next subtitles |
| J / K, G / H | sound earlier/later, subtitles earlier/later |
| A, C | aspect ratio, crop |
| F or F11, Esc | fullscreen, leave fullscreen |
| I, T, Ctrl+L | mini player, always on top, show or hide the list |
| Q, Ctrl+P | add this video to the playlist, switch between folder and playlist |
| Ctrl+S, Ctrl+Z | save the playlist, undo the last change to it |
| Alt+Up / Alt+Down, Del | move or remove the videos selected in the playlist |
| Shift+S, Ctrl+I, Ctrl+O | snapshot, media information, open |

The media keys of a keyboard or headset work too. The mouse wheel over the video changes the volume; a double-click toggles fullscreen; a right-click opens the menu.

## Good to know

- Videos are opened locally and nothing is uploaded. The only internet access is the update check at GitHub. Settings, positions and recently watched videos stay on this PC in `%LOCALAPPDATA%\LumaPlayer`, also after uninstalling. The settings page can hide the recently watched videos and the playlists from the start screen, and delete all remembered positions.
- To open videos with Luma by default, use the button in the settings, or right-click a video → Open with → Choose another app → Luma → Always. Luma never changes default apps by itself.
- An unsaved playlist is still there after closing Luma. Before another playlist replaces unsaved changes, Luma asks. Files that are missing stay in the list, are marked and are skipped. Internet addresses in a playlist are kept but not played.
- Deinterlacing and picture adjustment cannot be used together; VLC 3 becomes unstable. Choosing one switches the other off.
- Snapshots show the original picture without brightness or colour changes. Frame stepping only goes forward, because VLC cannot step back.

## Build from source

Windows x64, .NET 10 SDK, WPF, LibVLCSharp and LibVLC. Run `./build.ps1`; the result is in `dist/Luma`. Details: [development](docs/DEVELOPMENT.md), [architecture](docs/ARCHITECTURE.md), [handoff](docs/HANDOFF.md), [rules for AI assistants](AGENTS.md), [changes per version](CHANGELOG.md).

## Contributing

Bug reports, ideas and pull requests are welcome. Please open an issue first for larger changes.

## License

Luma's own code is released under the [MIT License](LICENSE). It bundles LibVLCSharp, LibVLC and other components under their own licenses: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
This is an independent player using VideoLAN technology, not an official VLC release.

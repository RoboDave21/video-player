# Luma

A lightweight, portable Windows video player built on LibVLC that plays through a whole folder:
open one video and Previous / Next, Auto next and repeat work across every video next to it.

[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

## Features

- **Folder queue:** the videos in the same folder, sorted naturally (2 before 10), with Previous / Next and Auto next
- **Resume:** reopening a partly watched video continues where you stopped (up to 300 positions)
- **Repeat** folder or current file, playback speed 0.25×–2×, single-frame stepping
- Audio track and subtitle selection, loading external subtitle files
- Auto-hiding fullscreen controls, keyboard shortcuts for everything
- **Single instance:** a video opened from File Explorer goes to the open window
- **Portable:** the .NET runtime and LibVLC are bundled, no VLC installation needed. Nothing is uploaded.

## Download

Get the portable Windows ZIP from [Releases](https://github.com/RoboDave21/video-player/releases), extract it and run `Luma\Luma.exe`.

## Using your player


Open `dist\Luma\Luma.exe`, then click **Choose a video**. You can also drag a video into the window. The player automatically lists the videos from that same folder, starts the one you chose, and enables Previous and Next. Names are sorted naturally (2 before 10). Subfolders are not included. With repeat off, playback stops at the last video.

**Auto next** decides whether the next video starts when the current one finishes. The **Folder list** button hides or shows the list. The **gear** menu contains audio tracks, subtitles and subtitle-file loading. The dedicated **1×** button changes playback speed (0.25×–2×). **▸│** pauses and advances one frame forward per click. The separate **repeat** button cycles through off (gray), repeat folder (blue), and repeat current file (blue with a 1). Repeat takes priority over Auto next, and its setting is remembered.

Drag the timeline knob to scrub through the video; releasing it resumes playback only if the video was playing beforehand. Double-click the video to enter or leave fullscreen. The floating fullscreen bar overlays the video without changing its size. Controls hide after three seconds during playback; move the mouse to bring them back. The app uses charcoal surfaces with blue accents, rounded window corners and a thin outline. Maximizing respects the Windows taskbar; drag the title bar to restore and move the window.

Keyboard shortcuts: Space = play/pause, N/P = next/previous video, Left/Right = seek exactly 10 seconds (clamped at the beginning/end), E = next frame, M = mute, F or F11 = fullscreen, Escape = leave fullscreen, Ctrl+O = open video. Single-frame stepping is forward only.

Reopening a partially watched video automatically resumes at the saved position. **Start over** returns to the beginning. Positions are saved every five seconds and when changing videos or closing the player; completed videos start from the beginning. Up to 300 positions are remembered, and replacing a file invalidates its saved position. Window size/maximized state, folder-list visibility, volume, Auto next and playback speed are remembered. Opening another video from File Explorer sends it to the existing player window.

To open videos directly from File Explorer: right-click a video → **Open with** → **Choose another app** → choose an app on your PC → select `dist\Luma\Luma.exe`. Windows may offer **Always** to make this your default for that video type. This is optional; Luma does not change your default apps automatically.

Keep the entire `dist\Luma` folder together: the executable needs the accompanying files. The build includes the .NET runtime and VLC libraries, so running it does not need a separate VLC installation or developer tools. Preferences and playback positions (including local file paths) are saved locally under `%LOCALAPPDATA%\LumaPlayer`. Videos are opened locally and are not uploaded.

## First version limitations

Sorting follows natural filename order rather than the current File Explorer sort setting. This version does not yet create thumbnails or provide an installer. HDR, unusual codecs, network drives and large libraries need further real-world testing. Frame stepping depends on the video decoder and does not support backward stepping.

## Build from source

Windows x64, .NET 10, WPF, LibVLCSharp 3.10.1 and LibVLC 3.0.23.1. Run `build.ps1` in PowerShell. A project-local SDK is used when available at `.tools\dotnet`.
Details: [docs/DEVELOPMENT.md](docs/DEVELOPMENT.md). Architecture, resolved issues and future work: [docs/HANDOFF.md](docs/HANDOFF.md). Notes for AI coding assistants: [AGENTS.md](AGENTS.md).

Integration check: run `Luma.exe --smoke-test <fixture-folder> <report-path>`. The folder should contain playable `Episode 1.mp4`, `Episode 2.mp4`, and `Episode 10.mp4` (longer than 30 seconds, with moving video around 20 seconds), a non-video file and a subfolder. Tests cover actual VLC playback, displayed frames, routed arrow keys, frame snapshots, pause, navigation, fullscreen overlay geometry, scrubbing, maximized work-area bounds, both repeat modes, auto next, boundaries, errors, settings, resume and forwarding from a second process with a Unicode path. It exits when done and writes a text report and screenshots. Test settings are isolated alongside the report and do not overwrite personal settings.

## Contributing

Bug reports, ideas and pull requests are welcome. Please open an issue first for larger changes.

## License

Luma's own code is released under the [MIT License](LICENSE).
It uses unmodified LibVLCSharp and LibVLC (LGPL-2.1-or-later), which keep their own licenses: see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
This is an independent player using VideoLAN technology, not an official VLC release.

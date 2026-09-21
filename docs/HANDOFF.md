# Project handoff — Luma

Start here if you are continuing this project without the original conversation. Read README.md for user controls, then this file, docs/DEVELOPMENT.md, and AGENTS.md. This document describes the September 21, 2026 baseline; inspect the code when changing behavior.

## Purpose and product direction

Luma is an independent Windows desktop video player using VLC's playback engine, not a fork of VLC's desktop interface. The original problem: opening a single movie in VLC does not automatically create a queue of the other videos in that folder. Luma scans that folder, selects the opened file, and supports previous/next without a manually prepared playlist.

The owner is not a programmer. Explain changes in everyday language and deliver a runnable build. The interface currently uses English; the conversation and quick-start guide have also used German. Luma is a provisional name; branding can change later. Core playback is mostly sufficient for the owner's needs. Prioritize reliable playback and a polished interface over adding lots of features.

Design direction: nearly black/charcoal surfaces, blue accents, clean macOS-inspired spacing and controls, rounded window corners and a subtle outline. Keep ordinary maximize separate from true fullscreen. In fullscreen, controls must float over the video and never change its size when shown or hidden.

## Current capabilities

- Open a local video using the file picker, drag and drop, a command-line path, or Windows Open with.
- Automatically list supported videos in the same folder, naturally sorted by filename (2 before 10), without recursion. It does not follow Explorer's currently selected sort column.
- Previous/next buttons and optional Auto next at the end. No wrap with repeat off.
- Repeat cycles Off -> Folder -> File -> Off. Folder wraps at the end; File restarts the same file. Repeat overrides Auto next without discarding the user's Auto next preference.
- Play/pause, volume, mute, seeking, exactly ten-second arrow-key seeks, forward-only frame stepping, and speed from 0.25x to 2x.
- The separate frame button is a momentary action, not a toggle. The owner explicitly confirmed one frame FORWARD. Repeat-one has its own icon and meaning.
- Drag scrubbing pauses temporarily and resumes only if playback was previously running.
- Audio/subtitle track menus, external subtitle loading, folder sidebar, fullscreen, and custom window chrome.
- Resume bookmarks and preferences saved locally. Opening a second process forwards the path to the existing window.

## Code map and runtime behavior

| File | Responsibility |
| --- | --- |
| Luma.Player/App.xaml | Shared dark colors, button/menu/list/slider templates and keyboard focus visuals. |
| Luma.Player/App.xaml.cs | Startup, single-instance routing, application-level errors, smoke-test entry paths. |
| Luma.Player/MainWindow.xaml | Header, video, folder queue, playback controls and fullscreen overlay host. |
| Luma.Player/MainWindow.xaml.cs | Playback orchestration, events, seeking, repeat, menus, fullscreen, bookmarks. |
| Luma.Player/FolderQueue.cs | Extension filtering and Windows natural filename sorting via StrCmpLogicalW. |
| Luma.Player/Preferences.cs | JSON settings, bookmark validation and persistence; RepeatMode enum. |
| Luma.Player/SingleInstance.cs | Per-user mutex and current-user-only named pipe, JSON arguments, acknowledgement/timeouts. |
| Luma.Player/WindowAppearance.cs | DWM corners/border and WM_GETMINMAXINFO monitor work-area handling. |
| Luma.Player/SmokeTest.cs | In-process integration checks using actual LibVLC playback and separate-process forwarding. |
| Luma.Player/native/ | Required matching samplerate plugin, license and provenance. |
| build.ps1 | Self-contained Windows x64 publish into dist/Luma. |

MainWindow owns LibVLC and MediaPlayer. Native callbacks that affect WPF are marshalled onto the Dispatcher. A 250 ms UI timer updates controls, applies pending resume/speed and manages idle visibility; positions are saved periodically and on navigation/close. Do not perform UI work directly from LibVLC callbacks. Opening a folder is asynchronous and uses a request counter to reject outdated results.

LibVLC renders through a native child window. Ordinary WPF siblings cannot reliably overlay it due to native-window airspace. Fullscreen therefore reparents the SAME Controls element from DockedControlsHost into FullscreenControlsHost inside VideoView's supported overlay content. Fade opacity and disable hit testing to hide it; do not collapse layout rows to hide controls. Menus, scrubbing and mouse presence over controls inhibit idle hiding. Keyboard events are handled on overlay controls as well as the main window and must not execute twice.

Scrubbing uses mouse capture and explicit mouse position mapping. BeginScrub remembers play/pause state; ScrubTo updates the preview and throttles VLC seeks to about 80 ms; EndScrub commits the last position and restores playback when appropriate. Timer updates are suppressed during dragging and briefly after the final seek so delayed VLC timestamps cannot snap the thumb back. Tests invoke this logic directly; retain manual mouse checks as well.

WindowChrome provides native caption dragging, including restore-on-drag from maximized state. Header buttons opt out of caption hit testing. WM_GETMINMAXINFO uses the current monitor's WORK area for maximize and full MONITOR area for fullscreen, in native pixels. DWM corner attributes work on Windows 11; older versions may ignore them.

Settings live in %LOCALAPPDATA%/LumaPlayer/settings.json, not in the repository. They include volume, speed, repeat, Auto next, sidebar, dimensions/maximized state and up to 300 bookmarks. Bookmarks use absolute paths plus file size and modification timestamp; replaced files invalidate them, and completed videos lose their bookmark. Writes use a temporary file then replace the JSON. Smoke tests use a separate settings file beside their report. Do not publish personal settings or media.

## Problems encountered and resolutions

### M2TS audio periodically sounded like its pitch was changing

The owner heard this even in the earliest build, at normal speed, while desktop VLC played the same movie correctly. The representative local movie was an M2TS with TrueHD 5.1 / 48 kHz audio. Its full personal path and the film itself are intentionally not included here.

The Windows VLC NuGet runtime omitted libsamplerate_plugin.dll and selected the basic "ugly" resampler. Diagnostics on that machine showed recurring drift corrections for the output-device configuration. Trying speex produced repeated buffer flushes and was rejected. Official installed VLC 3.0.23 engine binaries were byte-identical to the NuGet engine, so the matching official samplerate plugin was copied into this project. LibVLC is initialized with --audio-resampler=samplerate. The csproj copies the plugin into libvlc/win-x64/plugins/audio_filter in both build and publish output. The owner confirmed that sound became normal.

Keep that DLL, explicit option and copy rule together. Do not remove the plugin as an apparently redundant binary. Do not mix VLC plugin versions casually. See native/README.md for SHA-256 hashes, exact revision, source URLs and license context. The regression test verifies the published player actually loads samplerate. That check does not replace listening tests on real audio devices.

### Fullscreen controls resized the video

The old layout reserved space for the controls, changing the video's available height as the bar appeared. The new native-video overlay placement and opacity-only hiding preserve video dimensions. Tests compare RenderSize before and after hiding/showing.

### Frame button looked like repeat-one

The original icon suggested looping a single file. It became the separate three-state repeat control. Frame stepping now has its own bordered arrow/bar button and pressed feedback without a persistent selected state. E remains frame-forward.

### Custom maximize overlapped the taskbar; title dragging did not restore

Borderless maximize needed monitor work-area bounds. WindowAppearance now handles these, while WindowChrome supplies native caption behavior. Automated bounds checks and an actual maximized-titlebar drag passed on the development machine.

### Timeline allowed clicks but not useful click-and-drag scrubbing

Explicit mouse capture, move/release handling, seek throttling and protection from timer overwrites now implement continuous dragging. Automated play/pause restoration checks and a manual windowed mouse drag passed.

### AMD Radeon Alt+R notification in fullscreen

The owner reported a driver overlay notification. The likely explanation is Radeon overlay detection of the accelerated/fullscreen rendering surface, not Luma deliberately launching Radeon. This was an explanation, not a confirmed driver diagnosis or an implemented fix. Do not silently disable user GPU settings. If it recurs, test overlay/application-profile behavior on that PC.

## Verification status and limits

For the initial GitHub upload, a clean export of the committed files was published successfully using SDK 10.0.401, and the new test.ps1 runner passed all 56 checks against that exported build. The portable baseline release was packaged from this clean build. The source and scripts do not depend on the original working directory or its local shortcut.

The September 21 baseline passed 56 integration assertions using real decoded video, audio-resampler logs, frame snapshot differences, speed, seeks, bookmarks, repeat, auto-next, Unicode second-process forwarding, fullscreen geometry and maximized bounds. A native mouse check verified windowed scrubbing and dragging a maximized title bar. The welcome screen and floating bar were visually inspected.

Do not represent this as comprehensive testing of all codecs, displays or PCs. Fullscreen mouse automation encountered tool coordinate/owned-window targeting errors; fullscreen layout and keyboard paths passed integration checks, but a complete manual fullscreen menu/scrub pass remains useful. The M2TS audio fix was confirmed by the owner on the original machine. The original copyrighted film is not a test asset.

## Suggested next work, in priority order

1. Verify the same build on another PC: audio output/sample rates, real M2TS files, fullscreen drag/menu use, high-DPI and multiple monitors, taskbar positions and auto-hide. Record reproduction steps before changing rendering behavior.
2. Improve robustness around rapid file switching, seek/repeat/end-event races, unavailable/network files and corrupt settings. Keep regression tests tied to actual problems.
3. Improve keyboard and screen-reader accessibility, menu focus, small-window layout and scaling. Consider German localization and clearer tooltips.
4. Add reproducible CI on Windows, deterministic test fixtures with suitable licensing, and dependency lock files. GUI/native playback checks may need an interactive Windows session rather than a headless runner.
5. Split MainWindow playback/state responsibilities into smaller components if complexity grows, preserving the native overlay and Dispatcher constraints.
6. Decide final name/icon, then installer, updates, optional Windows file associations and code signing. No installer or automatic association changes exist today.
7. Consider alternate sort order, folder refresh when files change, thumbnails, HDR/color-management validation and larger libraries when requested. Reverse frame stepping is not implemented.
8. Before broader binary distribution, complete a component-by-component licensing/source-distribution review. Existing third-party notices and source references are included; no project-wide license has been chosen by the owner.

Avoid replacing the playback engine or removing the resampler workaround just to simplify packaging. The central product promise is dependable VLC playback with effortless same-folder navigation.

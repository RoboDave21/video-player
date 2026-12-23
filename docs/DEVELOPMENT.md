# Development

To only use Luma, install it as described in the [README](../README.md).

## Develop or use an AI coding assistant

Use Windows x64 (Windows 11 is the visual baseline), Git and the .NET 10 SDK. The SDK is needed to build; the runtime alone is insufficient. Get the SDK from https://dotnet.microsoft.com/download/dotnet/10.0 . No API keys, server, database, npm installation or paid service is required.

In PowerShell:

```powershell
git clone https://github.com/RoboDave21/video-player.git
cd video-player
dotnet --version
.\build.ps1
.\dist\Luma\Luma.exe
```

build.ps1 uses .tools/dotnet/dotnet.exe if present, otherwise dotnet from PATH. The original machine used SDK 10.0.401. The local SDK is not uploaded; a compatible .NET 10 SDK can restore/publish the project. NuGet downloads LibVLCSharp, LibVLC and Velopack on the first build, so internet access is needed then. The tracked matching samplerate plugin is copied automatically by the csproj. No required project files live outside the checkout.

If local policy prevents running PowerShell scripts, the equivalent build command is:

```powershell
dotnet publish .\Luma.Player\Luma.Player.csproj -c Release -r win-x64 --self-contained true -o .\dist\Luma
```

Output is dist/Luma. Open Luma.cmd is a location-independent launcher after building. The old .lnk shortcut was machine-specific and is ignored. Close Luma before publishing over its directory to avoid locked DLLs.

Read AGENTS.md and docs/HANDOFF.md before editing. docs/ARCHITECTURE.md maps the source files. This is a code-behind WPF app, not a web app or VLC's desktop source tree.

## Verification

After building, supply your own MP4 with audio, over 30 seconds long, with visible motion around 20 seconds:

```powershell
.\test.ps1 -SampleVideo 'C:\path\to\sample.mp4'
```

The script copies the sample into isolated fixture folders under test-output/run-<id> and starts the real player once per test group. Independent groups run at the same time in windows outside the visible screen; the `formats` group creates its own test videos; the `playlist` group builds its own folders and playlist files; the `window` group shows its window and needs the focus, so it runs alone at the end. `-Only playback,library` runs selected groups. Put a `features.mkv` with chapters, two audio tracks and a subtitle next to the sample to include those checks. Personal settings are not touched. Outputs and samples are excluded from Git.

For design work, `Luma.exe --ui-shots <folder with at least 3 videos> <output folder> [4k|hd|min|en]` saves a picture of every window state at 150 %, without showing the window.

Frame-step checks compare decoded snapshots, so still/black frames around the seek position are unsuitable. The original fixture was a roughly 33-second Big Buck Bunny trailer; it and the owner's movies are not redistributed. A different sample can expose timing/codec differences; investigate failures rather than weakening checks automatically.

Also check by hand: click into the video in fullscreen and use the keyboard, Alt+Tab away and back, media keys, dragging the timeline while playing and paused, menus in fullscreen, dragging a maximized title bar, and moving the window between monitors with different scaling. Automated checks do not prove every real mouse and keyboard path.

`./test-install.ps1` builds two versions of a test copy, installs the first into `test-output`, updates it from a local folder and removes it again. The copy has its own name and leaves the real Luma and its settings alone.

## Releasing

Only a release reaches installed copies; a push alone does not.

1. Raise `<Version>` in `Luma.Player/Luma.Player.csproj` and add a section to `CHANGELOG.md`.
2. Commit and push to `main`.
3. `./release.ps1 -Publish`. It builds, runs `test.ps1` and `test-install.ps1`, packs the installer and publishes it as `v<version>` with the signed-in GitHub CLI. Without `-Publish` it stops before the upload.

Each release holds the installer, a portable ZIP, a full package and from the second installer release on a small `delta` package with only the changes. Do not delete or rename these files or `releases.win.json`: installed copies need them. The package id `Luma` must stay, otherwise existing copies no longer find updates.

The installer puts Luma into `%LOCALAPPDATA%\Luma\current`. Settings are in `%LOCALAPPDATA%\LumaPlayer` and survive updates and uninstalling.

## Updating VLC

`.github/workflows/check-components.yml` looks every Monday for new versions of LibVLC, LibVLCSharp and Velopack and opens an issue. GitHub pauses scheduled workflows after 60 days without activity in a public repository; it can be switched on again on the Actions page.

1. Raise the package version in the project file.
2. Take `libsamplerate_plugin.dll` from the official VLC archive of exactly the same version, compare the engine DLLs, and update `Luma.Player/native/README.md` and `SampleratePluginVersion`. The build stops if they differ.
3. Update versions and source links in `THIRD-PARTY-NOTICES.md`, run `test.ps1`, then release.

## Prompt for a new AI session

> This is Luma, a Windows WPF video player built on LibVLC. Read AGENTS.md, README.md, docs/DEVELOPMENT.md and docs/HANDOFF.md first. Inspect the source rather than assuming previous chat context. Help me build and run it on this PC, then implement my requested changes. Preserve the M2TS samplerate fix, automatic folder queue and fullscreen overlay. Explain your work plainly because I am not a programmer.

# Set up and build on another PC

## Use the app

Download Luma-win-x64.zip from this repository's GitHub Releases page while signed in with access to this private repository. Extract the entire ZIP, then open Luma/Luma.exe. Keep its accompanying files together. It includes the .NET runtime and VLC libraries; desktop VLC is not required. This personal build is unsigned.

Videos and playback history are not in GitHub. Copy videos separately if desired. The player creates fresh settings on the new PC. You can optionally copy %LOCALAPPDATA%/LumaPlayer/settings.json while Luma is closed, but resume bookmarks use absolute paths and file metadata and may not match on the new PC.

## Develop or use an AI coding assistant

Use Windows x64 (Windows 11 is the visual baseline), Git and the .NET 10 SDK. The SDK is needed to build; the runtime alone is insufficient. Get the SDK from https://dotnet.microsoft.com/download/dotnet/10.0 . Sign into GitHub with repository access before cloning. No API keys, server, database, npm installation or paid service is required.

In PowerShell:

```powershell
git clone https://github.com/RoboDave21/video-player.git
cd video-player
dotnet --version
.\build.ps1
.\dist\Luma\Luma.exe
```

build.ps1 uses .tools/dotnet/dotnet.exe if present, otherwise dotnet from PATH. The original machine used SDK 10.0.401. The local SDK is not uploaded; a compatible .NET 10 SDK can restore/publish the project. NuGet downloads LibVLCSharp.WPF 3.10.1 and VideoLAN.LibVLC.Windows 3.0.23.1 on the first build, so internet access is needed then. The tracked matching samplerate plugin is copied automatically by the csproj. No required project files live outside the checkout.

If local policy prevents running PowerShell scripts, the equivalent build command is:

```powershell
dotnet publish .\Luma.Player\Luma.Player.csproj -c Release -r win-x64 --self-contained true -o .\dist\Luma
```

Output is dist/Luma. Open Luma.cmd is a location-independent launcher after building. The old .lnk shortcut was machine-specific and is ignored. Close Luma before publishing over its directory to avoid locked DLLs.

Read AGENTS.md and docs/HANDOFF.md before editing. MainWindow.xaml and App.xaml control the interface; MainWindow.xaml.cs controls playback. This is a code-behind WPF app, not a web app or VLC's desktop source tree.

## Verification

After building, supply your own MP4 with audio, over 30 seconds long, with visible motion around 20 seconds:

```powershell
.\test.ps1 -SampleVideo 'C:\path\to\sample.mp4'
```

The script creates isolated fixtures and reports under test-output/run-<id>. It copies the sample under three naturally sortable filenames and adds a non-video file and subfolder. It launches the real player in smoke-test mode, waits up to three minutes, prints the report and fails if checks fail. Use an interactive Windows desktop with working video/audio facilities. The test briefly plays before muting and moves/maximizes windows. Personal settings are not overwritten. Outputs and samples are excluded from Git.

The baseline contains 56 checks. Frame-step checks compare decoded snapshots, so still/black frames around the seek position are unsuitable. The original fixture was a roughly 33-second Big Buck Bunny trailer; it and the owner's movies are not redistributed. A different sample can expose timing/codec differences; investigate failures rather than weakening checks automatically.

Also manually check dragging the seek thumb while playing and paused, both repeat modes, frame-step, speed/track menus in fullscreen, idle hide/reveal without resize, maximized titlebar dragging, taskbar clearance and different DPI/monitor arrangements. Automated helper calls do not prove all mouse-event paths.

## Packaging

Source, scripts, docs, notices and the required native plugin are committed. SDKs, build output, test media/reports, personal preferences and machine-specific shortcuts are excluded. A portable ZIP is attached to the baseline release so the app can be used without building. Later source edits require a new build and release asset; Git does not update the ZIP automatically.

Retain native license files and THIRD-PARTY-NOTICES.md when packaging. The owner has not chosen a project-wide license. The repository is private at initial upload; public distribution and formal licensing are separate future decisions.

## Prompt for a new AI session

> This is Luma, a Windows WPF video player built on LibVLC. Read AGENTS.md, README.md, docs/DEVELOPMENT.md and docs/HANDOFF.md first. Inspect the source rather than assuming previous chat context. Help me build and run it on this PC, then implement my requested changes. Preserve the M2TS samplerate fix, automatic folder queue and fullscreen overlay. Explain your work plainly because I am not a programmer.

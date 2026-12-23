# Third-party components

Luma's own code is under the MIT License. It ships with the unmodified components below, which keep their own licenses. The license texts are in the `licenses` folder and in `COPYING.VLC.txt` next to `Luma.exe`.

| Component | License | Source |
|---|---|---|
| LibVLC, libvlccore and most VLC plugins 3.0.24 | LGPL-2.1-or-later | https://download.videolan.org/pub/videolan/vlc/3.0.24/ (`vlc-3.0.24.tar.xz`) |
| VLC plugins that contain GPL components | GPL-2.0-or-later | same archive; libraries in its `contrib` folder |
| `libsamplerate_plugin.dll` from the official VLC 3.0.24 | see below | same archive, `modules/audio_filter/resampler/src.c` |
| LibVLCSharp 3.10.2 | LGPL-2.1-or-later | https://code.videolan.org/videolan/LibVLCSharp |
| .NET 10 runtime and WPF | MIT, with further notices | https://github.com/dotnet/runtime, https://github.com/dotnet/wpf |
| Velopack 1.2.161 (installer and updates) | MIT | https://github.com/velopack/velopack |

**LGPL.** The VLC and LibVLCSharp files are separate DLLs. They can be replaced with own builds of a compatible version; Luma does not prevent this.

**samplerate plugin.** The VLC source file is LGPL-2.1-or-later. Its comment about the GPL refers to libsamplerate before 2016. VLC 3.0.24 builds libsamplerate 0.1.9, which is under the 2-clause BSD license. Provenance and checksums: `Luma.Player/native/README.md`.

**Left out.** The x264 encoder plugin of the NuGet package is not shipped, because Luma never encodes video.

Sources: this repository at the tag of the release contains everything Luma itself is built from. If one of the source archives above should not be available any more, please open an issue at https://github.com/RoboDave21/video-player.

Luma is an independent player and not affiliated with VideoLAN. VLC is a trademark of VideoLAN.

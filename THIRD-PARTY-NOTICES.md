# Third-party components

Luma uses unmodified LibVLCSharp (3.10.1) and VideoLAN.LibVLC.Windows (3.0.23.1) NuGet packages. Their bundled notices and license files should be retained with the application.

- LibVLCSharp: https://code.videolan.org/videolan/LibVLCSharp (LGPL-2.1-or-later)
- LibVLC and VLC plugins: https://www.videolan.org/vlc/ and https://code.videolan.org/videolan/vlc (see individual components for license terms)
- .NET runtime: https://github.com/dotnet/runtime

The build additionally includes the unmodified `libsamplerate_plugin.dll` from official VLC 3.0.23, which is absent from the Windows NuGet package. Its provenance, checksums and source links are recorded in `Luma.Player/native/README.md`. The VLC distribution license is included as `COPYING.VLC.txt`.

This initial build is for local evaluation. Before public redistribution, review the full native plugin inventory and fulfill applicable license and source-distribution requirements.

# Matching VLC audio resampler

`win-x64/plugins/audio_filter/libsamplerate_plugin.dll` is the unmodified x64 plugin from the installed official, Authenticode-signed VLC 3.0.24 build. It is explicitly copied into the native runtime at build and publish time. It must stay in step with `VideoLAN.LibVLC.Windows` updates; do not mix plugins from another VLC major version.

The installed VLC and NuGet 3.0.24 engine binaries were byte-identical:

- libvlc.dll SHA-256: `C0B1BEDBC8E11267B39111733920A6AF73D08791E333E4F8902EAFFE4DAF6DB9`
- libvlccore.dll SHA-256: `C089F281AFFE1E85C61EDD5996C2B496191F82FA5CDC7EF709B0C09BF754CDBE`
- libsamplerate_plugin.dll SHA-256: `75B5FF48BD18003A8A52B3E95F9C88F1EEC508C825CD9C58BF28BC2729AAFDE6`

Official release archive: https://download.videolan.org/pub/videolan/vlc/3.0.24/win64/

Plugin source: https://github.com/videolan/vlc/blob/3.0.24/modules/audio_filter/resampler/src.c

VLC source release: https://download.videolan.org/pub/videolan/vlc/3.0.24/

The NuGet native package includes the basic `ugly` and the disabled-by-default `speex` resamplers, but omits `samplerate`. On the reported M2TS/TrueHD 5.1 48 kHz file and the current Windows output device, the basic resampler repeatedly triggered drift correction at 1x. The same engine with the official `samplerate` plugin did not show those recurring corrections in the comparison interval. Forcing `speex` was also tested and rejected due to repeated buffer flushes.

`COPYING.VLC.txt` is copied from the same VLC distribution. Retain this and the source/provenance links with any distributed build. The plugin source contains a GPL-linkage notice for libsamplerate from before 2016; VLC 3.0.24 builds libsamplerate 0.1.9, which is under the 2-clause BSD license (`licenses/libsamplerate-BSD-2-Clause.txt`).

The build stops when `VideoLAN.LibVLC.Windows` and `SampleratePluginVersion` in the project file differ. Steps for an update: "Updating VLC" in `docs/DEVELOPMENT.md`.

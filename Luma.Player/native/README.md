# Matching VLC audio resampler

`win-x64/plugins/audio_filter/libsamplerate_plugin.dll` is the unmodified x64 plugin from the installed official VLC 3.0.23 build (revision `3.0.23-2-0-g79128878dd`). It is explicitly copied into the native runtime at build and publish time. It must stay in step with `VideoLAN.LibVLC.Windows` updates; do not mix plugins from another VLC major version.

The installed VLC and NuGet 3.0.23.1 engine binaries were byte-identical:

- libvlc.dll SHA-256: `8AE9F16A72441F43FB4AE8F72C843736726E067EA4A8DEF2646748631CC4E872`
- libvlccore.dll SHA-256: `D3475B834DD3EB77910F37F71B0341D358BCBDDA5B9F04CC4A3A8E2BE1BC8E35`
- libsamplerate_plugin.dll SHA-256: `A48E33B922EEC1AF9937329D5A21B1EEAA7E5ADD594FE1DCEB739F0CC2180B5D`

Official release archive: https://download.videolan.org/pub/videolan/vlc/3.0.23/win64/

Plugin source: https://github.com/videolan/vlc/blob/3.0.23/modules/audio_filter/resampler/src.c

VLC source release: https://download.videolan.org/pub/videolan/vlc/3.0.23/

The NuGet native package includes the basic `ugly` and the disabled-by-default `speex` resamplers, but omits `samplerate`. On the reported M2TS/TrueHD 5.1 48 kHz file and the current Windows output device, the basic resampler repeatedly triggered drift correction at 1x. The same engine with the official `samplerate` plugin did not show those recurring corrections in the comparison interval. Forcing `speex` was also tested and rejected due to repeated buffer flushes.

`COPYING.VLC.txt` is copied from the same VLC distribution. Retain this and the source/provenance links with any distributed build. Review the component license terms before public distribution; the plugin source contains a historical GPL-linkage notice for libsamplerate.

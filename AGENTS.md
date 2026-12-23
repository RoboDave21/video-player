# Working on Luma

Read README.md, docs/DEVELOPMENT.md, docs/ARCHITECTURE.md and docs/HANDOFF.md before changing code. The owner is not a programmer: explain outcomes plainly and provide a working Windows build.

- Windows x64, C#/.NET 10 WPF, LibVLCSharp. Keep the "projector light" design system in `Themes/` (warm blacks, screen-white text, gold only for progress and switched-on states) and separate frame-forward and repeat controls. Size everything through `UiScale`; the owner uses 4K at 150 %.
- Preserve automatic same-folder navigation in Explorer's order and all existing keyboard controls. Player keys go only through `KeyboardRouter` and `Shortcuts`; never add `KeyDown` handlers for them.
- All visible text goes through `Loc.T(english, german)`.
- Preserve the matching native samplerate plugin, its publish copy rule and --audio-resampler=samplerate; see Luma.Player/native/README.md.
- Fullscreen controls belong inside VideoView's overlay. Showing them must not resize the video. Native video airspace and separate overlay input routing matter.
- Use monitor work-area bounds for maximize and monitor bounds for fullscreen. Keep native caption dragging.
- Marshal native playback callbacks to WPF's Dispatcher. Protect seeks from periodic slider updates.
- Build with ./build.ps1. Publish only with ./release.ps1 and only when the owner wants a release. For playback changes run ./test.ps1 with a suitable local sample; also perform relevant real mouse/keyboard checks. Do not claim GUI behavior was manually tested when only internal helpers were exercised.
- Keep personal videos, settings, generated test reports, SDKs and build output out of Git. Ship portable builds as release assets, not source-tree binaries, except the required documented native plugin.
- Update the handoff when behavior, architecture, known issues or verification status changes. Do not assume access to previous chat history or machine-specific paths.

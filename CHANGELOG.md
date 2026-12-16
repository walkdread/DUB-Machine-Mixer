# Changelog

All notable changes to DubStemMix for Windows are recorded here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [0.2.1] — 2026-12-16

Audio quality and transport fixes, found by regression testing the playback path.

### Fixed

- Pause, resume, stop, restart, seek and track changes no longer click or burst: the transport
  applies an 8 ms fade/bridge, resets DSP state on discontinuous changes and fades the source
  into a fresh chain so limiter and effect delay lines do not start with a step.
- Stop, seek and track changes from the UI or from the master-audio callback win over the block
  being rendered; the playhead is committed with a compare-and-swap instead of being overwritten.
- Loop seams wrap inside a render block with no zero-fill gap or click.
- Reaching the end of a non-looping song fades the final 8 ms, stops at the duration and raises
  `PlaybackEnded` once; the next Play rewinds and fades in cleanly.
- PANIC fades the effect returns over 60 ms with a squared curve, resets the effect buses and
  ramps fresh effect input/returns back in; it no longer cuts the tails.
- Master peak meters decay while the transport is paused instead of freezing.
- The gain-reduction readout is reset after every meter tick instead of latching the last peak.
- The dubplate control now actually darkens high frequencies: `MasterChain._dubplate` was a
  `readonly` struct field, so the filter updated a defensive copy and acted as a static gain.
- The audio callback no longer allocates an array for tempo-synced delay divisions.
- A `WasapiOut` that fails to initialise is disposed before falling back to WinMM.

### Added

- 11 hardware-free regression tests (86 total) for transport fades, seek/stop callback races,
  loop seams, end-of-song fade, paused master meters, gain-reduction reset, PANIC tail fade
  and the dubplate filter.

## [0.2.0] — 2026-12-16

Stem separation on Windows.

### Added

- Split a full song with `htdemucs_ft` into drums, bass, other and vocals on strips 1–4 of
  a new session, keeping the original song in the project's `pool` for A/B listening.
- Explicit one-time model download: four files, 663 MB in total, pinned revision and
  SHA-256 per file, resumable partial downloads, and a consent dialog that shows size,
  source and license status before any network access. Models are never bundled.
- Sidebar **SPLIT A SONG** zone with drag and drop, **CHOOSE SONG…**, engine status,
  progress bar, per-stem chunk progress, time-left estimate and **CANCEL SPLIT**; one job
  at a time, with a warning when splitting during playback.
- Stem cache in `%USERPROFILE%\Music\DubStemMix\Stems` (fallback
  `%LOCALAPPDATA%\DubStemMix\Stems`): `<song> [<fingerprint>]` folders with `drums.wav`,
  `bass.wav`, `other.wav`, `vocals.wav` and a `stems.json` manifest. Repeated splits with
  the same source and model reuse the cache; cancelled or failed jobs leave nothing behind.
- ONNX Runtime 1.19.2 with DirectML, falling back to CPU when no compatible GPU or
  provider is available; stems are written as stereo 32-bit float WAV at 44.1 kHz.
- 14 separation tests (75 total) covering chunking and overlap-add, decoding/resampling,
  bag output rows, model catalog pins, model-store status and deletion with a fake catalog,
  manifest reuse and invalidation, cancellation cleanup and folder naming.
- `.dubstem` projects now record the original song in `pool` when saved from a split
  session, and restore it when opened.

### Changed

- Version 0.2.0; stem separation moved into scope in `CONSTITUTION.md`.
- Sidebar spacing tightened so the split zone fits at 1060 × 620 DIPs.
- README documents the split workflow, model cache, stems folder, license notice and
  troubleshooting.

## [0.1.0] — 2026-10-26

First native Windows release.

### Added

- Six stem strips and two effect-return strips in a dark WPF console, following the original
  macOS layout.
- Akai MIDImix support: factory CC/note mapping, hot-plug, soft takeover and LED feedback.
- Tape delay, plate/spring reverb, phaser, flanger, siren, syndrum, master kills and limiter,
  ported from the original DSP.
- DROP, HOLD, CRASH, REWIND, SOLO and per-strip throw/keep gestures.
- WASAPI shared-mode output with a WinMM fallback and visible device status.
- 16-bit stereo WAV recording of the master output, written off the audio thread.
- `.dubstem` projects with relative-path-first file references, effect settings, names,
  keep flags, BPM, loop, sync and bus models.
- Drag and drop stems onto strips, the waveform or the sidebar; context menus for load,
  rename and clear.
- Keyboard transport and file shortcuts, maximized startup and responsiveness down to
  1060 × 620 DIPs.
- Crash log in `%LOCALAPPDATA%\DubStemMix\crash.log`.
- 61 hardware-free core tests, a GNU Makefile, a PowerShell fallback and GitHub Actions CI.
- `make run-exe` / `.\make.cmd run-exe` launches the last published executable from the
  console, optionally with a project file, without rebuilding it.

### Not included

- Stem separation, AU/VST hosting, MIDI learn, custom profiles in the UI, an installer.

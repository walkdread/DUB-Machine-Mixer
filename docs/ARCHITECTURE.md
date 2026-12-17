# Architecture

DubStemMix for Windows is deliberately split into a testable audio core and a thin WPF
shell. The audio callback and the screen never share mutable state.

## Layers

```text
┌──────────────────────────────────────────────────────────────┐
│ DubStemMix.App (net8.0-windows, WPF)                         │
│  MainWindow, SettingsWindow, StripView, view models, controls │
│  AudioOutputService · AudioDeviceCatalog · AudioInputMonitor │
│  MidiSurfaceService · WavRecorder · SettingsService          │
│  PromptWindow · crash logging                                │
└───────────────────────────────┬──────────────────────────────┘
                                │ project reference
┌───────────────────────────────▼──────────────────────────────┐
│ DubStemMix.Core (net8.0)                                     │
│  AudioEngine · MixState/MixSnapshot · SurfaceController      │
│  DSP kernels · StemTrack/StemLoader · Project/FileReference  │
│  LegacyLibrary (.dubset) · AudioBufferOptions · SongProbe    │
│  ControllerProfile (Akai MIDImix)                            │
│  Separation: AudioDecoder/StemWriter · OverlapAdd            │
│  OnnxStemSeparator · ModelCatalog/ModelStore · SeparationJob │
└──────────────────────────────┬───────────────────────────────┘
                               │ xUnit
┌──────────────────────────────▼───────────────────────────────┐
│ DubStemMix.Core.Tests                                        │
│  DSP · gain laws · mixer · MIDI · persistence · buffers       │
│  legacy .dubset library · separation                         │
└──────────────────────────────────────────────────────────────┘
```

`Core` may use NAudio to **decode files** and ONNX Runtime to **run separation models**,
but it never opens an output device, reads a window, or depends on `%APPDATA%` or on the
developer's model cache. That is what makes the tests hardware-free and network-free.

## Threads

| Thread | Owns | Rules |
|---|---|---|
| WPF dispatcher | `MixState`, view models, dialogs, settings, project I/O | All UI mutations and `MixState` changes happen here. |
| NAudio audio callback | DSP state, snapshot reads, meter atomics | No allocation, locks, I/O, logging or exceptions. |
| MIDI input callback | Decodes bytes to `SurfaceEvent` | Posts the event to the dispatcher; never touches `MixState` directly. |
| MIDI scan timer | Opens/closes `MidiIn`/`MidiOut` after hot-plug | Reports status; the UI owns the service. |
| Input capture callback (settings dialog) | Peak level of the selected input device | Meter only, never routed into the mixer; writes the peak with one `Interlocked.Exchange`; errors are swallowed and shown inline. |
| Recording writer task | WAV file | Consumes a preallocated ring; never runs on the audio callback. |
| Separation worker (`Task.Run`) | Decoded stereo song, one ONNX session at a time, temporary output folder | One job at a time; decodes and runs fixed chunks; reports progress through `Dispatch`; checks cancellation between chunks; never touches `MixState` or UI. |
| Model download | `.part` files in the model cache | Async HTTP off the UI thread with throttled progress, HTTP Range resume, size check, SHA-256 and atomic move. |

Two `DispatcherTimer`s drive the screen:

- render priority, for the playhead and waveform progress;
- background priority, for peak meters and device status at roughly 30 Hz.

## The snapshot boundary

```text
UI: edit MixState ──► MixState.Snapshot() ──► Volatile.Write(_snapshot)
                                                      │
Audio callback: read one MixSnapshot ◄───────────────┘
```

`MixSnapshot` is immutable: arrays of `StripSnapshot`, `BusSnapshot`, effect values and
transport flags. The callback reads the reference once per block, so a fader move is
heard on the next block and can never tear a block in half.

Meter values go the other way through `Volatile`/`Interlocked` fields
(`StripPeaks`, `BusPeaks`, `MasterPeakL/R`, `GainReductionDb`). The UI polls them; the
audio thread never waits for the UI.

## Signal flow

For every block of up to 8192 frames:

1. For each of the six stem strips, read its `StemTrack` at the playhead, multiply by the
   fader gain (`position^2.5`), and apply mute/solo/DROP/KEEP and throw.
2. Feed the three sends into the delay, reverb and phaser/third-bus inputs.
3. Run the shared buses. Each bus can feed another bus through the previous block's
   buffer, which makes feedback loops impossible and keeps tails alive when a strip is cut.
4. Sum dry strips, bus returns and instruments (siren/syndrum) into the master bus.
5. Run the master chain: Linkwitz-Riley 24 dB/oct kills at 200 Hz and 2500 Hz with linear
   per-band gains, then the soft-knee limiter.
6. Publish peaks and the gain-reduction value; send the block to the output device and,
   when recording, copy it into the preallocated recording ring.

The effect kernels are ports of the original C code: tape delay with modulated read head,
Dattorro plate and spring approximations, phaser, flanger, siren and syndrum. They are
prepared at the engine sample rate and process in place.

## Surface and MIDI

`ControllerProfile` is data: CC tables, note tables, device-name fragment and LED
capability. `SurfaceController` turns abstract events into mix changes and owns soft
takeover state per knob and fader.

The Akai profile is channel 1. The MIDI service opens an input and an output separately
(the output is optional), rescans every two seconds, and sends LED state after each mix
change. A missing device is a status string, not an exception.

Soft takeover works like this: a physical control starts **unpicked**. Its first value is
remembered. It picks up when the incoming value is within 4 % of the current mix value;
until then the mix does not move. `ReleaseKnob`/`ReleaseFader` re-arm the pickup after a
screen edit so the physical control cannot jump.

## Audio devices and buffers

`AudioDeviceCatalog` enumerates active WASAPI shared render/capture endpoints and WinMM
output/input devices. Each option has an id that encodes the backend so it can be
resolved without the list: `default`, `wasapi:<endpointId>`, `wasapi-in:<endpointId>`,
`winmm:<n>` and `winmm-in:<n>`. Duplicate friendly names get a numeric suffix, and
enumeration failures leave only the "System default" entry.

`AudioOutputService.Start` receives an `AudioOutputRequest` (device id, name, buffer
frames). It normalizes the buffer through `AudioBufferOptions` (256, 512 or 1024 frames,
default 512), derives the latency (`WasapiLatencyMilliseconds` uses at least one 10 ms
period; `WinOutLatencyMilliseconds` uses three buffers of at least 20 ms), and tries in
order:

1. the chosen WinMM device when the id is `winmm:<n>`;
2. the chosen WASAPI shared endpoint when the id is `wasapi:<id>`, wrapping the engine
   in `WdlResamplingSampleProvider` when the endpoint mix rate differs and converting to
   mono when the endpoint mix format is mono;
3. the system default WASAPI shared output;
4. the system default WinMM device.

A failure on the chosen device is kept as the visible fallback reason; if every path
fails the backend becomes `off` and the sidebar shows the error. The sidebar also shows
backend, buffer size and latency. Applying a new output device or buffer from
`SettingsWindow` pauses playback with the normal transport fade, disposes the old
output, starts the new request and updates settings.

`AudioInputMonitor` opens the chosen input with WASAPI shared capture (or `WaveInEvent`
for `winmm-in:<n>`) at 50 ms buffers and computes the peak over 16/24/32-bit PCM or
32-bit float. It writes the peak atomically for the dialog's 50 ms timer to poll; it is a
meter only and has no connection to `AudioEngine`. Closing the dialog stops and disposes
the capture.

## Library and playlists (.dubset)

`LegacyLibrary` in `DubStemMix.Core.Projects` is the reader/writer for the original
"Dub Machine Mix Library 2" text format: header line, integer mode, song count, then one
line per song with quoted source path, quoted stems folder, integer flag and duration in
seconds. Parsing accepts LF/CRLF and an optional BOM, unescapes `\\` and `\"` (keeping
unpaired backslashes), reports malformed lines with their line number and rejects
truncated libraries. `Serialize`/`Save` write UTF-8 without BOM with LF endings and
escapes backslashes and quotes.

`LegacyLibraryEntry` derives artist and title from the source file name (split on the
first ` - `), checks source existence, resolves the four WAVs (`drums.wav`, `bass.wav`,
`other.wav`, `vocals.wav`) from the stems folder and exposes `HasStems`.
`LegacyLibrary.NextPrepared(index)` returns the next entry after `index` with all four
stems on disk. `SongProbe.DurationSeconds` reads a file's duration for newly added songs;
`libraryEntry.Duration` comes from the `.dubset` otherwise.

On the UI side `MainViewModel` loads the library drawer's `LibrarySongViewModel` rows
(status `STEMS`, `SPLIT` or `MISSING`), opens and saves `.dubset` files in place, adds
songs, moves entries, loads a prepared song's stems onto strips 1–4 with the original
source in `_poolSource`, and starts separation for an unprepared song. When a split
finishes, the entry's `StemsFolder` is updated, the library is saved and the UI
refreshed — also on the "keep current session" path. With LOOP off,
`Engine.PlaybackEnded` calls `AutoAdvanceLibrary`, which loads and plays the next
prepared entry in playlist order; with LOOP on the current song repeats. A `.dubset`
argument in `App.OnStartup` opens the library after the window appears, and the last
library path is reopened silently on launch when it still exists.

## Stem separation

`SeparationJob` runs one song end to end off the UI thread:

1. Hash the source file with SHA-256 (`FileHash`) and look for the cache folder
   `<outputRoot>/<title> [<fingerprint8>]`. If `stems.json` matches the fingerprint and
   `ModelCatalog.Id` and all four WAVs exist, the cached `SeparationResult` is returned.
2. `AudioDecoder.Load` decodes any NAudio-readable file to stereo Float32 at 44.1 kHz
   (mono is duplicated, channels after the first two are dropped, `WdlResampling`
   resamples) using the same rules as stem loading.
3. For each `StemKind` in order (Drums, Bass, Other, Vocals), `OnnxStemSeparator` opens the
   pinned network from `ModelStore` and runs 343,980-frame chunks (`OverlapAdd`),
   zero-padding the last chunk, reading the network's own bag row (`BagOutput`), and
   accumulating the overlap-add (`StemAccumulator`). It tries DirectML first and falls
   back to a CPU session when a compatible provider cannot start.
4. Every stem is written as soon as its network finishes, as a 44.1 kHz stereo IEEE-float
   WAV (`StemWriter`) in a hidden temporary folder beside the destination. `stems.json` is
   written last and the temporary folder is moved into place. Cancellation is checked
   between chunks and on decode blocks; a cancelled or failed job deletes its temporary
   folder and leaves no partial stems.

`ModelCatalog` pins the four htdemucs_ft files (revision, byte size and SHA-256). The app
shows size, source and license status before calling `ModelStore.DownloadAsync`, which
stores files under `%LOCALAPPDATA%\DubStemMix\Models\htdemucs_ft\8616370e`, resumes `.part`
files with HTTP Range, verifies length and checksum, and moves each finished file into
place. Models are never bundled. `ModelStore` accepts an injectable file catalog so tests
cover presence, status and deletion without the network.

On the UI side `MainViewModel` owns the single active split (`SeparationActive`,
`SeparationProgress`, `SeparationStatus`), warns when playback is running, asks before
discarding unsaved work, shows the download consent dialog, cancels on shutdown, and
loads a finished result on the dispatcher after a second discard check if the session
changed while the split ran: `ResetSession`, the four stems on strips 1–4 with labels
DRUMS/BASS/OTHER/VOCALS, the title from the source file, and the original path in
`_poolSource` (written to `Project.Pool`).

## Persistence

`Project` is a JSON document (`.dubstem`). `FileReference` stores:

- `path`: absolute path at save time;
- `relativePath`: path relative to the project folder, using `/`.

Resolution tries the relative path first, then the absolute path. Missing files are
reported but do not abort the load. `Project.Extra` captures unknown JSON keys and writes
them back on save, so a newer project survives a round-trip through an older app.

Fader, send, mute, solo and throw positions are **not** persisted; the physical console is
the truth. Session settings (recents, last folders, optional `stemsFolder`, last library
path, output and input device ids/names and `AudioBufferFrames`) live in
`%APPDATA%\DubStemMix\settings.json`, separately from projects. Device ids are stored
with the backend prefix so a missing endpoint falls back softly on the next launch.
Legacy `.dubset` playlists are separate user files and are saved in place, never inside
settings. The model cache (`%LOCALAPPDATA%\DubStemMix\Models`) and separated stems
(`%USERPROFILE%\Music\DubStemMix\Stems`, fallback `%LOCALAPPDATA%\DubStemMix\Stems`) are
plain folders outside settings. `project.Pool` keeps the original song reference for a
session that came from a split.

## Failure policy

- A broken settings file falls back to defaults.
- An unplugged MIDI device shows a red status dot and is retried.
- Audio device startup tries the chosen output endpoint/buffer, then the system default
  WASAPI shared output, then WinMM; fallbacks are flagged and the device name, backend,
  buffer size and latency are shown in the sidebar. Input monitor and device enumeration
  errors are shown inline in the AUDIO window, never as a modal during playback.
- A `.dubset` that cannot be parsed reports the line number and leaves the current library
  and session untouched; a library save failure is reported as a notice.
- Unhandled UI exceptions are logged to `%LOCALAPPDATA%\DubStemMix\crash.log` before the
  message box.
- A separation failure or a download/checksum error becomes a notice and a dialog; the
  temporary stems folder is deleted, and a partial model file can resume on the next try.
- Startup is explicit in `App.OnStartup`; XAML `StartupUri` is not used, so a bad resource
  or settings file cannot silently close the process.

## Adding a controller

1. Copy the `ControllerProfile.MidiMix` shape and fill in the CC/note tables.
2. Add it to `ControllerProfile.All`.
3. Check the values with a MIDI monitor.
4. Add a decoding test; the mixer does not change.

A controller with a different physical geometry needs UI and surface changes first, so
open an issue before writing code.

## Tests

The suite (105 tests) exercises the core directly. Audio is generated in memory
(`TestAudio`), projects, legacy libraries and separation outputs use temporary
directories, separation tests use fake separators and fake model catalogs, and no test
opens a window, a device or the network. Real ONNX inference, audio devices and the
Hugging Face download are only exercised by the app. The CI gate is `make check` (format,
build, tests, Release with `-warnaserror`) on `windows-latest`.

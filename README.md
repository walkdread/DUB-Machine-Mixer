<p align="center"><img src="assets/AppIcon-1024.png" width="128" alt="DubStemMix icon"></p>

# DubStemMix for Windows

**A live dub console for the Akai MIDImix, native on Windows.** Put the stems of a tune on
six faders, keep two for the effects, and cut a version the way it was done at King
Tubby's: pull the vocal, throw the snare into the echo, drop everything but bass and drums,
let the spring crash, blow the siren. No DAW, no mapping session, no browser.

This is an independent Windows port of [Yoan Bernabeu's DubStemMix](https://github.com/yoanbernabeu/DubStemMix).
It is built with C#/.NET 8, WPF and NAudio. It does not use Electron, Swift, Audio Units or
a web view.

<p align="center"><img src="docs/screenshots/windows-console.png" width="100%" alt="DubStemMix for Windows: the MIX page with a loaded stem, eight strips and the master section"></p>

> Status: **0.2.1**. The console, MIDImix control, effects, recording, projects and stem
> separation are usable. Third-party plugin hosting is deliberately not included yet; see
> [Scope](#scope).

## Scope

### What this version does

- **Six stem strips** with faders, peak meters, delay/reverb/phaser sends, mute, throw and
  keep. Drop WAV, MP3, AIFF, FLAC or M4A files on a strip, the waveform, or the sidebar.
- **Two effect-return strips**: delay return on strip 7, reverb return on strip 8, with
  their holds and performance gestures.
- **Built-in dub effects**: tape delay with sync and hold, Dattorro-style plate and spring
  reverb, phaser, flanger, soft-knee limiter and the master filter kills.
- **Siren and Syndrum** on strips 5 and 6 when no stem is loaded there.
- **Akai MIDImix support** with hot-plug, soft takeover and LED feedback. No mapping UI:
  the factory mapping is the profile.
- **Master section**: master fader, L/R meters, gain-reduction readout, MIX/FX/MASTER page
  tabs, DROP, REWIND, HOLD, CRASH and SOLO gestures.
- **Stereo 16-bit WAV recording** of the master output, written in the background.
- **Stem separation** with `htdemucs_ft`: drop a full song in **SPLIT A SONG** and the
  four stems (drums, bass, other, vocals) land on strips 1–4 of a new session, with the
  original kept in the project pool. The 663 MB model is downloaded once from Hugging
  Face only after you accept size, source and license; progress and cancel live in the
  sidebar, and repeated splits reuse the cached stems.
- **Projects** (`.dubstem`) with relative-path-first stem references, effect settings,
  strip names, keep flags, BPM, loop, sync, bus models and the original song in `pool`.
- **Dark, responsive console** that opens maximized and works down to 1060 × 620 DIPs.
- **Crash log** and visible device status, so a failure is diagnosable instead of silent.

### What is not here yet

- AU, VST2 or VST3 hosting.
- A batch preparation queue for splitting several songs in one go; split one song at a
  time.
- A settings window. The stems folder defaults to `%USERPROFILE%\Music\DubStemMix\Stems`
  and can be overridden with `stemsFolder` in `settings.json`; models live under
  `%LOCALAPPDATA%\DubStemMix\Models`.
- A macOS-compatible project or setlist workflow. `.dubstem` is the project format.
- MIDI learn, custom controller profiles in the UI, OSC or remote control.
- An installer. The release is a self-contained folder with one executable.

## Requirements

- Windows 10 21H2 or later, or Windows 11, x64.
- A stereo output device (WASAPI shared mode; WinMM fallback).
- 4 GB of free RAM for a typical six-stem song (the audio is decoded into memory).
- For stem separation: about 700 MB of free disk for the one-time model download plus
  room for the separated WAVs, and several minutes of CPU/GPU time per song. ONNX Runtime
  uses DirectML when a compatible GPU is available and falls back to the CPU otherwise.
- An Akai MIDImix for the full console experience; the mouse and keyboard work without it.
- **To build:** the .NET 8 SDK (the repository pins 8.0.427 in `global.json`). Visual
  Studio is optional.

## Run a release build

1. Download `DubStemMix-<version>-win-x64.zip` from this repository's releases page and unzip it.
2. Keep the folder together and run `DubStemMix.exe`. It is self-contained: the .NET
   runtime is not required.
3. Because the binary is not code-signed, SmartScreen may ask for confirmation the first
   time. Choose **More info → Run anyway** if you trust the download.

The published single-file build writes a small native-library extraction cache under
`%TEMP%\.net\DubStemMix` on first launch. Nothing else is installed.

## Your first dub

1. Connect the MIDImix **before** launching if you want the LEDs to follow from the start.
   Hot-plug works too; the app rescans every two seconds.
2. To split a full song, drop one audio file in **SPLIT A SONG** in the sidebar or press
   **CHOOSE SONG…**. The first time, the app explains that it needs the `htdemucs_ft`
   model (four files, 663 MB, from Hugging Face, with the license status) and downloads
   it only if you accept. Progress and **CANCEL SPLIT** appear in the same box. When the
   job finishes, a new session opens with **DRUMS**, **BASS**, **OTHER** and **VOCALS** on
   strips 1–4 and the original song in the project's pool. Splitting the same file again
   with the same model reuses the cached stems in seconds.
3. Or load stems you already have: drop an audio file on **STRIP 1**, use **CHOOSE FILES…**
   in the sidebar or **Load stems…** in a strip's context menu. Repeat on strips 1–6.
4. Press **Space**. The waveform starts moving. Pull a fader, throw a send, press **HOLD**
   on the delay return.
5. Press **MIX / FX / MASTER** in the master section to change what the eight knobs
   control. The knobs use soft takeover: the physical knob has to reach the screen value
   before it moves it.
6. Press **REC** (or `R`) to record the master output. Press it again to stop; the app tells
   you where the WAV was written.
7. **Ctrl+S** saves the session as a `.dubstem` project. The next launch can open it from
   the sidebar's recent list, or by double-clicking the file after you associate it with
   `DubStemMix.exe`.

### The console at a glance

| Area | What it does |
|---|---|
| Strips 1–6 | Stems. Three knobs: delay, reverb and phaser sends on the MIX page. Mute, throw, keep. |
| Strips 5–6, empty | Siren and Syndrum. The pads become instrument gestures; loading a stem turns them back into normal strips. |
| Strip 7 | Delay return. Knobs control delay speed, feedback and reverb length; the fader is the delay return level. |
| Strip 8 | Reverb return. Knobs control reverb rate, decay and delay/reverb balance; the fader is the reverb return level. |
| Master | Fader, stereo meters, limiter gain reduction, page tabs and DROP / REWIND / HOLD / CRASH / SOLO. |
| Sidebar | Session name, load and split zones, engine status and split progress, stems, recent projects, MIDI and audio status, notices. |

### Performance gestures

| Gesture | What it does |
|---|---|
| **DROP** | Momentary dub drop: every strip without **KEEP** falls to silence while held. |
| **HOLD** | Freezes the delay line and lets the tail ride. |
| **CRASH** | Tape stop on the master. |
| **REWIND** | Returns the song to the start. |
| **SOLO** | Clears every solo. |
| **THROW** (strip pad) | Sends the strip fully into its throw target while held. |
| **KEEP** (strip pad) | Protects the strip from DROP. |
| **Siren** | Strips 5/6: gate, rise, hit and roll, plus square and 1/16 pitch modes. |
| **Delay strip pads** | HOLD, ×2 and <2 on the delay return. |
| **Reverb strip pads** | FX ONLY and TAPE STOP on the reverb return. |

The on-screen gestures are momentary: releasing the mouse or losing capture releases the
gesture. The same is true when the MIDI button is released, so a dropped USB cable cannot
leave the console stuck.

## Keyboard

| Key | Action |
|---|---|
| `Space` | Play / pause |
| `S` | Stop |
| `R` | Start / stop recording the master |
| `Esc` | Panic: release every gesture |
| `Home` | Rewind |
| `Ctrl+O` | Open a project |
| `Ctrl+S` | Save |
| `Ctrl+Shift+S` | Save as |
| `Ctrl+N` | New session |

Double-click a strip header to rename it. Right-click a strip for load, rename, clear,
mute/solo, throw and keep. Drag files from Explorer onto a strip, the waveform or the
sidebar's drop zone.

## Akai MIDImix mapping

The factory profile is in `src/DubStemMix.Core/Midi/ControllerProfile.cs`. It is data, not
a branch in the mixer.

| Control | MIDI | Behaviour |
|---|---|---|
| Strip faders 1–8 | CC 19, 23, 27, 31, 49, 53, 57, 61 | Stem levels; faders 7/8 are delay/reverb returns |
| Master fader | CC 62 | Master level |
| Knob row 1, strips 1–8 | CC 16, 20, 24, 28, 46, 50, 54, 58 | MIX: delay send · FX/MASTER: page parameter |
| Knob row 2, strips 1–8 | CC 17, 21, 25, 29, 47, 51, 55, 59 | MIX: reverb send · FX/MASTER: page parameter |
| Knob row 3, strips 1–8 | CC 18, 22, 26, 30, 48, 52, 56, 60 | MIX: phaser send · FX/MASTER: page parameter |
| MUTE 1–8 | Notes 1, 4, 7, 10, 13, 16, 19, 22 | Mute; gestures on instrument/effect strips |
| SOLO 1–8 | Notes 2, 5, 8, 11, 14, 17, 20, 23 | Solo |
| REC ARM 1–8 | Notes 3, 6, 9, 12, 15, 18, 21, 24 | Throw; siren/roll or hold/tape-stop on the special strips |
| BANK LEFT | Note 25 | Back to MIX; hold both banks within 350 ms for panic |
| BANK RIGHT | Note 26 | MIX → FX → MASTER → MIX |
| SOLO MODE | Note 27 | Reserved; no action in 0.2 |

All messages are channel 1. The profile matches by the device name containing `MIDI Mix`;
the input and output are opened separately so a controller without LEDs still works.

## Recording

Recording captures the **master output** after the limiter, at the engine sample rate, as a
16-bit stereo WAV. A preallocated ring buffer and a background writer keep file I/O and
allocation off the audio thread; if the disk falls behind, frames are dropped rather than
stalling the mixer. The default folder is `%USERPROFILE%\Music\DubStemMix Recordings`; if
Windows protects that folder (Controlled Folder Access) or it cannot be created, the app
falls back to `%LOCALAPPDATA%\DubStemMix\Recordings` and says so. The last folder is
remembered in settings. The file name is the session title plus a timestamp.

## Splitting a song

**SPLIT A SONG** turns one full mix into four stems with `htdemucs_ft` (four fine-tuned
Demucs networks: drums, bass, other and vocals).

- **Consent first.** Models are never bundled. The first split shows the model name, total
  download size (four files, 663 MB), source (`StemSplitio/htdemucs-ft-onnx` on Hugging
  Face, pinned revision `8616370e`) and the license status before any network request. If
  you decline, nothing is downloaded.
- **Pinned and verified.** Each file has a fixed size and SHA-256. Partial downloads resume
  from where they stopped; a file with the wrong checksum is discarded. The cache lives in
  `%LOCALAPPDATA%\DubStemMix\Models\htdemucs_ft\8616370e\` and is reused on later launches.
- **One job at a time.** The sidebar shows the stem being worked on, chunk progress, an
  estimate of time left and **CANCEL SPLIT**. Cancelling stops between chunks and leaves no
  half-written stems folder. Splitting while playing asks first, because the work is heavy
  and can cause audio dropouts.
- **Output and cache.** Stems are stereo 32-bit float WAVs at 44.1 kHz written to
  `%USERPROFILE%\Music\DubStemMix\Stems\<song> [<fingerprint>]\` as `drums.wav`,
  `bass.wav`, `other.wav` and `vocals.wav`, with a `stems.json` manifest written last
  (source path, file fingerprint, model id, creation time). If the manifest and all four
  files match the same song and model, the split is reused without recomputing. If the
  Music folder is protected or unwritable, the app falls back to
  `%LOCALAPPDATA%\DubStemMix\Stems`; a custom folder can be set with `stemsFolder` in
  `settings.json`.
- **New session.** When a split finishes, the current session is replaced only after the
  usual unsaved-work confirmation: drums, bass, other and vocals land on strips 1–4, the
  session takes the song's title, and the original file is kept in the project's `pool`.
- **Runs locally.** ONNX Runtime runs the networks on the DirectML GPU when available and
  falls back to the CPU; audio never leaves the machine. Only the one-time model download
  talks to the network.

## Projects

A project is a JSON document with the `.dubstem` extension. It stores:

- title, duration, BPM, loop and delay-sync;
- the stem entries (strip number and file reference);
- the original song in `pool` (the full mix that was split, when the session came from a
  split);
- effect values, strip names, KEEP flags, reverb and bus-3 models, bus sends and inserts;
- unknown keys written by newer versions, so saving from 0.2 does not destroy them.

It deliberately **does not store fader, send, mute, solo or throw positions**. The physical
console is the truth. A project opens with the documented defaults (fader 0.8) and the
player sets the levels for the room.

A file reference keeps a path relative to the project **and** an absolute path. The
relative path is tried first, so moving the project folder together with its stems keeps
the project working; the absolute path is the fallback for a project opened where the stems
still live at the old location. Missing files are reported, and the rest of the project
still opens.

Open a project from the command line:

```powershell
.\DubStemMix.exe "D:\Sets\Sunday dub.dubstem"
```

## Settings and diagnostics

| Path | Contents |
|---|---|
| `%APPDATA%\DubStemMix\settings.json` | Last project/stem/recording folders, optional `stemsFolder` and up to eight recent projects |
| `%LOCALAPPDATA%\DubStemMix\crash.log` | Startup and unhandled-exception log |
| `%USERPROFILE%\Music\DubStemMix Recordings` | Default recording folder |
| `%LOCALAPPDATA%\DubStemMix\Recordings` | Recording fallback when Music/Documents are protected or unwritable |
| `%LOCALAPPDATA%\DubStemMix\Models\htdemucs_ft\8616370e` | Downloaded separation models (four `.onnx` files; never bundled) |
| `%USERPROFILE%\Music\DubStemMix\Stems` | Default separated-stems folder (`<song> [<fingerprint>]` with four WAVs and `stems.json`) |
| `%LOCALAPPDATA%\DubStemMix\Stems` | Stems fallback when Music/Documents are protected or unwritable |

If the app does not start, read the crash log first. If the settings file is corrupt, close
the app and rename it; the next launch recreates it with defaults. Projects and recordings
are not touched.

## Build from source

```powershell
# From the folder that contains DubStemMix.sln
dotnet restore DubStemMix.sln
dotnet build DubStemMix.sln -c Debug
dotnet test tests\DubStemMix.Core.Tests\DubStemMix.Core.Tests.csproj -c Debug
dotnet run --project src\DubStemMix.App\DubStemMix.App.csproj
```

The repository pins the SDK in `global.json` (8.0.427). If the SDK is not on `PATH`, the
Makefile and `make.ps1` look for `.dotnet\dotnet.exe` in the repository and in its parent
folder. You can also set `DOTNET` explicitly:

```powershell
$env:DOTNET = 'C:\path\to\dotnet.exe'
.\make.cmd build
```

### The task surface

GNU make is optional. Every target exists in both forms:

| Task | GNU make | Without make |
|---|---|---|
| Build | `make build` | `.\make.cmd build` |
| Test | `make test` | `.\make.cmd test` |
| Run from source | `make run` | `.\make.cmd run` |
| Run published exe | `make run-exe` | `.\make.cmd run-exe` |
| Format check | `make format-check` | `.\make.cmd format-check` |
| Format | `make format` | `.\make.cmd format` |
| Full gate | `make check` | `.\make.cmd check` |
| Publish | `make publish` | `.\make.cmd publish` |
| Zip release | `make package` | `.\make.cmd package` |
| Clean | `make clean` | `.\make.cmd clean` |
| SDK info | `make info` | `.\make.cmd info` |

`make run` compiles and runs from source; use it while developing. `make run-exe` starts the
last published `artifacts/publish/<runtime>/DubStemMix.exe` in a new process and returns to
the shell, so run `make publish` first if the exe is missing or the source changed. Both can
open a project directly:

```powershell
make run-exe PROJECT="C:\Music\song.dubstem"
.\make.cmd run-exe -Project "C:\Music\song.dubstem"
```

`make package` builds a self-contained single-file `win-x64` release into
`artifacts/publish/win-x64` and writes
`artifacts/DubStemMix-<version>-win-x64.zip`. The default version is `0.2.1` in the
Makefile, `make.ps1` and `Directory.Build.props`; pass `VERSION=...` (make) or
`-Version ...` (PowerShell) to override it. The publish carries the ONNX Runtime and
DirectML native libraries next to the app (or inside the single-file bundle).

### Tests

The core suite has **86 tests** and needs no sound card, MIDI port, window or network. It
covers:

- the delay, reverb, phaser, limiter, master kills, dubplate filter and instrument kernels;
- transport fades and bridges for pause, resume, stop, restart, seek and track changes,
  seek/stop callback races, seamless loop wraps, end-of-song fade, paused master meter decay,
  gain-reduction meter reset and PANIC tail fade;
- the gain laws and snapshot publication;
- mute/solo/throw/keep and DROP/KEEP behaviour;
- MIDI profile decoding and soft takeover;
- project round-trips, relative-path resolution, missing-file handling and forward-compatible
  extra keys;
- silent master blocks while paused, so recording a stopped console still produces valid audio;
- separation windowing and overlap-add identity, chunk counts, bag row selection, decoding
  and resampling to 44.1 kHz stereo, float WAV writing, pinned model catalog metadata,
  model-store status/delete with a fake catalog, manifest reuse and model invalidation,
  cancellation cleanup and safe folder names. Real ONNX inference and network downloads are
  exercised by the app, not by the test suite.

ONNX Runtime and DirectML are x64-only, which is why `Directory.Build.props` pins
`PlatformTarget` to `x64` for the whole solution.

Run them with `make test` or `.\make.cmd test`. CI runs the same suite in Release with
warnings as errors.

### Code map

| Project | Responsibility |
|---|---|
| `src/DubStemMix.Core` | Models, DSP, audio engine, mix state and snapshots, surface controller, MIDI profile, project and file references, stem separation pipeline (`Separation`: decoder/writer, overlap-add, ONNX Runtime separator, model catalog/store, separation job). No WPF, no output device. |
| `src/DubStemMix.App` | WPF console, view models, custom controls, WASAPI/WinMM output, MIDImix service, WAV recorder, split/download flow, settings. |
| `tests/DubStemMix.Core.Tests` | xUnit tests for everything above the WPF layer, including the separation pipeline with fake separators and fake catalogs. |

The audio callback reads one immutable `MixSnapshot`; the UI mutates `MixState` and
publishes a new snapshot. The callback never allocates, locks or touches the disk. See
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) for the signal flow and the threading model.

## Troubleshooting

| Symptom | What to check |
|---|---|
| No sound, but the app says the audio device is online | Check the Windows output device and the master fader. The meters are pre-master for strips and post-master for the master pair. |
| "MIDImix not found" | Plug the controller in, wait two seconds, and check Windows sees it as `MIDI Mix`. Close other apps that may have exclusive MIDI access. |
| A fader moves the wrong strip | You are on the FX or MASTER page; the knobs change meaning, but the faders keep their strip. Press BANK LEFT to return to MIX. |
| A knob does nothing at first | Soft takeover. Turn it until it reaches the screen value; the on-screen arc shows the direction. |
| A project opens with missing stems | Keep the project and its audio folder together, or fix the paths in the `.dubstem` JSON. The app reports which files are missing. |
| The split zone says the engine is not downloaded | The first split asks before downloading; choose **Yes** to fetch the 663 MB model or **No** to keep working without it. A partial download resumes next time. |
| Model download fails or a checksum does not match | Check access to `huggingface.co` and retry; partial files resume from `%LOCALAPPDATA%\DubStemMix\Models\htdemucs_ft\8616370e`. A file with the wrong SHA-256 is discarded and fetched again. |
| Stem separation is slow | It is heavy work: four networks run one after the other, using DirectML when a compatible GPU is available and the CPU otherwise. Expect several minutes per song; only one split runs at a time. |
| A split result is missing or stale | Each song is cached under `%USERPROFILE%\Music\DubStemMix\Stems\<song> [<fingerprint>]` with `stems.json`. If the manifest or any of the four WAVs is missing, or the model changed, the song is recomputed. |
| SmartScreen blocks the exe | The build is unsigned. Use **More info → Run anyway**, or build it yourself from source. |
| The app does not start | Read `%LOCALAPPDATA%\DubStemMix\crash.log`; the startup exception is written there before the message box. |

## Contributing

Read [CONSTITUTION.md](CONSTITUTION.md) before changing the engine. In short: open an
issue for a feature, write the test first, use Conventional Commits, keep real-time code
allocation-free, and run `make check` before pushing.

The project is Windows-only on purpose. A new controller with the MIDImix geometry is a new
`ControllerProfile`; a different geometry needs a design discussion first.

## License and credit

MIT. The original DubStemMix design, DSP behaviour, console layout and project model are by
[Yoan Bernabeu](https://github.com/yoanbernabeu); this Windows port keeps the MIT license
and the original copyright notice. Third-party notices are in [NOTICE](NOTICE).

Akai and MIDImix are trademarks of their respective owners. This project is unofficial and
is not affiliated with or endorsed by Akai Professional.

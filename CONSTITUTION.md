# The DubStemMix Constitution

This document is the engineering contract for DubStemMix for Windows. It records the
decisions that keep a live instrument reliable and the workflow that keeps the codebase
healthy. When a shortcut conflicts with this document, the document wins.

The practices below are distilled from the original DubStemMix project and from the
maintainer's other repositories, notably `yoanbernabeu/grepai` and
`yoanbernabeu/SimpleRAW`: a Makefile as the task surface, tests first, conventional
commits, CI on every change, English documentation and code, version-one compatibility,
and issue-first contributions.

---

## I. The product

1. **The console is the truth.** DubStemMix is a live dub console, not a DAW. A player
   should be able to load stems and perform without opening a manual.
2. **Native, local, offline.** The Windows app is C#/.NET 8 and WPF. It does not embed a
   browser, a cloud service or a telemetry client. Audio files never leave the machine.
3. **Version 0.3 scope.** Six stem strips, two effect-return strips, the Akai MIDImix
   mapping, the built-in tape delay, plate/spring reverb, phaser, flanger, siren,
   syndrum, master kills and limiter, stereo WAV recording, `.dubstem` projects,
   stem separation with `htdemucs_ft` after an explicit, user-approved model download,
   legacy `.dubset` library playlists with auto-advance, and an audio settings window
   for output device, input device (metered only in this version) and output buffer.
4. **Explicit non-goals for 0.3.** AU/VST hosting, live input mixing or input recording,
   a batch separation queue, MIDI learn, remote control, a plugin marketplace and a
   macOS-compatible UI. Adding one requires a new version and an amendment to this
   document.
5. **Never break a show.** No modal dialog may appear because of a background meter,
   a MIDI message or a device poll. Loading or rewiring that would stop playback is a
   deliberate user action, announced before it happens.
6. **Windows 10/11 x64, standard user.** No administrator rights, no driver install,
   no runtime install for the release build. It must run from a folder.
7. **Legibility is a feature.** The console must be readable at 100 % and at 125–200 %
   scaling, with keyboard equivalents for every performance action and no state conveyed
   by colour alone.

## II. Architecture

1. **The core does not know about the screen.** `DubStemMix.Core` may decode audio with
   NAudio and run separation models through ONNX Runtime, but it never creates a WPF
   object, opens an output device or reads a setting. The app layer owns windows, dialogs,
   devices, consent for model downloads and persistence of user preferences. No model
   weights are bundled with the source or the release.
2. **One immutable snapshot crosses the audio boundary.** The UI mutates `MixState` and
   publishes a `MixSnapshot`; the audio thread only reads the snapshot. No shared mutable
   mix state, no locks on the audio thread.
3. **Real-time law.** The audio callback does not allocate, lock, perform I/O, throw, log
   or wait. Buffers and effect state are allocated when the engine starts. Anything that
   cannot meet this law runs on the UI thread.
4. **Effects live on shared buses.** Cutting a strip must not cut a delay or reverb tail.
   Bus routing is data, and feedback loops are impossible by construction.
5. **Soft takeover is mandatory.** A physical knob that does not match the screen value
   must reach it before it changes anything. The same rule applies after page changes.
6. **Faders, sends, mute, solo and throw are performance state, not project state.**
   A project stores what a player prepares (stems, names, effects, keep flags, BPM, loop,
   sync, bus models), never the positions of the physical console. A fresh launch starts
   from the documented defaults (fader 0.8, gain `position^2.5`).
7. **The MIDI profile is data.** The mix logic receives abstract events (`Knob`, `Fader`,
   `Button`), never raw CC or note numbers. A new controller with the same geometry is a
   new `ControllerProfile`, not a new branch in the mixer.
8. **Devices fail softly.** A missing MIDImix, an unplugged interface or an exclusive-mode
   audio device becomes a visible status and a log line, never an unhandled exception.
   Output uses the chosen endpoint, buffer and backend when available and falls back to
   the system default; input capture is metered only and never blocks playback.
9. **Paths survive moving a project.** A file reference stores a path relative to the
   document first and an absolute path second. Resolution tries the relative path first.
10. **Persistence is forward compatible.** Unknown JSON keys are preserved when a project
    is saved. A newer project must not lose data when opened and saved by this version.
11. **The public surface stays small.** New public types and methods need a caller and a
    test. Internal helpers stay internal.
12. **No hidden global state.** Settings live in one service, with one documented folder.
    Tests must not depend on the developer's `%APPDATA%`.
13. **Legacy libraries stay compatible.** `.dubset` files are read and written in place in
    the original "Dub Machine Mix Library 2" format (UTF-8 without BOM, LF line endings,
    `\\` and `\"` escapes); no sidecar database replaces the file.

## III. Tests

1. **Test first for behaviour.** Write a failing test for a new rule or a reported bug,
   then make it pass. Trivial UI wiring may be tested through its view model.
2. **Tests never need hardware.** No test opens a sound card, a MIDI port or a window.
   Audio is generated in memory; projects use temporary folders.
3. **Tests are deterministic and fast.** No sleeps, no real network, no current time
   where a clock can be injected. The whole core suite must finish in seconds.
4. **Every bug fix ships with a regression test.** The issue number or behaviour goes in
   the test name.
5. **A red suite blocks the merge.** There is no "known failure" list in `main`.
6. **Coverage is a guide, not a target.** The audio path, gain laws, persistence and MIDI
   decoding are expected to be effectively fully covered. Chasing a percentage is not.
7. **Test names describe behaviour**, for example
   `MasterKills_RemoveOnlyTheirBand_NotTheWholeSignal`.
8. **Version 0.3 ships with at least 105 core tests.** Adding a feature must not reduce
   that number.

## IV. Workflow

1. **Issue first for features and breaking changes.** Describe the problem, the proposed
   behaviour and the non-goals. Small fixes and documentation may go straight to a pull
   request.
2. **Conventional Commits.** `feat:`, `fix:`, `docs:`, `test:`, `refactor:`, `build:`,
   `ci:`, `perf:`, `chore:`. The subject is imperative and under 72 characters.
3. **One logical change per commit and per pull request.** Refactors and behaviour changes
   do not share a commit.
4. **`make check` before every push.** It runs the format check, the build and the tests.
   On a machine without GNU make, `.\make.cmd check` is the same gate.
5. **Warnings are errors in CI.** A warning that cannot be fixed is suppressed at the
   smallest possible scope, with a comment explaining why.
6. **CI must be green on Windows.** A change that only passes on the developer's machine
   is not done.
7. **Review for four things:** behaviour, tests, real-time safety, documentation. Style
   preferences come after those.
8. **No secrets, audio, models or installers in git.** Large media belongs in a release
   asset or stays on the user's disk.
9. **Dependencies are few and pinned.** A new package needs a reason, a license check and
   a lock-file update. Prefer the platform over a library.
10. **Builds are reproducible.** `global.json` pins the SDK, `packages.lock.json` pins
    NuGet, and CI restores with `--locked-mode`.

## V. Documentation

1. **The README quick start must work from a clean clone.** If it does not, it is a bug.
2. **The Makefile is the task interface.** Every routine task has a target, and every
   target is also available in `make.ps1`/`make.cmd` for machines without GNU make.
3. **English for code, comments, commits and repository docs.** User support may be
   offered in Spanish or any language the maintainer speaks.
4. **Document the limits.** The README says what 0.3 does not do, so nobody expects AU/VST
   plugins, live input mixing, a batch separation queue or an installer.
5. **Version and changelog are explicit.** Releases follow SemVer; `CHANGELOG.md` records
   user-visible changes, not a raw commit list.
6. **Diagnostics are documented.** The crash log, settings file and recordings folder have
   one canonical path in the README and in the app.

## VI. The console and the interface

1. **Eight strips and a master.** Six stems, two effect returns, one master section, on a
   dark console that follows the original layout.
2. **The original gain laws are not negotiable.** Fader gain is `position^2.5`; the default
   strip and master fader are 0.8; the master kills are Linkwitz-Riley 24 dB/oct at
   200 Hz and 2500 Hz with linear per-band gains.
3. **A gesture has visible feedback.** DROP, HOLD, CRASH, siren and syndrum show their
   state while held, and release cleanly if the pointer or the MIDI key disappears.
4. **No destructive action without a confirmation.** New, open, close and splitting a
   song ask before discarding unsaved work; a split that finishes after the session
   changed asks again. Clearing a strip can be undone by reloading its file. Downloading
   separation models requires explicit consent that shows size, source and license status.
5. **Keyboard parity.** Space plays, `S` stops, `R` records, `Esc` panics, `Home` rewinds,
   `Ctrl+O/S/N` open, save and create, `Ctrl+L` toggles the library drawer and `Ctrl+,`
   or `F4` opens the audio settings. New performance actions must have a key.
6. **The window is responsive down to 1060 × 620 DIPs** and starts maximized. Controls do
   not overlap or clip at the supported scales.

## VII. Releases

1. **SemVer.** `0.x` is the first-version line; a breaking project or console change needs
   a major version after 1.0.
2. **A tag builds the release.** `vX.Y.Z` runs the release workflow, which tests, publishes
   a self-contained single-file `win-x64` build, zips it and attaches a SHA-256 checksum.
3. **Smoke test before publishing.** Launch the published exe on a machine without the
   .NET runtime, load a stem, play, move a fader, record three seconds, save and reopen.
4. **License and notices travel with the binary.** `LICENSE` and `NOTICE` are part of the
   repository and the release notes.
5. **Version has one source.** `Directory.Build.props` is the development default; the git
   tag overrides it in the release workflow.
6. **A bad release is fixed forward.** Do not rewrite a published tag; publish a new patch.

## VIII. Security and privacy

1. **No telemetry.** The only network call at runtime is the explicit, user-approved
   download of the separation models from Hugging Face; it never starts silently and can
   be declined. If a future version checks for updates, it is opt-in, documented and can
   be disabled.
2. **The app only reads the files the user chooses** and writes projects, recordings,
   separated stems, downloaded models, settings and the crash log in documented folders.
3. **Do not log audio content or full file contents.** Log device names, versions and
   exception messages.
4. **Report vulnerabilities privately** to the maintainers rather than in a public issue.

## IX. Amending this document

1. A change to this constitution is a pull request with a rationale and the documentation
   it affects.
2. An exception made under pressure is written down in the code or an ADR the same day.
   An undocumented exception is a bug.
3. When in doubt, choose the behaviour that keeps a live performance safe and the codebase
   testable.

---

*Last revised: 2026-12-17 (0.3: legacy `.dubset` library playlists, audio settings window, input metering and output buffer selection).
The original DubStemMix is MIT-licensed by Yoan Bernabeu; this Windows port keeps the
license, the notices and the credit.*

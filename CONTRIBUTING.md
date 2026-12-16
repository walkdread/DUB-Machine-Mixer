# Contributing

Thanks for helping. This port exists to keep a live dub console fast and dependable on
Windows, so the rules are less about style and more about not breaking a show.

## Before you start

1. Read [CONSTITUTION.md](CONSTITUTION.md). It is short and it outranks convenience.
2. For a feature or a breaking change, open an issue first and describe the behaviour and
   the non-goals. Small fixes, tests and documentation can go straight to a pull request.
3. Check the build:

   ```powershell
   .\make.cmd check
   ```

   With GNU make, `make check` is the same gate.

## Set up

- Windows 10/11 x64.
- .NET 8 SDK (the repository pins 8.0.427 in `global.json`).
- The SDK may be on `PATH`, in `.dotnet\dotnet.exe`, or in `..\.dotnet\dotnet.exe`;
  `make.ps1` finds all three. Set `DOTNET` to override.
- An Akai MIDImix is useful for manual testing but never required for the test suite.

## The loop

```text
issue → failing test → implementation → make check → pull request → review → merge
```

- **Write the test first.** A bug fix includes a regression test named after the behaviour.
- **One logical change per commit.**
- **Conventional Commits**:

  ```text
  feat: add delay-sync tap tempo
  fix: keep the delay tail alive when a strip is cut
  test: cover relative project paths on a moved folder
  docs: explain the MIDImix bank gesture
  ```

- Keep the subject imperative and under 72 characters. Put the reason in the body.

## Real-time checklist

Before touching `AudioEngine`, a DSP kernel, a meter or the MIDI callback:

- No `new`, LINQ, boxing, string formatting, locks, `async`, file/network I/O or exceptions
  on the audio callback.
- Buffers are allocated in `Prepare`/construction, not per block.
- The callback reads one `MixSnapshot`; the UI publishes a new one.
- Effect state is reset only from the UI thread or while the engine is stopped.
- Add or update a core test. Hardware is not a test fixture.

## UI checklist

- The window must remain usable at 1060 × 620 DIPs and at 100–200 % scaling.
- Performance actions need a keyboard equivalent.
- A gesture must release when the mouse capture or the MIDI key is lost.
- Do not persist fader, send, mute, solo or throw positions in a project.
- Use the existing theme resources (`Theme`, `App.xaml`) instead of hard-coded colours.

## Pull requests

A good PR description answers:

1. What problem does this solve, and for whom?
2. What did you change, and what did you deliberately not change?
3. How did you test it (unit tests, manual steps, devices)?
4. Does it change the project format, the MIDI map or the console behaviour? If yes, is the
   constitution or documentation updated?

CI runs on `windows-latest`: locked restore, format check, Release build with warnings as
errors, and the full test suite. A red CI is not ready for review.

## Licensing

By contributing you agree that your changes are released under the MIT License in
[LICENSE](LICENSE). Keep the original copyright notice and [NOTICE](NOTICE).

# The PC converter

The converter turns Crash Twinsanity's PS2 disc (or a TT Lab project) into the files the handwritten PC port reads: the
resource package and levels, the music and voices as WAV files, and the videos as MP4. It has a window for players and a
command line for scripts and launchers. The output format is [`PC_FORMAT.md`](../../PC_FORMAT.md) (format 2,
`PcFormat.Number`); the code that makes the package is TT Lab.Pc ([core/pc-package.md](../core/pc-package.md)). This
page covers the program: the steps, the source, the output folder's bookkeeping, and the music and video conversion.

## Where in the code

| File / type | What it does |
|---|---|
| [`Program.cs`](../../TT%20Lab.Converter/Program.cs) | No arguments: the window; with arguments: the command line |
| [`CommandLine.cs`](../../TT%20Lab.Converter/CommandLine.cs), [`ParentConsole.cs`](../../TT%20Lab.Converter/ParentConsole.cs) | Arguments, progress lines, exit codes; attaching to the parent's console on Windows |
| [`SelfTest.cs`](../../TT%20Lab.Converter/SelfTest.cs) | `--self-test` |
| [`ConverterSettings.cs`](../../TT%20Lab.Converter/ConverterSettings.cs) | Its keys in the core's `Preferences`, in its own file |
| [`Converting/`](../../TT%20Lab.Converter/Converting/) | UI-free: `GameConverter`, `ConvertRequest`, `ConvertSource`, `OutputFolder`, `OutputState`, `PackageStep`, `MusicConverter`, `VideoConverter`, `GameBinary` |
| [`ViewModels/`](../../TT%20Lab.Converter/ViewModels/), [`Views/`](../../TT%20Lab.Converter/Views/), [`Services/`](../../TT%20Lab.Converter/Services/) | The window (`MainViewModel`, `MainWindow`, `LogViewModel`), dialogues, `ConverterMainThread`, `IConverter` |
| [`MusicBank.cs`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/MusicBank.cs) (TwinTech), [`WaveFiles.cs`](../../TT%20Lab.Pc/Documents/WaveFiles.cs) (TT Lab.Pc) | Reading the music banks, writing WAVs |

It references TT Lab.Core and TT Lab.Pc and is built and published like the ModManager ([README.md](README.md#how-theyre-built)),
with `TT Lab Converter` as the executable's name and twinpss shipped next to it in `tools/`.

## Running it

With no arguments `Program` starts the log (`converter_*.log`), loads `ConverterSettings` (`Input`, `Output`, what's
ticked; the file is `UserFolders.ConverterSettingsFile`: `<Data>\Converter\settings.json` on Windows,
`$XDG_CONFIG_HOME/tt-lab/converter.json` on Linux) and shows the window.

With arguments it runs in the terminal (`CommandLine`; it's a WinExe, so on Windows it first attaches to the parent's
console, `ParentConsole`):

```
tt-lab-converter --input <image|folder|project> --output <folder>
                 [--skip-assets] [--skip-music] [--skip-videos] [--keep-unpacked]
                 [--twinpss <path>] [--self-test] [--help]
```

Progress goes to standard output (`ProgressLines`: a line every 5 percent of a step), errors to standard error. Exit codes:
0 complete, 1 failed (a step failed, the conversion couldn't start, or Ctrl+C cancelled it), 2 bad arguments (an unknown
option, a missing `--input` or `--output`, or every step left out). `--help` (or `-h`) prints the usage and exits 0.

`--self-test` (exit 0 when every check passes, 1 otherwise) checks the assemblies the core and TwinTech reference,
SkiaSharp encoding a PNG, a WAV written and read back through its headers, and that twinpss is found (a version without
`--export` is a note: CI fetches the last release).

## The conversion

`GameConverter.RunAsync(ConvertRequest, IProgress<ConvertProgress>, CancellationToken)` → `ConvertResult` (a
`StepResult` per step). A `ConvertException` is what keeps a conversion from starting; an `OperationCanceledException`
means it was cancelled. The window and the command line both drive it; `Converting/` has no UI.

```mermaid
flowchart TD
    req["ConvertRequest.WithFullPaths"] --> checks["OutputFolder.WhyNotOver / WhyNot,<br/>input exists"]
    checks --> src["ConvertSource.OpenAsync<br/>(project, or disc into RetailCache)"]
    src --> keep["OutputState.WhyNotKeep<br/>(steps left out must match)"]
    keep --> prep["MemoryGate, ModIds.Remap, CreateFactory"]
    prep --> begin["OutputFolder.Begin (mark),<br/>ClearForRun (only recorded names)"]
    begin --> assets["Assets: PackageStep<br/>Resources.zip + Levels/"]
    assets --> music["Music: MusicConverter<br/>Audio/ + audio.json"]
    music --> videos["Videos: VideoConverter<br/>FMV/*.mp4 via twinpss"]
    videos --> finish["OutputFolder.Finish<br/>manifest.json, mark removed"]
```

Its first act makes the input, output and twinpss paths absolute (`ConvertRequest.WithFullPaths`): opening the source
moves the current directory, and a relative `--output .` would otherwise end up inside the project being read.

**Nothing of the output is touched until everything that can fail has passed**: the source opened, the releases of what
stays compared, the memory gate, `ModIds.Remap`, `CreateFactory`, cancelling. A run stopped before then leaves the old
output whole.

The steps (`ConvertStep`: `Source`, `Assets`, `Music`, `Videos`, `Index`, `Done`) each run and report on their own. A
step failing leaves the others' results standing and the manifest says which. A step left out keeps its files and its
result from the last run.

### The source

`ConvertSource`:

- **A project** (a folder with a `.tson`) is read through `ProjectManager.OpenToRead`, at once and with nothing of it
  written: no migration, no retail unpack, no mods asked for, no plugin consents, no link index or watcher. What would
  need any of those is a `ProjectException` saying to open it in TT Lab first. Only the PS2 version's assets are taken
  (`Project.VersionOf`), disabled packages left out like a build.
- **Anything else** is a disc read through `DiscSource`/`DiscRelease` (`ConvertSource.Check`: "PS2 PAL 1.01
  (SLES_525.68), checked" or why not; the Xbox version is refused) and unpacked into the ModManager's `RetailCache` in
  `UserFolders.ModManagerData`, so a player with both programs unpacks once. It's opened with `InstallProject.Open` and
  no mods. The cache's lock is held for the whole conversion.
- A cache this conversion made is deleted at the end, under the same lock, unless `--keep-unpacked`
  (`RetailCache.ClearHeld`): no second wait that cancelling could hang on, and whoever waits for the lock finds it gone.
  A cache another process finished meanwhile stays.
- Music and videos are read from the cache's or the project's disc folder.

### The output folder

The output's state is one record in two files (`OutputState`, `OutputFolder`):

- `manifest.json` of a conversion that ended, and
- the mark `.tt-lab-converter` (JSON, replaced whole through `.tt-lab-converter.tmp`) of one that didn't, which also says
  what was `Running`.

Both hold `Format`, `Source`, `Package` (`PackageState`: the hash of the package's index, which mod packages say they're
made over, and the source it was made of), `Steps`, `Counts`, `Languages`, `Warnings` and `Folders`: the names at the top
of the folder a conversion wrote, **the only ones a later run takes out**.

- Every write goes through `PathToWrite`, whose `Claim` puts the name into the mark before anything of it is made, and
  refuses a name that's there but unrecorded: recording it would make the next run delete someone else's folder.
- `Begin` writes the new run's mark (steps left out keep their entries; `Package`, `Counts` and `Warnings` go with the
  assets, `Languages` with the music) and deletes the manifest. `ClearForRun` takes out the recorded names of the steps
  running (`Audio` is the music's, `FMV` the videos', the rest the assets'; a link is removed as a link, never followed).
  `Finish` writes the manifest through a temporary file and removes the mark.
- Read back (`OutputState.Read`, the manifest first), a name that isn't one plain segment (`IsPlainName`), or a mark that
  doesn't read, means the record can't be trusted to delete by: the folder is refused and nothing deleted. A manifest
  without `Folders` isn't the converter's.
- Leaving out a step the mark has as `Running` is refused before anything opens, and so is leaving out a step with
  files when the source's release or the folder's format differs (`WhyNotKeep`): the folder would mix two games.
- A folder with a record, or an empty one, is one it writes; anything else is refused. So is an output inside or around
  the input, compared through every link (`WhyNotOver`, `Util/RealPaths`).
- A project with a package named like a folder of the format (`Levels`, `Mods`) is refused (`PcFormat.IsReserved`).
- JSON is indented with LF endings on every system, so two conversions compare.

### Assets

`PackageStep` makes the PC package of the source (`PcPackager.Make`, with one `CreateFactory` and `ModIds.Remap` on the
flow, and the tables of the source's executable, `GameBinary`: found through `SYSTEM.CNF`, read by `GameTables`; without
one the package has no `Tables.json` and there's a warning). The levels are written under `Levels/`, the package to
`Resources.zip` in one go (nothing of it when it can't be finished). The spool file (`.tt-lab-converter.spool`) is deleted
either way. Problems of single contents fail the step, keeping what else was made; anything that keeps the package from
being made or written fails this step alone.

### Music

`MusicConverter` reads `Crash6/*.mh` (the music bank first) through TwinTech's `MusicBank`, each bank under its name in
title case (`NameOf`: the NTSC discs have them in upper case):

- tracks are decoded one at a time (`ReadTrack`, thread-safe through `RandomAccess`) and written in parallel: mono after
  the track's header, interleaved stereo by the header's block size up to its stream value in the last block (what's
  after it is the tools' leftovers, so the track's length is exact);
- 16-bit PCM WAVs at the bank's rates, with a `smpl` chunk for an ADPCM loop (no retail track has ADPCM loop flags: the
  game loops a whole track by its request's bit);
- `Audio/audio.json` has every index; records of one offset and size share a file (the repeated "undefined" entries),
  and an entry standing for a track of the language's bank has no file (the game plays the language bank's index).

### Videos

`VideoConverter` converts `FMV/**/*.pss` to MP4s at the same paths in upper case, like the discs have them (an extract
can have them in any case, and a video has one path wherever it came from), through `twinpss --export` (twinstudio's
headless export: no window or audio device, a stream per dub in the PSS's order, `progress N` lines).

- twinpss is found by `--twinpss`, `TT_LAB_TWINPSS` or `ExternalTools` (`tools/twinpss/` next to the converter), and
  checked with `--help` under a time limit first: older versions never read their arguments and open a window. One that
  can't start (a library it's linked to missing) is reported with what it said.
- A few run at a time, a quarter of the processors and 1 to 3 (x264 takes every core it gets). Each writes to `.partial`
  and is moved into place once it exits 0 having written it; it's killed on cancel.
- A run that ends with an exit code other than 0 or 1 (1 is twinpss refusing the video, with its reason) is taken for a
  crash and tried again, 3 tries in all: encoders crash on machines that are unstable under load. twinpss checks every
  write, so a full disk is an error and no file, never a finished but broken MP4.
- What keeps twinpss from running fails this step alone, and the manifest says so.

The dubs' order is the game's language order (English, French, German, Spanish, Italian), which `PC_FORMAT.md` states.

## The window

`ViewModels/MainViewModel` and `Views/MainWindow`, in TT Lab's look: the input with Image..., Folder... and Project...,
what's under it checked in the background, the output, what's converted, Convert (with why not when it's off) and Cancel,
the step and progress, the `LogViewModel`, and how it ended, naming what's in the folder. The choices are remembered.

Closing the window while a conversion runs cancels it and keeps the window open, saying it's stopping, until the run has
cleaned up (`MainWindow.Attach`, `MainViewModel.StopToClose`, `Stopped`): returning from `Main` earlier would leave the
cache behind and twinpss running.

## What it doesn't take

- `.ttmod` files as input: a project covers modders, and the ModManager's PC port target covers players' mods
  ([core/pc-package.md](../core/pc-package.md#mods-for-the-pc-port)).
- The Xbox version: refused, the output's shape wouldn't change.

## Rules and pitfalls

- **Only delete what the record says the converter wrote.** Any new top-level name must go through `PathToWrite`.
- **Check everything before touching the output.** Add new failure points before `OutputFolder.Begin`.
- **Deterministic output**: the same input gives the same bytes. Don't add timestamps or unordered output.
- The converter never writes the input: a project is opened to read, a disc only read.

## Tests

`TT Lab.Converter.Tests`: `CommandLineTests`, `SourceTests`, `OutputFilesTests`, `OutputRecordTests`,
`PackageConversionTests`, `MusicConversionTests`, `VideoConversionTests` (with `FakeTwinpss`), `GameBinaryTests`,
`ModsFolderTests`, `WindowTests`. `TestEnvironment`, `TestApp` and `TestOutput` set them up.

## See also

- [`PC_FORMAT.md`](../../PC_FORMAT.md): the output format
- [core/pc-package.md](../core/pc-package.md): TT Lab.Pc
- [modmanager.md](modmanager.md): installing mods into a converted folder
- [core/discs-and-patching.md](../core/discs-and-patching.md): disc reading
- [README.md](README.md)

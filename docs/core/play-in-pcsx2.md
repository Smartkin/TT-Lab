# Playing a chunk in PCSX2

A chunk's scene has Play, Reload and Stop on its viewport toolbar. Play builds the chunk, boots the PS2 version in PCSX2
straight into it, and from then on saving reloads the chunk in the running game. This page explains how: the partial
build, the dev folder PCSX2 reads from, how the retail executable is patched, how TT Lab drives the game over PINE, how
reloads and reboots work, the releases and PCSX2 versions supported, the level select, and how a project with engine
sources plays its own development build.

You need this page when you change anything in `Tools/Pcsx2`, when Play misbehaves, or when a change of the build or the
game's files affects what Play has to rebuild.

## Where in the code

| File / type | What it does |
|---|---|
| [`Pcsx2Service.cs`](../../TT%20Lab.Core/Tools/Pcsx2/Pcsx2Service.cs) | Play, Reload, Stop, reload on save, booting again; the one singleton the editor talks to |
| [`Pcsx2Session.cs`](../../TT%20Lab.Core/Tools/Pcsx2/Pcsx2Session.cs) | One running PCSX2: drives the game's states to playing, reloads, watches for the game closing |
| [`RunningGame.cs`](../../TT%20Lab.Core/Tools/Pcsx2/RunningGame.cs) | The game's states (`GameState`), requests, the loaded chunks, skipping the start notices: memory reads and writes through PINE |
| [`PineClient.cs`](../../TT%20Lab.Core/Tools/Pcsx2/PineClient.cs) | PCSX2's PINE protocol over a Unix socket or a TCP port |
| [`Pcsx2Install.cs`](../../TT%20Lab.Core/Tools/Pcsx2/Pcsx2Install.cs) | Finding PCSX2 and its settings folder, writing the game settings and patches, the command line, connecting PINE |
| [`Pcsx2DevFolder.cs`](../../TT%20Lab.Core/Tools/Pcsx2/Pcsx2DevFolder.cs) | `<project>/build/pcsx2`, the folder PCSX2's host file system serves |
| [`GameExecutable.cs`](../../TT%20Lab.Core/Tools/Pcsx2/GameExecutable.cs) | Patching a retail executable to read loose files and start in a chunk, keeping its CRC |
| [`GameRelease.cs`](../../TT%20Lab.Core/Tools/Pcsx2/GameRelease.cs) | The three PS2 releases, their addresses, `Detect`; `DiscPath` |
| [`DevelopmentBuild.cs`](../../TT%20Lab.Core/Tools/Pcsx2/DevelopmentBuild.cs), [`ElfFile.cs`](../../TT%20Lab.Core/Tools/Pcsx2/ElfFile.cs) | The engine's development build, read for its symbols |
| [`LevelSelectPal.pnach`](../../TT%20Lab.Core/Tools/Pcsx2/LevelSelectPal.pnach) | The embedded level select and save-state patch for the PAL executable |
| [`CutscenePatch.cs`](../../TT%20Lab.Core/Tools/Pcsx2/CutscenePatch.cs) | The recorded cutscenes' fixes of the retail executable (see [cutscenes.md](cutscenes.md)) |
| [`LevelSelect.cs`](../../TT%20Lab.Core/Assets/Global/LevelSelect.cs) | The project's `Startup\LevelSelect.txt`, kept in step with the chunks |
| [`ViewportViewModel.GameLaunch.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.GameLaunch.cs) | The toolbar's commands (editor side) |
| [`DependencyInjection.cs`](../../TT%20Lab/DependencyInjection.cs) | `CreatePcsx2Service`: the file picker and reload-on-save wiring |
| [`Util/CommandLineArguments.cs`](../../TT%20Lab.Core/Util/CommandLineArguments.cs), [`Util/ProgramSearch.cs`](../../TT%20Lab.Core/Util/ProgramSearch.cs) | Splitting the preferences' arguments; finding programs on the path and Flatpaks |

Settings are in Preferences > Direct Game Launch: `Pcsx2Path`, `Pcsx2DiscImage`, `Pcsx2Arguments` and
`Pcsx2ReloadOnSave` (on by default), all core keys in [`Preferences.cs`](../../TT%20Lab.Core/Preferences.cs).

## A Play run

```mermaid
sequenceDiagram
    autonumber
    participant UI as Scene toolbar
    participant S as Pcsx2Service
    participant P as Project (build)
    participant F as Dev folder (build/pcsx2)
    participant X as PCSX2
    participant G as Game (via PINE)

    UI->>S: PlayAsync(chunk)
    S->>S: WhyNotPlayable, find PCSX2 and a disc image
    S->>P: [engine sources] EngineBuild (Development)
    S->>P: BuildChunks: PackChunk per chunk and its links,<br/>then PackStartupAndLanguage
    S->>F: ExtractArchive (last build's or the game's own)
    S->>F: CopyBuiltFiles, CopySoundBanks
    S->>F: WriteExecutable (patched) or WriteDevelopmentBuild
    S->>F: WriteFile Startup/LevelSelect.txt
    S->>X: WriteGameSettings, WritePatches, start<br/>-nogui -fastboot -elf exe ... -- image
    S->>G: ConnectPine (own slot, then default after 5 s)
    loop until Playing (12)
        G-->>S: state
        S->>G: Request next state (Logos→6, Title→10, Movie→11)
    end
    S->>G: zero the start timer for 0.6 s
    S->>S: WatchAsync: status every second
    Note over UI,G: Saving (settled 1 s) or Reload
    UI->>S: ReloadAsync
    S->>P: build start chunk, its links, the chunks the game has loaded
    S->>F: copy what changed
    alt a file read at boot changed
        S->>X: BootAgainAsync: stop PCSX2, launch the same way
    else other files changed
        S->>G: Request LoadStartChunk (6), then play again
    else nothing changed
        S-->>UI: "Nothing changed"
    end
```

### 1. Checks and preparation

`Pcsx2Service.WhyNotPlayable(chunk)` turns down chunks of the Xbox version, the default chunk, and (for the retail
executable only) chunk paths longer than `GameExecutable.MaxChunkPathLength` (47 characters, the room in the
executable's gap). The toolbar's Play button is disabled with that reason as its tooltip.

`PlayAsync` then finds PCSX2 (`Pcsx2Install.Find`) and a disc image (the preference's, else the project's built
`build/image/<name>.iso`). When either is missing it asks with the host's file picker (`PickFile`, which TT Lab's DI
sets) and remembers the answer in the preferences; without a picker Play gives up.

Any disc image of the PS2 version works, another release's included: the game streams its videos from the disc through
`sceCdSearchFile`, which goes past the patched loader.

### 2. The partial build

`BuildChunks(project, chunks)` builds, with one factory per version:

- the chunk and the chunks it links (`ChunkWithLinks`, which reads the links in a data scope of its own so a start chunk
  the cache has stays cached), each through `Project.PackChunk`;
- the version's default chunk, `Language` files and startup files (`Project.PackStartupAndLanguage`): the game reads
  the default chunk as it boots and skips a level's copy of a resource whose ID it already has, so global objects
  (crates, wumpa fruit) would otherwise play the last full build's versions;
- for the level select, the chunks it lists that the archive Play takes its files from lacks (`ChunksTheDiscLacks`).

The Extras menu's pictures are left to the full build: Play skips the main menu that shows them. The build cache makes
repeated Plays cheap; a chunk whose scene is open is kept while nothing it's made of was edited since it was saved (see
[building.md](building.md#the-build-cache)).

Everything that builds runs through `RunWithProjectBusyAsync`: on the task pool, one at a time (a semaphore), with the
project locked (`WorkableProject`) and failures logged like a build's. Stop, or a newer Play, cancels what Play is
preparing (`Preparing`, `BeginPreparing`/`EndPreparing`).

### 3. The dev folder

`Pcsx2DevFolder` (`<project>/build/pcsx2`) is the root of PCSX2's host file system:

| Content | From |
|---|---|
| Every file of a PS2 archive on its own, in upper case (`LEVELS/EARTH/HUB/BEACH.RM2`, the way the game asks) | `ExtractArchive(Project.Ps2ArchiveFolder())`: the last build's archive, the game's own before the first. Extracted again only when that archive changed or another is taken |
| The build's files over them | `CopyBuiltFiles(build/archives, gamesOwn)`, which gives the game paths that changed; cutscene parts the build no longer writes are removed, never the game's own files |
| The `Crash6` sound banks (`*.mh`, `*.mb`) | `CopySoundBanks`: the game streams them through the same loader, and has no music without them |
| The executable (`SLES_525.68` or `SLUS_209.09`) | `WriteExecutable` (patched retail) or `WriteDevelopmentBuild` (engine sources) |
| `STARTUP/LEVELSELECT.TXT` | The project's level select (`WriteFile`) |

Only what changed is written. A copy takes its source's write time, so a file built again with the same bytes only costs
the build. Files are written next to their place and moved in, so the game never reads half a file; on Windows, which
won't replace a file the game has open, the move is retried for 5 seconds.

### 4. The patched executable

`GameExecutable.Patch(release, retail, startChunk)` changes the retail ELF so that it plays the folder. Verified in the
PAL executable (addresses below are PAL 1.01's; `GameRelease` holds each release's):

| Change | Where | Why |
|---|---|---|
| `cdrom0:\` becomes `host0:\` | The loose-file loader's prefix (0x3069c0) | PCSX2's host file system, rooted at the executable's folder, serves every file |
| `rb batch=Crash6\Crash` loses `batch=...` | The built-in launch arguments (0x2ec400) | `Main` always parses these and never the emulator's; without `batch` no archive is used and every file is read on its own |
| The start chunk's path written into the gap after `.vutext` (0x2e6ed0) and the `lui`/`addiu` pair filling `G_StartChunk_Path` (0x178930) pointed at it | | The game starts in the chunk instead of the beach |
| A word appended | End of file | Keeps the PS2 CRC (the XOR of the file's words) at the release's patched CRC (0x77AB0001 PAL, 0x77AB0002 NTSC 1.00, 0x77AB0003 NTSC 2.00) |

The last point matters because PCSX2 names an overridden executable's game settings by its CRC alone: with the CRC fixed,
one `gamesettings/77AB0001.ini` serves every chunk. `Patch` refuses an executable whose bytes at those addresses aren't
the release's.

### 5. PCSX2's settings

`Pcsx2Install.WriteGameSettings(release)` sets only TT Lab's keys in the game settings file, leaving the rest as the user
has it (`WithKeys`):

- `[EmuCore]`: `HostFs = true`, `EnablePINE = true`, `PINESlot = 28111`, `SaveStateOnShutdown = false`, and
  `EnablePatches = true` for a release with a level select patch;
- `[UI]`: `ConfirmShutdown = false`. The game settings layer over `PCSX2.ini`, UI keys included, so closing the game's
  window ends the run without PCSX2 asking, while other games still ask.

`WritePatches(release)` writes the embedded level select patch as `patches/<CRC>.pnach`. Its lines are outside any group,
so they're always on for the patched executable.

`Pcsx2Install.Find` takes the preference's executable, else the Flatpak (`net.pcsx2.PCSX2`), else `pcsx2-qt` on the
path, else its install in Program Files on Windows. Where PCSX2 keeps its data follows its own
`EmuFolders::SetDataDirectory` (`NativeSettingsFolder`):

- portable when a `portable.ini` or `portable.txt` is next to the real executable, or `-portable` is among the
  preference's arguments (2.4.0 and later);
- in the folder `portable.txt` names (2.2.0 and later; 2.0.x keep their data next to the executable, which TT Lab takes
  when only that folder has PCSX2's `inis`), joined the way PCSX2's `Path::Combine` does (`JoinLikePcsx2`);
- an AppImage (whose own folder is inside its mount) only with `-portable`, in a `PCSX2` folder next to it;
- otherwise `Documents\PCSX2` on Windows, `$XDG_CONFIG_HOME/PCSX2` (when absolute) or `~/.config/PCSX2`;
- the Flatpak's own config folder.

`StartInfo(executable, image, arguments)` makes `-nogui -fastboot -elf <executable> <preference arguments> -- <image>`.
A null executable boots the image's own (no `-elf`): that's the ModManager's Play. The Flatpak gets the executable's
folder and the image's folder (read only) as filesystems. `Pcsx2Arguments` is one line split on spaces, quotes keeping
spaces in and backslashes kept (`CommandLineArguments.Split`).

### 6. Driving the game over PINE

`PineClient` speaks PINE (reads of 8, 32 and 64 bits, writes of 8 and 32, status) over a TCP port on Windows and a Unix
socket on Linux (`$XDG_RUNTIME_DIR/pcsx2.sock.<slot>`, `pcsx2.sock` alone for the default slot; the Flatpak's is reached
through `/proc/<pid>/root` of the sandboxed process). PCSX2 refuses memory requests until its virtual machine runs
(`PineRefusedException`).

TT Lab uses its own slot, 28111, to stay out of the way of a PCSX2 the user runs with PINE on. PCSX2 2.0.x and 2.2.0
open PINE on the default slot (28011) whatever `PINESlot` says, so once TT Lab's slot hasn't answered for 5 seconds the
session also tries the default one, and only takes it when its game carries the session's start chunk
(`Pcsx2Session.PlaysSession`: the gap after `.vutext` for a retail release, `G_StartChunk_Path` for a development
build). After 60 seconds without an answer the session fails, naming the oldest PCSX2 it supports.

The game controller (`G_GameController`) keeps a 64-bit word of states at +8 (PAL; +0 on NTSC, whose controller lacks
the first 8 bytes): the next state in bits 50-55, the current in 44-49. A requested state is applied the next frame.
`Pcsx2Session.NextOnTheWayToPlaying` follows what the main menu's New Game does:

```mermaid
stateDiagram-v2
    [*] --> Logos: boot (states 1-5)
    Logos --> LoadStartChunk: requested (6)
    LoadStartChunk --> Title: game (7, "press start")
    Title --> NewGame: requested (10)
    NewGame --> Movie: game (14, intro movie)
    Movie --> StartPlaying: requested (11), before the movie starts
    StartPlaying --> Playing: game (12)
    Playing --> LoadStartChunk: Reload requests 6
    Playing --> [*]: PCSX2 closes or the status is Shutdown
```

| State | Value | What the game does there (PAL functions) |
|---|---|---|
| `Logos` | 4 | Logos and legal screen |
| `LoadStartChunk` | 6 | `FUN_00173d10`: drops every chunk and loads `G_StartChunk_Path` with its links |
| `Title` | 7 | "Press start" over the start chunk; character slot 4 plays the title's cinematic |
| `NewGame` | 10 | The game's data made again, the player in character slot 0 |
| `StartPlaying` | 11 | The player gets control and the camera its start |
| `Playing` | 12 | |
| `Movie` | 14 | A movie; the intro only starts 0.6 s in |

Why this exact path:

- Going from the title straight to playing leaves the title cinematic (character slot 4) running, and the beach gets
  stuck after "THREE YEARS AGO...". Going through New Game replaces it.
- Polling every 20 ms near the end (`FastPoll`) gets ahead of the intro movie starting.
- Once playing, the start timer (+0x14 PAL, +0xC NTSC) is zeroed for 0.6 s (`SkipStartNotices`), so neither the level's
  title card nor the autosave notice comes up. Letting autosave look enabled could save into the user's memory card
  slots.

Booting to playing takes about 25 s.

### 7. Watching the session

Once the game plays, `WatchAsync` asks PINE for the status every second. This matters: PCSX2's shutdown waits for its
PINE server, which waits for its client's next request, so with an idle connection closing the game's window would
leave PCSX2 running windowless. A `Shutdown` status, or a connection PCSX2 closed or refuses, ends the session like
PCSX2 closing (`HasStopped`, `Exited`), and a PCSX2 still running 5 seconds later is killed. TT Lab closing leaves the
game running; only reloading stops.

## Reload

`ReloadAsync` runs when Reload is clicked, and after saving when `Pcsx2ReloadOnSave` is on (`OnSaved`, once saving has
stopped for a second, so Save All makes one reload). The reload is posted to the synchronization context the save ran
in (Avalonia's posts at the priority of the input that saved), or to `MainThread.Current` from a thread without one.

1. With engine sources, if the watcher saw them change since the build, the development build is built and copied in
   first (see [below](#engine-sources-the-development-build)).
2. The start chunk, its links and the chunks the game has loaded are built again. The loaded chunks are read from
   `G_ChunkManager`: the count in the low half of its first word, the chunk metas after it. Dropping every chunk only
   zeroes the count; the old pointers stay.
3. What changed is copied into the dev folder.
4. Then, depending on what changed:
   - **a file the game reads only at boot** (`Pcsx2DevFolder.IsReadAtBoot`: `STARTUP/`, `LANGUAGE/CODE/`,
     `LANGUAGE/AGENTLAB/`, the executable, `STARTCHUNK.TXT`; from the decomp's `GameController::Starting`, and
     `UnloadAllChunks` leaves the default chunk alone): `BootAgainAsync` prepares the folder like Play, stops the old
     PCSX2 first (`StopAsync`: on Windows PINE is a TCP port the new one needs) and launches it the same way, about
     25 s. Such files are remembered across reloads (`_changedSinceBoot`) until the game boots again;
   - **other files**: the session waits until the game is playing or at the title, requests `LoadStartChunk` (6) and
     plays again through New Game: a full reload of the chunks' files, about 12 s, with the player back at the start;
   - **nothing**: it says so.

A newer reload cancels an older one. A retail executable is rewritten when a cutscene is built for the first time (or
the last one goes), because its cutscene fixes depend on it, which boots the game again.

## Releases and PCSX2 versions

`GameRelease.Detect(discFolder)` tells the releases apart by `SYSTEM.CNF`'s `BOOT2` and `VER` and checks the
executable's CRC:

| Release | Executable | CRC | Patched CRC | Level select |
|---|---|---|---|---|
| PAL 1.01 (`Pal`) | `SLES_525.68` | 0x1510E1D1 | 0x77AB0001 | yes |
| NTSC 1.00 (`Ntsc100`) | `SLUS_209.09` | 0xB318AA3C | 0x77AB0002 | no |
| NTSC 2.00 (`Ntsc200`) | `SLUS_209.09` | 0x8CFAB4EA | 0x77AB0003 | no |

The NTSC addresses were found by matching the PAL release's functions; the code is the same.

Play needs PCSX2 2.0.0 or newer (`Pcsx2Install.OldestVersion`): 1.6.0 has no PINE and takes `host0:\...` for an absolute
path. Everything else Play relies on (the command line, game settings by the patched CRC, the `[EmuCore]` keys and
`[UI] ConfirmShutdown` through the game settings, ungrouped patches always on, `host0:\` paths) is the same from 2.0.0
to 2.8.2. 2.0.0, 2.2.0 and 2.4.0 have been checked to boot, play and reload. The Windows code paths (the install
search, `Documents\PCSX2`, PINE over TCP) have not been run on Windows yet.

## The level select

The PAL release's patch (`GameRelease.LevelSelectPatch`, the embedded `LevelSelectPal.pnach`) adds a level select above
the pause menu's options, and save and load state (R2 + L2, L2 + Triangle). It reads `Startup\LevelSelect.txt` at boot.

- Play writes the project's file (`LevelSelect.Find`: the PS2 global package's `LevelSelect` text file) into the dev
  folder, and builds the chunks it lists that the archive lacks, which only play once built.
- Chunks made in TT Lab are added at its end (`LevelSelect.AddChunk`, called from
  `AssetDataFactory.CreateChunkData`): a line `"name"<tab>""<tab>"levels\..."`, after a blank line when the last level
  is of another world. The folder after `levels\` names the patch's pages. Deleting a chunk removes its line
  (`AssetDeletion`), moving it changes it (`MoveChunk`), through the document when an editor has the file open
  (`IEditorHost.TryEdit`).
- Picking a level starts a new game in it and then puts back the start chunk it replaced, so Reload still goes back to
  the chunk Play started.

The patch file is generated outside this repository and embedded as a resource of TT Lab.Core under the logical name
`TT_Lab.Tools.Pcsx2.LevelSelectPal.pnach`; don't edit it by hand.

## Engine sources: the development build

A project with engine sources ([engine.md](engine.md)) plays its own engine instead of the patched retail executable.
The development build is built from the decomp's `tt-lab` branch with `tools/build.py --tt-lab-dev`, and its contract (version 1,
`DevelopmentBuild.SupportedContracts`) is:

- it reads its files from `host0:\` itself and starts in the chunk `STARTCHUNK.TXT` names (one ASCII line with LF), so
  nothing of it is patched;
- its CRC is always 0x77AB0100, so one game settings file serves every development build;
- its symbol table has `G_GameController`, `G_ChunkManager`, `G_StartChunk_Path` (a String: text pointer, length at +4)
  and the contract version word `g_TtLabDevVersion`;
- its own level select is built in.

`DevelopmentBuild.ReleaseOf(path)` reads the ELF (`ElfFile`: 32-bit little endian, its loaded segments, section headers
and `SHT_SYMTAB`, every offset checked) and refuses, in order: a file that isn't an ELF, a stripped one, missing symbols,
another contract version and another CRC. Its `GameRelease` is "PAL 1.01 (engine)" with the symbols' addresses,
`StartChunkString` set (`IsDevelopmentBuild`), no retail patch addresses and no level select patch; it's never in
`GameRelease.All`.

What changes in a Play run:

- Play watches the engine's sources from before the build (`EngineWatcher` of `EngineChanges.Sources | AgentLab`),
  checks the PAL disc (`EngineFolder.WhyNotPalDisc`), builds the development target
  (`EngineBuild.RunAsync(Development)`) and reads it. A failure launches nothing ("Error getting <chunk> ready for
  PCSX2: ...").
- `PrepareToBoot` writes the ELF as `SLES_525.68` and `STARTCHUNK.TXT` (`WriteDevelopmentBuild`) instead of patching,
  and always writes the project's level select.
- `WritePatches` never writes a pnach for 0x77AB0100: one found there is the user's, named in a warning and left alone,
  because the development build isn't laid out like the retail executable a retail patch writes into.
- Reload builds the development build first when the sources changed since the last build; a changed executable boots
  the game again through the release of the new symbols. What a reload put into the folder counts for booting again
  even if the chunks built after it fail. A reload whose engine build fails leaves the game playing its executable and
  keeps the change for the next reload. An AgentLab-only change reloads the chunks without building the engine.
- With reload on save on, a change of the engine's sources or AgentLab additions starts a reload once they settle.
- `WhyNotPlayable` allows chunk paths of any length: the development build reads the start chunk into a String.
- Stop also cancels a development build being built, killing its processes.

The watcher runs from Play's build on while a development build's game plays, and goes with Stop, a Play that launched
nothing and PCSX2 closing (not when the session boots again).

A project that uses an engine mod without its own sources plays on the retail engine, with a warning: the mod's engine
changes are only on Build ISO's disc.

## Rules and pitfalls

- **Never write into the user's save slots.** Keep the start notices skipped, and don't make the game think autosave is
  on.
- **`IsReadAtBoot` must list every file the game reads only as it boots.** A file missing from it is copied but the
  running game never sees it, so Reload looks broken.
- **Patching is byte-exact.** `GameExecutable.Patch` checks the expected bytes at each address. A new release needs its
  own addresses, found by matching the PAL functions.
- **Keep the patched CRC.** Game settings and patches are found by the CRC; changing the executable without balancing it
  makes PCSX2 treat it as another game.
- **PINE requests can get lost**: the game writes its states' word every frame, so `RequestAsync` writes a request
  again until the state is reached.
- **Don't keep the PINE connection idle**: see the watch loop above.
- **Builds from Play run with the project locked.** Code that runs during them must follow the build's rules
  ([building.md](building.md#rules-and-pitfalls)).
- The service is created by TT Lab's DI (`CreatePcsx2Service`), which subscribes `OnSaved` to `DocumentViewModel.Saved`
  until the service is disposed (`Disposed`). The core has no reference to documents.

## Extending it

- **Another release**: add a `GameRelease` with its addresses and CRCs to `All`; add a level select patch only if one is
  made for it.
- **A file the game reads at boot**: add its prefix to `Pcsx2DevFolder.IsReadAtBoot`.
- **A new development build contract**: add the version to `DevelopmentBuild.SupportedContracts` once TT Lab follows it,
  and any new symbol to `Symbols`.
- **Seams for tests**: `Pcsx2Service.StartSession` (a fake `IGameSession`), `EngineSettle`, `PickFile`.

## Tests

`TT Lab.Core.Tests`: `Tools/Pcsx2Tests`, `Tools/DevelopmentBuildTests`, `Tools/EnginePlayTests`,
`Tools/EngineWatcherTests`, `Tools/CutscenePatchTests`, `Build/PlayBuildTests`, `Build/PlayStartChunkTests`.
`TT Lab.Tests`: `Editor/GameLaunchTests`, `CoreWiringTests`, `Build/PlayFromAnOpenSceneTests`, `Assets/LevelSelectTests`.
Nothing runs PCSX2 in the test suites.

## See also

- [building.md](building.md): `PackChunk`, `PackStartupAndLanguage` and the cache
- [engine.md](engine.md): engine sources, builds and the watcher
- [cutscenes.md](cutscenes.md): the cutscene fixes of the executable
- [preferences-and-logging.md](preferences-and-logging.md): the Direct Game Launch preferences
- [apps/modmanager.md](../apps/modmanager.md): the ModManager's Play, which boots an image's own executable

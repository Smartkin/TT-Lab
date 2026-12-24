# The engine: sources, tools, builds and engine mods

A project can carry the game's **engine sources**: the decompilation of the PAL 1.01 executable (the
`twinsanity-reversed` repository, "the decomp"), copied into the project's `engine` folder, edited like any C++ code and
built with the PS2 toolchain into a new `SLES_525.68`. TT Lab then uses that executable:

- **Build ISO** puts the normal build on the disc;
- **Play** boots the development build in PCSX2 ([play-in-pcsx2.md](play-in-pcsx2.md#engine-sources-the-development-build));
- **Export Mod** turns the changes into an engine mod (a source patch and a binary patch) that the ModManager installs;
- **`engine/agentlab.json`** adds behaviour commands and conditions that the new engine implements, which scripts can
  then use.

This page covers the pinned tools, the project's engine folder and its setup, the builds and their diagnostics, the
AgentLab additions, source patches and engine mods. Read it before changing anything in `Tools/Engine`.

## Where in the code

| File / type | What it does |
|---|---|
| [`engine-pins.json`](../../TT%20Lab.Core/Tools/Engine/engine-pins.json), [`decomp-requirements.lock`](../../TT%20Lab.Core/Tools/Engine/decomp-requirements.lock) | The pins and the decomp's locked Python requirements, embedded in TT Lab.Core |
| [`EnginePins.cs`](../../TT%20Lab.Core/Tools/Engine/EnginePins.cs) | Reads and checks the pins (`Current`, `Parse`, `Problems`, `FindCommit`, `LockKey`) |
| [`EngineTools.cs`](../../TT%20Lab.Core/Tools/Engine/EngineTools.cs) | `EngineToolsOptions`, `EngineToolset`, resolving the tools, the pristine decomp tree, running uv |
| [`EngineProcesses.cs`](../../TT%20Lab.Core/Tools/Engine/EngineProcesses.cs) | Starting the tools' processes, reading their output, killing their trees |
| [`Components/`](../../TT%20Lab.Core/Tools/Engine/Components/) | The installer components: `decomp`, `ps2dev`, `msys2-dlls`, `uv`, `python`, `decomp-packages` |
| [`EngineInfo.cs`](../../TT%20Lab.Core/Tools/Engine/EngineInfo.cs) | `engine/engine.json`, and `RetailExecutables` (the PAL executable's size and hashes) |
| [`EngineFolder.cs`](../../TT%20Lab.Core/Tools/Engine/EngineFolder.cs) | A project's engine folder: paths, state, `WhyNotAddable`, `WhyNotPalDisc` |
| [`EngineSetup.cs`](../../TT%20Lab.Core/Tools/Engine/EngineSetup.cs) | Add Engine Sources: copy, split, finish, remove |
| [`EngineEnvironment.cs`](../../TT%20Lab.Core/Tools/Engine/EngineEnvironment.cs), [`EngineStamps.cs`](../../TT%20Lab.Core/Tools/Engine/EngineStamps.cs) | The tools' environment variables; when the split and configure have to run again |
| [`EngineBuild.cs`](../../TT%20Lab.Core/Tools/Engine/EngineBuild.cs), [`EngineOutput.cs`](../../TT%20Lab.Core/Tools/Engine/EngineOutput.cs) | Building, and turning the compiler's, linker's, ninja's and Python's output into diagnostics |
| [`EngineExecutable.cs`](../../TT%20Lab.Core/Tools/Engine/EngineExecutable.cs) | What Build ISO puts in place of the disc's executable |
| [`EngineAgentLab.cs`](../../TT%20Lab.Core/Tools/Engine/EngineAgentLab.cs), [`Project/ProjectAgentLab.cs`](../../TT%20Lab.Core/Project/ProjectAgentLab.cs) | `engine/agentlab.json`: reading, merging into the game's definitions, the project's definitions |
| [`EngineWatcher.cs`](../../TT%20Lab.Core/Tools/Engine/EngineWatcher.cs) | Watches the sources for Play and the AgentLab additions |
| [`Patches/`](../../TT%20Lab.Core/Tools/Engine/Patches/) | `SourcePatch`, `IgnoreRules`, `LineDiff` |
| [`Mods/`](../../TT%20Lab.Core/Tools/Engine/Mods/) | `EngineExport` (export), `EngineInstall` (install), `EngineMods` (the project's chosen engine mod) |
| Editor: [`Tools/Engine/EngineCommands.cs`](../../TT%20Lab/Tools/Engine/EngineCommands.cs), [`CodeEditorLauncher.cs`](../../TT%20Lab/Tools/Engine/CodeEditorLauncher.cs) | The Project and Build menu entries; opening the code editor |
| [`scripts/update_pins.py`](../../scripts/update_pins.py), [`scripts/fetch_tools.py`](../../scripts/fetch_tools.py) | Updating the pins (development only); fetching the decomp tree for a published build |
| [`TestSupport/FakeEngine.cs`](../../TestSupport/FakeEngine.cs) | A whole fake engine environment for tests |

## The lifecycle

```mermaid
stateDiagram-v2
    [*] --> NoSources
    NoSources --> Splitting: Add Engine Sources<br/>(pristine tree copied, engine.json Splitting)
    Splitting --> Complete: FinishAsync<br/>(retail executable, split.py, editor files, stamps)
    Splitting --> Splitting: failed or cancelled<br/>(Finish Adding... runs it again)
    Splitting --> NoSources: Remove Engine Sources
    Complete --> Complete: EngineBuild (Normal / Development)
    Complete --> [*]: Export Mod (source patch + binary patch)
```

## Engine tools

### The pins

Everything an engine build needs is pinned, embedded in TT Lab.Core (logical names
`TT_Lab.Tools.Engine.engine-pins.json` and `TT_Lab.Tools.Engine.decomp-requirements.lock`) and also read by
`scripts/fetch_tools.py` and `scripts/update_pins.py`:

- the decomp's **commit** (`update_pins.py` pins the clone's `tt-lab` branch unless told another), with its tree hash,
  file count and bytes, and its development build **contract version** (1); `KnownCommits` keeps earlier pins, newest first;
- **ps2dev** v2.0.0 (the toolchain) and **uv** 0.13.1, each as both systems' archives by size and SHA-256;
- an exact **Python** version;
- the **lock** of that commit's `requirements.txt` (`uv pip compile --universal --generate-hashes`: splat64, spimdisasm,
  rabbitizer, ninja and their dependencies), with the SHA-256 of its LF text and of the requirements it was made from.

`EnginePins.Problems` refuses pins that aren't exact: a 40-hex commit, 64-hex hashes, both systems' archives, never a
rolling release, an exact Python. The lock is read with LF line endings, so a checkout with CRLF gives the same
SHA-256.

`scripts/update_pins.py` (development only) updates them: `--ps2dev <tag>`, `--uv <version>`, `--python <version>`,
`--decomp <clone> [--commit <rev>]`, `--uv-exe`. It runs the pinned uv (downloaded and checked when the one on the PATH
isn't that version), because the Pythons a uv lists and the locks it writes depend on its version, and TT Lab installs
with the pinned one.

### Options and resolution

`EngineToolsOptions` says where everything is. It's read anew on every access of `EngineTools.Options` (with `Use`, an
`AsyncLocal` seam, for tests), from the environment over the preferences (`FromEnvironment`):

| Option | Source |
|---|---|
| `UserRoot`, `ExecutableRoot` | `UserFolders.Tools`, and the `tools` folder next to TT Lab |
| `OwnToolchain`, `OwnPython` | Preferences > Engine: `EngineToolchainPath`, `EnginePythonPath` |
| `DecompClone`, `DecompCommit` | `TT_LAB_DECOMP` over `DecompClonePath`; `TT_LAB_DECOMP_COMMIT` |
| `Pins` | `EnginePins.Current` |

The layout, in both roots: `ps2dev/<tag>` (`PS2DEV`), `uv/<version>`, `python` (uv's installs), `cache/uv`,
`venvs/<the lock's SHA-256, 12 digits>`, `msys2-dlls`, `decomp/<commit>`.

`EngineTools.ResolveAsync` → `EngineToolsResolution`: an `EngineToolset` (`Ps2Dev`, `Ps2Sdk`, `Python`, `VenvBin`,
`Uv`, `OwnToolchain`, `OwnPython`) or the problems naming what installs each, plus warnings. It runs `g++ --version`
once per compiler file and write time (a GCC other than 15 is a warning; one that doesn't run is a problem, naming
MSYS2's DLLs on Windows), and checks the user's own Python for 3.10+ and the four imports.

`EngineTools.PristineTreeAsync(commit, treeHash, ct)` finds the decomp's tree: next to the executable (shipped by CI),
then in the user's root, else fetched there from the clone (`git archive`) or GitHub's codeload archive (3 tries, at
most 256 MB), extracted safely and checked by its tree hash before it takes the folder's place, under the root's install
lock. A tree has no marker: its tree hash (`TreeSha256`, sha256sum's lines sorted by path in UTF-8 bytes, the same as
`fetch_tools.py`) is its check. `SourcesCommit()` is the pin, or `TT_LAB_DECOMP_COMMIT` (logged).

`EngineTools.Uv(options, installsPython, args)` runs uv inside the tools root with `UV_NO_CONFIG`, `UV_CACHE_DIR`,
`UV_PYTHON_INSTALL_DIR`, `UV_PYTHON_PREFERENCE=only-managed` and `UV_PYTHON_DOWNLOADS=manual` (but for `python
install`). The user's `UV_` variables are taken out (they would decide what's installed where), all but `UV_NATIVE_TLS`
and `UV_HTTP_TIMEOUT`, and so are `PYTHONPATH`, `PYTHONHOME`, `PYTHONSTARTUP`, `VIRTUAL_ENV` and `CONDA_PREFIX`.

### Processes

`EngineProcesses.Start(EngineCommand, onLine)` → `IEngineProcess` (`WaitForExitAsync` kills the whole tree on cancel,
`Kill`); `RunAsync` collects the lines. Output and errors are read as UTF-8 a line at a time and standard input is
closed. A program that won't start is an `EngineProcessException`. `Use` (an `AsyncLocal`) is the seam `FakeEngine`
starts its fakes through; `StartSystem` always starts a real process.

### Components

Registered after twinstudio's in `ToolComponents` and installed through the installer
([discs-and-patching.md](discs-and-patching.md#installing-the-tools)). Each reads the options whenever it's asked, so
tests' fake engine applies to the registered ones too.

| ID | Component | What it does |
|---|---|---|
| `decomp` | `DecompSourcesComponent` | The pristine tree of the pinned commit; Overridden by a clone |
| `ps2dev` | `ToolchainComponent` | A `PinnedArchiveComponent` of the toolchain, top folder stripped, links kept, g++ checked; Overridden by your own, Outdated when another pin's folder is there |
| `msys2-dlls` | `Msys2DllsComponent` | Windows only: the tree's `toolchain_dlls.py` and `local_config.py` run with `PS2DEV`, once per toolchain; offered unticked for your own toolchain |
| `uv` | `UvComponent` | The pinned uv; "Not needed" with your own Python |
| `python` | `PythonComponent` | `uv python install <version> --no-bin` (`--no-registry` on Windows): nothing put on the PATH or registered |
| `decomp-packages` | `DecompPackagesComponent` | The venv: `uv venv --no-project`, the lock written into it, `uv pip sync --require-hashes`, the marker last; a failure deletes the venv |

## Engine sources

### `engine/engine.json`

`EngineInfo` is TT Lab's own file in the engine folder (`IgnoreRules` always leaves it out of patches):

| Field | Meaning |
|---|---|
| `Format` | 1 |
| `Repository`, `BaseCommit`, `BaseTreeSha256` | The decomp commit the sources are of (a newer TT Lab never changes it), and its tree hash |
| `ContractVersion` | The development build contract (the pin's, else `g_TtLabDevVersion` in the tree's `src/main.cpp`) |
| `Release` | A release ID (`ps2-pal-1.01`) |
| `RetailExecutable` | Name, size, SHA-1 and SHA-256 of the executable the split is made of |
| `BasedOn` | The engine mod the folder was made from, if any |
| `AddedWith` | The TT Lab version that added it |
| `Setup` | `Splitting` or `Complete` |

It's read strictly through `StrictJson` (a newer format, an unknown key or an unknown `Setup` are refused) and written
indented with LF through a temporary file, so the same info is always the same bytes.

`RetailExecutables.Pal` is the PAL 1.01 executable: `SLES_525.68`, 2,152,836 bytes, with its SHA-1 and SHA-256.
`WhyNotPal(path)` checks a file against it; `Use` is a seam for `FakeEngine`'s made-up executable.

### `EngineFolder`

| Member | Meaning |
|---|---|
| `Root`, `DiscFolder` | `<project>/engine`, and the project's PS2 disc folder |
| `InfoPath`, `StateFolder` (`build/tt-lab`), `RetailExecutablePath`, `AgentLabPath`, `RequirementsPath`, `DiscExecutable` | Paths |
| `ExecutablePath(target)` | `build/SLES_525.68.elf` or `build/tt-lab-dev/SLES_525.68.elf` |
| `Of(project)`, `OfProject(project)` | The folder; `OfProject` is null without one and for a composed project (an install's) |
| `ReadInfo`, `TryReadInfo`, `IsComplete`, `UnreadableInfo`, `IsUnfinished` | State |
| `WhyNotAddable(project)` | Refuses a project that has engine sources or an unfinished setup |
| `WhyNotPalDisc(project)` | Refuses a project without a PS2 disc, of a disc of no known release, of another release, or whose `SLES_525.68` isn't the retail one |
| `RestoreRetailExecutable()` | Copies the disc's executable in again when `engine/SLES_525.68` is gone or changed |

An `engine.json` that's there but doesn't read is not an unfinished setup: Add says why, Open opens the folder, and
Remove is never offered (it would delete what the user can still repair).

### Adding engine sources

`EngineSetup.AddAsync(project, progress, ct)`:

1. Refused with `WhyNotAddable`'s reason. A project depending on an engine mod gets that mod's sources
   (`AddFromModAsync`, see [Engine mods](#engine-mods)).
2. The tools are resolved first (`EngineToolsMissingException` with their problems, nothing written).
3. The commit's pristine tree is copied file by file into `engine.tt-lab-adding` next to the project's `engine` folder
   and moved into place (nothing is left of a failed or cancelled copy), and `engine.json` is written as `Splitting`.
4. `FinishAsync`: the disc's executable copied in anew and checked; the folder's tools resolved
   (`EngineEnvironment.ResolveAsync`); `tools/split.py` run (`<python> -X utf8 tools/split.py`, its lines at Debug; on
   failure the last 20 lines as Error entries and an `EngineSetupException` with the exit code); the editor files;
   both stamps; `engine.json` `Complete` last.

A failure or cancel leaves `Splitting`; Finish runs again from the executable on, Remove deletes the folder.
`WriteEditorFiles` writes `.vscode/extensions.json` (clangd recommended, ms-vscode.cpptools unwanted) and
`.vscode/settings.json` (LF line endings, C/C++ IntelliSense off) only when they're missing.

### The environment

`EngineEnvironment.For(toolset, windows)` is set over TT Lab's environment: `PYTHONPATH`, `PYTHONHOME`,
`PYTHONSTARTUP`, `VIRTUAL_ENV`, `CONDA_PREFIX`, `PS2DEV`, `PS2SDK`, `PLATFORM`, `TWINSANITY_ISO` and `PCSX2` taken out;
then `PS2DEV`, `PS2SDK`, `PLATFORM=ps2`, the venv's bin first on `PATH` (so `build.py` takes its ninja) and
`VIRTUAL_ENV`, `PYTHONUTF8`, `PYTHONIOENCODING`, `PYTHONDONTWRITEBYTECODE`, `PYTHONNOUSERSITE`, `LC_ALL=C` (GCC's plain
quotes, which the parser reads) and `NINJA_STATUS "[%f/%t] "` (the progress the build reports).

`EngineEnvironment.Python(toolset, folder, args)` runs `<python> -X utf8 <args>` in the folder (not `-I`: `build.py`
imports `toolchain_dlls` from its own folder). `ResolveAsync(folder, ct)` also makes a venv of the folder's own
`requirements.txt` when its SHA-256 isn't the lock's (`venvs/requirements-<12 hex>` in the user's root, unlocked, under
the root's install lock; never with your own Python).

### Stamps

`EngineStamps` (`engine/build/tt-lab/state.json`) decide when the split and `configure.py` have to run again:

- `SplitStamp`: `SLES_525.68`, `symbol_addrs.txt`, `splat.yaml`, `tools/split.py`, `make_splat.py`, `fix_asm.py`, and
  splat's version (the venv's `splat64-*.dist-info` folder, or the Python's path);
- `ConfigureStamp`: the sources `configure.py` lists, `configure.py`, `tools/local_config.py`,
  `tools/toolchain_dlls.py`, `build.ninja` as configure left it, `PS2DEV`, `PS2SDK`, the Python and the folder's path.

A file that doesn't read counts as no stamp. Each stamp is written only once its step succeeded.

### Menus and the code editor

`EngineCommands` (group Engine):

| Entry | Order | Notes |
|---|---|---|
| Project > Add Engine Sources... | 180 | "Finish Adding Engine Sources..." after an unfinished setup; disabled with `WhyNotAddable`'s reason; checks the tools first and offers Tools > Install the tools, then asks what will be copied and split; runs with the project manager's progress dialogue and Cancel |
| Project > Open Engine Sources | 190 | Opens the folder in the code editor |
| Project > Remove Engine Sources... | 200 | Only for an unfinished setup, asked first |
| Build > Cancel Engine Build | 300 | Offered while a build runs (`EngineBuild.CancelAll`) |

Questions go through `ChoiceDialogue`; `Ask` and `InstallTools` are seams for tests.

`CodeEditorLauncher` opens the code editor: presets VS Code (`code {folder}`, `code {folder} --goto
{file}:{line}:{column}`), VSCodium, CLion and Kate (`--line {line} --column {column} {file}`), or Custom
(`UiPreferences.CodeEditorFolderCommand`/`CodeEditorFileCommand`). A command line is split first
(`CommandLineArguments`), then `{folder}`, `{file}`, `{line}` and `{column}` are put into each argument, so paths with
spaces stay one argument. Presets' programs are found where they install themselves (Windows' Programs folders and
`.cmd` shims run through `cmd.exe /d /s /c` with the C runtime's quoting escaped twice; on Linux the PATH, the Snap or
the Flatpak). When nothing is found it warns, naming Preferences > Engine.

## Engine builds

`EngineBuild.RunAsync(folder, EngineTarget.Normal | Development, ct, progress)` → `EngineBuildResult(Succeeded,
ExecutablePath, Sha256, Errors, Warnings, Took, Cancelled)`.

It **never throws for what the user can fix**: missing tools, an unfinished setup and a cancel are all results that it
logs, so Build ISO and Play only look at `Succeeded`.

1. Refuses a setup that isn't `Complete`, and missing tools (each problem logged).
2. Takes the folder's lock (`build/tt-lab/build.lock` through `FileLock`: a second build waits and says so).
3. Copies the retail executable in again when it's gone or changed.
4. Runs the split again when its stamp changed or `asm/` is gone, and `configure.py` when its stamp changed.
5. Runs `<python> -X utf8 tools/build.py [--tt-lab-dev] -k 0 -j<N>`, where N is
   `min(processors, BuildMemoryBudget / 400 MB)`, at least 1 (`Jobs`). Every line goes to the session log at Debug;
   `[n/t]` lines become progress.
6. Reports diagnostics as log entries and a summary ("Built the engine (development build) in 11 s", "The engine didn't
   build: 3 errors, 1 warning").

`IsRunning`, `RunningChanged` and `CancelAll` (every running build's processes killed with their trees, a `Cancelled`
result) are what the Build menu's Cancel Engine Build uses.

### Diagnostics

`EngineOutput` (pure functions) parses the output:

- `Parse(lines)` → `EngineDiagnostic`s (`Kind` Error/Warning/Note, `Source` Compiler/Linker/Ninja/Python, message,
  file, line, column, `Notes`, `Object`):
  - GCC's `<file>:<line>[:<col>]: fatal error|error|warning|note` (Windows drive letters too), with "In file included
    from"/"from" chains and "In function"/"In instantiation of"/"At global scope"/"required from" lines kept as notes
    of the next diagnostic;
  - the linker's places the way bfd prints them (`[<object>:][<source>:]<line>` or `(<section>+<offset>)`) in the
    function `ld` named on the line before (``in function `f()':``), which applies to the next references of that
    function too;
  - ninja's `FAILED:`, `ninja: build stopped:` and `ninja: error:`, counted only when no compiler, linker or Python line
    says why;
  - a Python traceback's last line, located in its innermost frame, and `SystemExit` messages.
- `TryReadProgress` reads `[n/t]` lines; `LastWords` the last line that says something.

The decomp compiles without debug information, so an undefined reference only names the object and section
(``(.text._Z1fv+0x0): undefined reference to `g()'``). `EngineBuild.Report` locates such a diagnostic at the engine
folder's source file the object's path less `.o` ends with (`SourceOf`: `build/src/game/e.cpp.o` and
`build/tt-lab-dev/src/game/e.cpp.o` are `src/game/e.cpp`).

Each diagnostic is logged once as an entry located by its absolute path and shown relative to the project
(`engine/src/game/foo.cpp:12:5: error: ...`): errors Error, warnings Warning, notes Info. The Log panel shows these as
links that open the file in the code editor at the line and column ([preferences-and-logging.md](preferences-and-logging.md#source-links)).

## Build ISO with the engine

`EngineExecutable.ForAsync(project, ct)` returns the files to put in place of the disc's (a path on the disc to a file):

- **without engine sources**: the engine mod the project's mods choose, its patch applied to the disc's executable
  (`OfEngineMod`, written to `build/engine/SLES_525.68`), or nothing without an engine mod;
- **with engine sources**: the PAL disc checked first (`WhyNotPalDisc`, before anything is built), the normal target
  built (ninja does nothing when nothing changed), and its ELF as `SLES_525.68`. The disc folder keeps the retail one.

A build that fails or is cancelled is an `EngineSetupException` ("The engine didn't build, no image is made: its errors
are in the Log"), which `RunBuild` logs like any build failure. An output that isn't an ELF is refused naming it.

`HeapWarning`: the game's heap starts where the executable ends (`_end`, else the last loaded segment's end, `EndOf`), so
an executable ending past the retail one's 0x3DB200 (`RetailEnd`) is warned about with how much smaller the heap gets.

`Project.PackAssetsPS2` builds the engine first, so compile errors stop the build before the chunks and the packing.
`CreatePs2ArchivesAndIso` (Build Only PS2 ISO) checks the disc folder and the built files before the engine's build. An
engine that doesn't build makes no image and leaves the staging folder alone. `EngineExecutable.For` runs `ForAsync` on
the thread pool for the build's thread.

## Engine definitions (AgentLab additions)

`engine/agentlab.json` has `AgentLabDefsPS2.json`'s format (see [twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md))
with only the additions; line comments are allowed. `EngineAgentLab.Parse`/`Load` read it with Newtonsoft's line info
into `EngineAgentLabAdditions`: commands (`Name`, `Arguments`, `ArgumentNames`, `ArgumentFields`, `ArgumentReferences`,
`Unread`, `Description`) and conditions (`Name`, `Parameter`, `ParameterReference`, `Description`) by index, the text's
SHA-256, and every problem located (`EngineAgentLabProblem(Message, Line, Column, Source)`). Keys of the game's
definitions that only make sense there (`CommandSizes`, `DeletedCommands`, `OldNames`, `OldFields`, `Deleted`) are
refused with why.

`EngineAgentLab.Merge(game, additions)` checks them against the game's PS2 definitions:

- a command's index is one of the size table's (0-1023) whose size is 0 and whose entry is none or a deleted one
  ("Index 645 is CreateNodeController's"); a condition's index is a halfword, free the same way; a deleted entry
  replaced loses its names;
- names are ASCII identifiers, not words of the language (`AgentLabLexer.IsReservedKeyword`), not any game name or old
  name of either kind, and not repeated in the file;
- argument types are `single`, `float`, `int32`, `hex`, `tfloat`, `tint`, `tangle` (case ignored); argument names no
  more than the arguments and none twice; unread indexes in range;
- packed fields only on `int32` or `hex` words, `bool`/`int`/`sint`, from bit 0 up, covering all 32 bits;
- references (a whole word's `ArgumentReferences` on an int word that isn't packed or unread, a field's `Reference` on a
  read int field, a condition's `ParameterReference` only with a `Parameter`) whose kind, values and `Spawns` the
  definitions accept, and whose `CountedBy` and `Hanging` name an int parameter or field the command reads.

The merged definitions are the game's tables with the entries replaced (sizes `0xC + 4` per argument). `Register`
gives them a name through the definitions writer and `AgentLabDefinitionFiles.Register`. `Merge` can take several files
in turn, problems named after their file.

`ProjectAgentLab` (`Project.AgentLab`, one per project):

- `DefinitionsFor(platform)` is the Xbox version's game definitions (Xbox projects never merge) or the PS2 version's with
  the additions merged and registered. The additions are `engine/agentlab.json`, or, without engine sources (and always
  for a composed project), the chosen engine mod's, its problems told under the mod's name. With no file or with
  problems, the game's own are used, and the problems are logged as Error entries located in the file
  (`engine/agentlab.json:3:12: error: ...`) whenever a new text of it is read.
- It re-reads by the file's stamp whenever asked and through an `EngineWatcher` of the additions alone, raising
  `DefinitionsChanged`. The watcher goes with the project.
- `DefinitionsHash(platform)` is `EngineAgentLab.KeyOf` of them (empty for the game's own).

Where they're used:

- `Project.GetActionDefinitionsFile(asset)` is the project's `DefinitionsFor` of the asset's version: the only way
  editors and builds get the commands.
- `CreateFactory(PS2)` gives `PS2ItemFactory.ActionDefinitions`, which `ForChunk` passes on.
- A PS2 chunk's cache entry keeps `agentlab:PS2`, the `BuildKey` of the definitions it compiled with (without
  descriptions, old names and old fields). So a changed description rebuilds nothing, while a changed name, type, field
  or reference rebuilds the PS2 chunks and no Xbox chunk.
- The code editor follows `DefinitionsChanged`: `CodeEditorViewModel.ActionDefinitionsFile`, the live check, completion
  and hover all take the new definitions.

## Source patches

An engine mod carries its sources as a patch against the pristine tree of its base commit.

`SourcePatch.Create(pristineRoot, engineRoot, IgnoreRules)` is git's unified diff of text files:

- every file either side but the ignored ones (an ignored folder isn't walked, a link to a folder isn't followed);
  files of the same bytes are skipped unread; CRLF reads as LF, so a file differing only in that isn't in the patch;
- a changed file with a NUL in its first 8000 bytes, or that isn't UTF-8, is refused naming it
  (`SourcePatchException.Path`); a changed file's name must be plain ASCII without quotes or backslashes;
- files in ordinal path order, each `diff --git a/p b/p`, `new file mode 100644` or `deleted file mode 100644`, `--- `
  and `+++ ` lines, hunks of 3 lines of context (changes whose contexts touch share a hunk), `\ No newline at end of
  file` where needed. It's git's own text, and the same folders always give the same patch.

`SourcePatch.Apply(patch, root, ignore)` parses strictly (names agreeing, only `100644` modes and index lines, hunk
lengths as their headers say, relative paths without `.` or `..` that aren't ignored: `engine.json` and `.git` always)
and changes nothing unless every file applies: new files are written next to their targets (`.tt-lab-patch`) and moved
in with what was there moved aside (`.tt-lab-patch-old`), a failure putting everything back. Nothing goes through a
folder that's a link; folders left empty go (never the root). Every system refuses names Windows would read as another
place or name (`:`, `*?<>|`, a trailing dot or space, `git~1`), so a patch is portable. `Summary(patch)` lists each
file's change with its added and removed lines.

`LineDiff` is Myers' O(ND) difference in linear space, the way diff-match-patch's bisect does it, with common heads and
tails taken off first. `IgnoreRules` is a `.gitignore` at the folder's root (`Parse`, `Of(folder)`, `Default`) with the
full pattern syntax (negation, anchoring, folder-only patterns, `*`, `?`, `[...]`, `**`, escapes, the last match
deciding, nothing coming back out of an ignored folder), compared with case (the decomp's names are lowercase), with
`engine.json` and `.git` ignored in any case.

## Engine mods

- **Export** (`EngineExport`, `ModProviders.EngineChanges`):
  - `WhyNotExportable(project)` refuses, before "Ready to export", what a source patch can't have (binary or non-UTF-8
    files, `SourcePatch.WhyNotText`), comparing against the pristine tree at hand.
  - `CreateAsync(project, staging, progress, ct)` makes the source patch against the pristine tree first, then builds the
    normal target, makes the binary patch against the project's retail executable (checked to give the ELF back), copies
    `agentlab.json`, and returns the manifest's `Engine` section. A project with no changes of its own (only
    `BasedOn`'s, or sources made only to use Play) exports no engine changes and builds nothing.
- **Install** (`EngineInstall`): `Verify(modName, engine, openFile)` checks the mod's files against its section;
  `BuildExecutable(modName, engine, patch, playerExecutable)` checks the player's PAL executable by SHA-1 and applies the
  patch ([discs-and-patching.md](discs-and-patching.md#binary-patches-ttlxpat1)).
- **In a project** (`EngineMods`): `ChoiceOf(project)` is the engine chain of the project's loaded mods, `ModOf(project)`
  the chosen engine mod. Add Engine Sources on a project depending on one makes its sources
  (`EngineSetup.AddFromModAsync`: the pristine tree of its commit, its source patch applied, `BasedOn` naming the mod),
  `ProjectAgentLab` takes the mod's `agentlab.json` without engine sources, Build ISO gets the mod's executable
  (`build/engine/SLES_525.68`) and Play warns that it runs the game's engine.

## The watcher

`EngineWatcher(path, EngineChanges.Sources | AgentLab, settle)` watches what the development build and the AgentLab
definitions read:

- `engine/src` and `engine/include` with everything in them, except editors' swap, backup and temporary files;
- `agentlab.json`, the split's and configure's inputs at the folder's root (`symbol_addrs.txt`, `splat.yaml`,
  `configure.py`, `requirements.txt`) and in `tools/`, and the link's inputs (`retired.txt`, `fragments.txt`,
  `ps2sdk.txt`, `tools/make_ld.py`, `tools/ps2_crc.py`);
- never `build/` or `asm/`, where the split and builds write tens of thousands of files;
- the project's folder without subfolders, for the engine folder being made (Add Engine Sources moves it into place),
  taken away or renamed, which counts as both kinds of change.

It reports once the changes stop for the settle time (1 s, `DefaultSettle`), on the thread pool. `ChangeOf(path)` is the
rule; a watcher of the AgentLab additions alone watches only the folder's root.

## Rules and pitfalls

- **Everything is pinned and checked**: archives by size and SHA-256, the tree by its tree hash, the Python exactly, the
  venv from a hashed lock. Don't add a tool by "latest".
- **Isolate the tools from the user's environment**: uv's and Python's variables are taken out on purpose, otherwise the
  user's configuration decides what's installed and run.
- **`EngineBuild.RunAsync` returns, it doesn't throw**, for anything the user can fix. Callers check `Succeeded`.
- **Engine definitions change chunk builds**: anything that changes how scripts compile must go into `BuildKey`, and
  anything that doesn't (descriptions) must stay out, or the cache rebuilds too much or too little.
- **Source patches must stay byte-stable and portable.** Two exports of the same folders give the same patch.
- **`engine.json` is TT Lab's**, never part of an engine change.

## Extending it

- **Moving to a new decomp commit**: run `scripts/update_pins.py --decomp <clone> --commit <rev>` (and the other options
  as needed). If the development build contract changes, follow it in `DevelopmentBuild` first.
- **A new diagnostic format**: add it to `EngineOutput.Parse`, with a test of real output in `EngineBuildTests`.
- **A new watched input**: add it to `EngineWatcher`'s rules and, if it affects the split or configure, to
  `EngineStamps`.

## Tests

`TT Lab.Core.Tests/Tools`: `EngineToolsTests`, `EngineProcessesTests` (real processes), `EngineToolsOnlineTests` (only
with `TT_LAB_ONLINE_TESTS=1`), `EngineFolderTests`, `EngineBuildTests` (the parser on made-up GCC 15 and ld output),
`EngineAgentLabTests`, `EngineModTests`, `EnginePlayTests`, `EngineWatcherTests`, `SourcePatchTests` (and `git apply`
when git is there; the line diff checked minimal against an LCS on random pairs), `IgnoreRulesTests` (in the same file).
`TT Lab.Core.Tests/Build`: `EngineDefinitionsBuildTests`, `EngineImageTests`. `TT Lab.Tests`: `Tools/EngineEditorTests`,
`Editor/EngineCodeEditorTests`, `Editor/LogLinkTests`. `scripts/tests`: `test_fetch_tools.py`, `test_update_pins.py`.

`TestSupport/FakeEngine` is a temporary tools root under `EngineTools.Use` and `EngineProcesses.Use`: a made-up pristine
tree with pins pointing at it, ps2dev and uv archives served by `FakeHttp`, a PAL-CRC `SLES_525.68`, and scripted
handlers for every command (uv, git archive, g++ --version, split.py, configure.py, build.py writing a test ELF), plus
`MakeClone`, `MakeOwnPython`, `MakeOwnToolchain`, `MakeDisc`, `InstallAllAsync` and `AgentLabAdditions`.

## See also

- [play-in-pcsx2.md](play-in-pcsx2.md#engine-sources-the-development-build): the development build in Play
- [building.md](building.md): where the engine's executable goes on the image
- [mods.md](mods.md#the-engine-chain): the engine chain of installs
- [discs-and-patching.md](discs-and-patching.md): the installer and binary patches
- [twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md): the definitions' format

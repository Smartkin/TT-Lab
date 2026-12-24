# Building the game

This page covers how a project becomes the game's files and a disc image: the build pipeline for both versions, build
profiles, build steps, how chunks build in parallel inside a memory budget, how failures are reported, and the build
cache that skips what didn't change. Read it before you change anything under `Project/Build`, add a kind of output,
or make build output depend on something new.

## Where in the code

| File / type | What it does |
|---|---|
| [`Project.cs`](../../TT%20Lab.Core/Project/Project.cs) | The build itself: `PackAssetsPS2`, `PackAssetsXbox`, `Build(profile)`, `BuildFiles`, `PackChunk`, `PackStartupAndLanguage`, `WritePs2Image`, `WriteXboxImage`, `CreatePs2ArchivesAndIso`, `CreateXboxGame` |
| [`ProjectManager.cs`](../../TT%20Lab.Core/Project/ProjectManager.cs) | `RunBuild`: every Build menu entry runs through it, on the task pool, with failures logged |
| [`Project/Build/`](../../TT%20Lab.Core/Project/Build/) | `BuildProfile`, `BuildProfileLibrary`, `BuildStep`, `BuildSteps`, `BuildRun`, `ImageRun`, `BuildException`, `DiscArchive`, `ChunkListing` |
| [`BuildCache.cs`](../../TT%20Lab.Core/Project/BuildCache.cs) | What every output was made from, and whether it's still up to date |
| [`MemoryGate.cs`](../../TT%20Lab.Core/Project/MemoryGate.cs) | Keeps parallel chunk builds (and project creation) inside `Preferences.BuildMemoryBudget` |
| [`Assets/Factory/`](../../TT%20Lab.Core/Assets/Factory/) | `ITwinItemFactory`, `PS2ItemFactory`, `XboxItemFactory`, `ChunkResolution`, `ChunkBuild`, `ChunkSlots`, `AnimationIds`, `RetailIds`, `LayoutIndexes` |
| [`Discs/DiscStaging.cs`](../../TT%20Lab.Core/Discs/DiscStaging.cs) | The staging folder an image is made of: the disc's files hard linked, the built ones put in their place |
| [`Libraries/HardLinks.cs`](../../TT%20Lab.Core/Libraries/HardLinks.cs) | Making hard links on both systems |
| [`Libraries/PS2ImageMaker.cs`](../../TT%20Lab.Core/Libraries/PS2ImageMaker.cs) | P/Invoke to the native PS2ImageMaker library and `Ps2ImagePacker`, which polls it and stops a runaway packing |
| [`Libraries/XboxImageMaker.cs`](../../TT%20Lab.Core/Libraries/XboxImageMaker.cs) | Writes a folder as an XDVDFS image, in C# |
| [`PS2BD.cs`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/PS2BD.cs) (TwinTech) | `WriteArchive`: streams a folder into the PS2 archive's `Crash.BD` and its header `Crash.BH` |
| [`ShellCommands.cs`](../../TT%20Lab/Commands/ShellCommands.cs), [`BuildDialogViewModel.cs`](../../TT%20Lab/ViewModels/BuildDialogViewModel.cs) | The Build menu and the Build... dialogue (editor side) |
| [`NativeLibs.targets`](../../NativeLibs.targets) | Copies PS2ImageMaker's native libraries into every app that uses the core |

## The pipeline

A build has two halves: writing the version's **files** into the project's build folder, then making an **image** of
the disc with them. The menu's "Full Build" entries do both, the "Build Only ... ISO" entries only the second, from what
the last build wrote.

```mermaid
flowchart TD
    menu["Build menu / Build... dialogue"] --> run["ProjectManager.RunBuild<br/>(task pool, project locked)"]
    run --> ps2["Project.PackAssetsPS2"]
    run --> xbox["Project.PackAssetsXbox"]
    ps2 --> engine["EngineExecutable.For<br/>(engine sources or engine mod)"]
    engine --> pack
    xbox --> pack["PackAssets(platform, profile)"]
    pack --> start["BuildSteps.Starting"]
    start --> files["PackFiles"]
    files --> levels["Levels: CollectChunks, then WriteChunks<br/>(parallel, MemoryGate)"]
    levels --> globals["Extras, Language<br/>(ResolveGlobalAssets)"]
    globals --> startup["Startup: the default chunk,<br/>then the startup files"]
    startup --> cts["Cutscenes (CutsceneFiles.Write)"]
    cts --> written["BuildSteps.FilesWritten"]
    written --> finished["BuildSteps.Finished"]
    finished --> img{"version"}
    img -- PS2 --> ps2img["WritePs2Image:<br/>stage disc, stream BD/BH,<br/>replacements, PS2ImageMaker"]
    img -- Xbox --> xboximg["WriteXboxImage:<br/>stage game, XboxImageMaker"]
```

### Entry points

| Entry | Calls | Output |
|---|---|---|
| Build > Build... | `ProjectManager.Build(profile)` → `Project.Build(profile)` | The profile's version, files and image |
| Build > Full Build PS2 ISO | `BuildPs2Project` → `PackAssetsPS2()` | `build/archives`, then `build/image/<name>.iso` |
| Build > Build Only PS2 ISO | `BuildPs2Iso` → `CreatePs2ArchivesAndIso()` | The image of what `build/archives` has |
| Build > Full Build XBox ISO | `BuildXboxProject` → `PackAssetsXbox()` | `build/xbox/files`, then `build/image/<name> (Xbox).iso` |
| Build > Build Only XBox ISO | `BuildXboxImage` → `CreateXboxGame()` | The image of what `build/xbox/files` has |
| Play in PCSX2 | `PackChunk`, `PackStartupAndLanguage` | A few chunks and the startup files, see [play-in-pcsx2.md](play-in-pcsx2.md) |
| The ModManager's install | `BuildFiles(platform, ct)`, then the image methods | See [mods.md](mods.md#installing) |

`PackAssetsPS2` builds the engine first when the project has engine sources, because its compile errors should stop
the build before the long chunk and packing phases ([engine.md](engine.md#build-iso-with-the-engine)).

`BuildFiles` is the build without a profile that the ModManager uses: cancellable before every chunk and global file,
and it removes from the build folder whatever the build neither wrote nor kept (`RemoveStaleFiles`, using
`BuildRun.Wrote`/`HasWritten`), so files of chunks the project no longer has (another install's mods) don't end up in
the archive.

### Output folders

| Folder | Contents |
|---|---|
| `<project>/build/archives` | The PS2 version's files: `Levels/.../<chunk>.rm2` and `.sm2`, `Startup/`, `Extras/`, `Language/` |
| `<project>/build/xbox/files` | The Xbox version's files, laid out like the disc (`.rmx`/`.smx` and global files) |
| `<project>/build/ps2/disc` | The PS2 disc put together for its image (`Project.GetPs2StagingPath`) |
| `<project>/build/xbox/game` | The Xbox game put together for its image (`GetXboxGamePath`) |
| `<project>/build/image` | The images: `<name>.iso` and `<name> (Xbox).iso` |
| `<project>/build/cache` | The cache manifest `manifest.ttcache` and the animation ID tables (`animation_ids_ps2.json`, `animation_ids_xbox.json`) |
| `<project>/build/pcsx2` | Play's dev folder ([play-in-pcsx2.md](play-in-pcsx2.md)) |
| `<project>/build/engine` | An engine mod's executable ([engine.md](engine.md#engine-mods)) |

The **disc folder is never written**: it stays the game's. Images are always made from a staging folder.

### Writing the files

`PackAssets(platform, profile, ct, removesStaleFiles)`:

1. Refuses to build when the version's global package is disabled.
2. Puts the version's `IdRemap` on the async flow (`ModIds.Remap(project, version).Use()`) and logs the IDs it gives:
   when two mod layers have assets of one ID, the later one is built with another ID and everything that refers to it
   follows (see [overrides-and-mod-layers.md](overrides-and-mod-layers.md) and [ids.md](ids.md)).
3. Makes the version's factory (`CreateFactory`: `PS2ItemFactory` or `XboxItemFactory`, with the version's
   `AnimationIds` table and, for PS2, the AgentLab definitions the project's engine sources may extend).
4. Starts a `BuildRun` and runs `BuildSteps.Starting`.
5. `PackFiles`:
   - **Levels.** `CollectChunks` walks the levels folders of every package the build takes (`BuiltPackages`: the
     project package's dependencies and the project package itself, enabled, of the version). A chunk whose files are
     up to date in the cache is kept, a chunk the profile leaves out is handled by `LeftOutChunks`, the rest become
     jobs. Two packages' chunks at the same path: only the first is built, with a warning (the game has one file per
     path). `WriteChunks` then builds the jobs in parallel.
   - **Extras and Language.** Each folder of the global package of that name is written by `ResolveGlobalAssets`,
     which exports every asset through `IAsset.ExportToFile(factory, directory)` into a directory of the same layout.
     Assets their owner writes (`SkipExport`: a PSM's PTCs) are skipped.
   - **Startup.** The default chunk first (`BuildChunk` with `isDefault`), then the startup folder's other files.
   - **Cutscenes.** `CutsceneFiles.Write` (see [cutscenes.md](cutscenes.md)).
6. `BuildSteps.FilesWritten`, then `BuildSteps.Finished(run, succeeded)` in a `finally`.

Every path is absolute: nothing in the build touches the current directory, because other work (saving a chunk, opening
a project) can move it while a build runs. See [threading.md](../architecture/threading.md).

### One chunk

`WriteChunk` → `WriteChunkFiles` → `ResolveChunk`:

- The chunk gets a factory of its own (`ITwinItemFactory.ForChunk`), sharing the build's compiled behaviours and
  scripts (`CompiledBehaviours`, `CompiledScripts`), animation IDs, warnings (`Warned`) and excluded chunks.
- The factory's `ChunkResolution` resolves every asset into a section once (an instance resolves its object, the next
  instance of it doesn't), and skips an asset being resolved when something it refers to refers back.
- The chunk's own values of shared assets (`ChunkOverrides`) and its layout indexes (`LayoutIndexes`) are put on the
  flow for the time of the resolution ([chunks.md](chunks.md), [ids.md](ids.md)).
- A `ChunkBuild` holds the chunk, its two root sections (the RM and, but for the default chunk, the SM) and the
  factory. Each resource is resolved into the right file by `ResolveChunkResource`: the scenery and chunk links go into
  the SM (the scenery's collision into the RM), sounds into the code section, everything else into the RM.
- Once every resource is in: `ChunkSlots.Apply` puts in what plugins put meanwhile, `BuildSteps.ChunkResolved` runs,
  and the sections are written. All of it happens inside an `AssetDataScope` and while
  `AssetManager.RecordAccessedAssets` records what the chunk read.
- The cache records the chunk under `chunk:<uri>` with what it read, its linked chunks, its animations' IDs and its
  values (see [the cache](#the-build-cache)).

A failure inside a resource is wrapped as a `BuildException` named "<asset> of <chunk>"; a failure outside one is named
after the chunk; a global file's after the asset.

## Build profiles

A `BuildProfile` is the version to build and the chunks to leave out (`ExcludedChunks`, as URIs). It lists what's left
out rather than what's built, so chunks made after the profile get built. `BuildProfileLibrary` keeps one JSON file per
profile in `<project>/profiles`, a folder the project tree hides.

The Build... dialogue (`BuildDialogViewModel`, `Views/BuildDialogView`) picks, makes and deletes profiles, chooses
PS2 or Xbox, and lists every chunk of that version a profile can leave out (`LinkRules.ProfileChunk`: everything but
the default chunk) with a check box and a filter. `UiPreferences.LastBuildProfile` remembers the last profile built.

What leaving a chunk out means:

- It isn't written (`Project.LeftOutChunks`). Its files stay while the build folder has them, and the Xbox game takes
  the disc's file.
- The PS2 archive is made of `build/archives` alone and needs every chunk, so a left-out chunk that was never built
  gets its files from the first archive that has them (`Ps2ArchiveFolders`: the last build's in `build/ps2/disc`, then
  the game's own in the disc folder; read through `DiscArchive`, paths matched without case or separators). Only when
  none has it is the chunk written after all. A small profile on a fresh project therefore builds just its few chunks.
- Every built chunk's links to a left-out chunk are dropped from its file, without touching the asset
  (`ChunkLinksData.Export` reads `ITwinItemFactory.ExcludedChunks` and records what it linked in `LinkedChunks`). The
  cache keeps a `link:<uri>` dependency per linked chunk, `kept` or `dropped`, so a chunk is built again when a profile
  changes which of its links are dropped.

## Build steps

A `BuildStep` is code that runs inside builds: TT Lab's own in every build, a plugin's in the builds of projects that
need the plugin. Plugin authors have the full contract in the type's XML docs and in [`Plugins/API.md`](../../Plugins/API.md);
this is how the build calls them.

| Hook | When | Where it's called |
|---|---|---|
| `Starting(run)` | Before anything is written | `PackAssets`, `PackChunk`, `PackStartupAndLanguage` |
| `ChunkFingerprint(chunk, platform)` | When the cache decides whether a chunk is up to date, and when it's recorded | `BuildSteps.Track`, `BuildSteps.Fingerprints` |
| `ChunkResolved(chunk)` | A chunk's resources are in its sections, its files not yet written; on the chunk's worker, in parallel | `WriteChunkFiles` |
| `FilesWritten(run)` | The version's files are all written | End of `PackAssets` |
| `Finished(run, succeeded)` | Always, at the end | `finally` of every build |
| `ImageStaging(run)` | The staging folder is ready, right before the image maker | `BuildSteps.RunImageStaging` from `WritePs2Image`/`WriteXboxImage` and the ModManager's installer |

- `BuildSteps.Register` claims the step's ID (`<plugin>/<name>`) in the plugin system's ledger, so a plugin can't take
  TT Lab's or another plugin's ID. The list is a copy-on-write array, safe to read while builds run.
- `BuildSteps.For(project)` gives TT Lab's steps and those of the plugins `PluginNeeds.Of(project)` lists, ordered by
  `Order`, then the owner's ID (TT Lab first), then the step's ID.
- A hook that throws fails the build with a `BuildException` naming the step and its plugin ("<step> of <plugin or
  TT Lab>", with "for <chunk>" or "for the image" from `ChunkResolved`, `ChunkFingerprint` and `ImageStaging`).
  Cancellation passes through as it is. `Finished` after a build that already failed only logs what steps throw.
- A `BuildRun` carries the `Project` (an `IProject`), `Platform`, `FilesFolder`, the `Chunk` Play builds on its own
  (null for a whole build) and a `CancellationToken`. An `ImageRun` carries `Project`, `Platform`, `StagingFolder` and
  `ReplaceFile`/`WriteFile`, which go through `DiscStaging` so a step never writes into a hard link of the disc.
- Play builds each of its chunks in a run of its own, so a step sees several small runs rather than one.

### Putting items into a chunk: `ChunkSlots`

Plugins' assets and build steps add items to a chunk's files through `ChunkSlots.Put(chunk, owner, slot, item)`, never
by editing the sections directly. A `ChunkSlot(File, Sections, Item)` names the file (`ChunkFile.Resources` or
`ChunkFile.Scenery`), the section path and the item ID; `ChunkSlot.SceneryUnused(n)` is one of the scenery's items 1-3,
which the game never reads.

- A slot has one writer: a second `Put` fails the build naming both.
- An item takes the place of the factory's placeholder there (an empty item of no type of its own) or is added to its
  section. It never replaces one of TT Lab's own items: the build fails instead.
- What's put while resources resolve waits until they all have (`ChunkSlots.Apply`). Otherwise TT Lab's resolution,
  which doesn't add an item of an ID its section already has, could lose its own item to a plugin's resolved earlier.
  What a step puts from `ChunkResolved` goes in at once.

## Parallel builds and the memory gate

`WriteChunks` runs the chunk jobs through `Parallel.ForEach` (`NoBuffering` partitioning, one job at a time per worker)
with a `MemoryGate` around each.

What keeps the chunks apart:

- **A factory per chunk** (`ForChunk`), and a `ChunkBuild` that only its own worker touches.
- **An `AssetDataScope` per chunk.** The data the chunk loads, and the internal assets that data makes, stay in the
  scope and are released once the chunk is written. A chunk never touches another chunk's data or the data editors have
  open; a build only reads that. See [assets.md](assets.md#data-lifetime).
- **Shared compiles.** A graph or script compiled once is shared by every chunk of the build (`CompiledBehaviours`,
  `CompiledScripts`, concurrent dictionaries keyed by holder, ID and script text).
- **Locks in asset storage.** `AssetManager` takes a lock on every access.

`MemoryGate(budgetBytes, startShare)`:

- `Enter` lets work start, `Exit` ends it. One piece of work always runs, whatever the working set, because what TT
  Lab holds (the project's assets) can already be past the budget and no collection brings that down.
- More work starts one piece at a time, once a piece finished or a second after the last growth, and only while the
  working set is under the start share of the budget (0.6 for builds, 0.8 for project creation). Starting several on
  one reading of the working set overshoots, because work just started hasn't allocated yet. Without room the work
  running comes down to what runs.
- A watchdog thread of its own (not the pool's timers, which piled up behind long collections) collects with
  `GCCollectionMode.Aggressive` when TT Lab passes 0.8 of the budget: a forced collection keeps its freed regions
  committed and the working set never comes down. One collection at a time, the next no sooner than nine times the
  last one's length after it ended, and the interval doubles up to 64 s while collections neither make room nor free a
  sixteenth of the budget. `Exit` collects only when work is waiting.
- The budget is `Preferences.BuildMemoryBudget`, 2048 MB by default.

## The build cache

`BuildCache` (manifest in `<project>/build/cache/manifest.ttcache`) lets a build keep every output nothing it was made
from changed in. Each output group has an entry by key (`chunk:<uri>`, `file:<uri>`) with its outputs' hashes and its
dependencies' fingerprints. An entry is up to date while every output is there with the hash it was recorded with and
every dependency below still holds.

### What an entry depends on

| Dependency key | Value | Up to date while |
|---|---|---|
| `<asset uri>` | The asset's fingerprint | The asset still exists with the same fingerprint (`VOLATILE` never is) |
| `link:<chunk uri>` | `kept` or `dropped` | The profile drops the same links |
| `animation:...` | The ID the animation got | `AnimationIds.StillGives` it ([models/skeletons-and-animations.md](../models/skeletons-and-animations.md)) |
| `step:<step id> <chunk uri>` | The step's `ChunkFingerprint`, `-` for none or `=` and the value | The step says the same (a step that's gone rebuilds the chunk) |
| `agentlab:PS2` | The key of the AgentLab definitions the chunk compiled with | The project's definitions have that key ([engine.md](engine.md#engine-definitions-agentlab-additions)) |
| `ref:object:`, `ref:surface:`, `ref:particle:`, `ref:cutscene:`, `ref:legacy` | What the chunk's scripts name outside it (an object's ID, a surface's ID, a default particle system's index, a cutscene's word) and the legacy mode | `ScriptReferences.TrackValues` gives the same |

Prefixed values are compared through `TrackValues(prefix, current)`, which each build registers in `LoadCache`.
Scripts look those references up without recording them (`AssetManager.Unrecorded`), so a chunk isn't rebuilt every
time an unrelated value of a default particle system changes, only when what its scripts compiled to does.

### An asset's fingerprint

`GetFingerprint` hashes, with SHA-256:

- the asset's metadata JSON;
- the ID the build gives it when a mod layer remaps it (`id:<new>`), and the mod's names when its ID is a hash of its
  data;
- its data file's hash, or for an asset embedded in a chunk's file, its element's text, so a chunk linking another isn't
  rebuilt for the other chunk's unrelated assets;
- every file of its overrides (`OverrideStore.FilesOf`): an override file by `OverrideFile.GameHash`, which leaves out
  its `Sidecars` section; an override of nothing but sidecars adds nothing.

Internal assets are fingerprinted as their owner (`GetFingerprintedAsset`). File hashes are kept by length and write
time, so a file is hashed again only when it changes. One written less than 2 seconds before it was hashed is hashed
again by the next build (`AssetFileStamps.IsRecent`): it could have been written again with the same time.

**Loaded data.** An asset whose data is loaded when the build starts can have edits its files don't have, so it counts
as changed (`VOLATILE`), with one exception (`LoadedData`): data an open editor shows (`IEditorHost.Showing`), that has
no edit since it was read or saved (`AbstractAssetData.Edits`, `HasUnsavedEdits`), whose data file is the one TT Lab
read or wrote (`AssetFileStamps`), and that isn't an unsaved asset, counts as its files. Without this, a chunk's scene
open for Play would rebuild the start chunk on every Play and Reload. Data edited or let go of while the build runs
counts as changed from then on.

**The tool fingerprint.** An entry is only valid for the TT Lab that made it: the manifest keeps the module version
IDs of TT Lab.Core and TwinTech (deterministic builds derive them from the contents, embedded definition files
included) and the needed plugins' `id@version@<core part's MVID>` (`PluginNeeds.Fingerprint`). Any change resets the
whole cache (`IsReset`).

### Rules for the cache

- **Anything a build output depends on must be a dependency.** If you make output depend on something other than assets
  fetched through `AssetManager` (`GetAsset`, `GetAllAssetsOf`, `GetUriByTwinId` on the current flow), add it to the
  fingerprints, through a recorded asset, a `TrackValues` prefix or a step's `ChunkFingerprint`. Otherwise builds go
  stale silently.
- The cache is saved, and empty chunk folders removed, even when a chunk fails: what was built before the failure is
  kept for the next build.
- Reading the manifest is lenient: a corrupt one is rebuilt with a warning.

## Making the images

### PS2

`WritePs2Image(discFolder, archivesFolder, stagingFolder, imagePath, replacements, ct)`:

1. `CutscenePatch.ForImage` adds the retail executable with the recorded cutscenes' fixes to the replacements when the
   build has cutscenes and nothing else replaces the executable ([cutscenes.md](cutscenes.md)).
2. Checks every replacement file is there and, on Windows, that the image can be replaced (`CheckImageReplaceable`:
   Windows won't put a file in place of one PCSX2 has open). Both happen before the long steps.
3. `DiscStaging.Sync` makes `build/ps2/disc` the disc folder's tree: every file hard linked (copied where the file
   system can't link), what the disc no longer has removed, the paths about to be replaced left alone.
4. Streams the archive into the staged `Crash6/Crash.BD` and `Crash.BH`, in the disc's own case:
   `PS2BD.WriteArchive(archivesFolder, bh, bd)` writes the files a buffer at a time and the header last, through
   `DiscStaging.Write`. The header is moved in last, once the files it describes are in.
5. Puts the replacements in place (`DiscStaging.Replace`): the engine's executable as `SLES_525.68`.
6. `BuildSteps.RunImageStaging`.
7. PS2ImageMaker makes the image (`MakePs2Image`, a seam tests replace, through `Ps2ImagePacker.Native.Pack`).

`PS2BD.WriteArchive` lists files in `Directory.GetFiles` order and refuses an archive past `Int32.MaxValue` bytes, which
the header's offsets can't hold. It never holds every file in memory (the PAL disc's archive is 930 MB).

`Ps2ImagePacker` polls the native packing every half second and stops with an error once the image passes
`MostImageBytes(folder)`: a packer that runs away goes on writing zero sectors past the image's end. Its thread can't be
stopped, so later packings are refused until the program closes, and the error says so.

### Xbox

`WriteXboxImage(discFolder, filesFolder, stagingFolder, imagePath, ct)` stages `build/xbox/game` the same way: the
disc's files hard linked, the built files linked in place of theirs under the disc's names (the Xbox's file system
ignores case, and chunk paths are lower case), `default.xbe` with the cutscenes' fixes when the build has cutscenes
(`XboxCutscenePatch.ForImage`), what neither has removed. Then `XboxImageMaker.Make` writes the XDVDFS image.

### Both

- `WriteImage` writes `<image>.part` next to the image and moves it over the last one once it's whole: the last image
  stays until then. On Windows, a made image that can't take its place stays as `.part`, named in the error.
- Nothing is ever written through a staging folder's hard link: what replaces a staged file is a file of its own made
  next to it and moved over its name. A write into a link would write into the disc folder.
- `Ps2ArchiveFolder()` is the newest PS2 archive there is (the last build's staging folder, else the game's own), which
  Play and left-out chunks read.

## Build failures

- Builds run on the task pool, and nothing observes the task. `ProjectManager.RunBuild` catches everything, logs one
  error line per failure (`BuildFailureLines`: up to 5 of a parallel build's failures, the rest in the session log),
  logs the stack trace at Debug, then hands the project back (`WorkableProject = true`). It does this in every
  configuration: an exception left on the unobserved task would go nowhere, the build would look stuck and the project
  would stay locked.
- A data file that can't be read names itself (`AbstractAssetData.Load`).
- A stored key renamed without migrating projects fails every asset of the type
  (`[JsonProperty(Required = Required.Always)]`): change formats through a migration ([projects.md](projects.md)).
- Every build logs its total time ("The PS2 build took ...").

## Rules and pitfalls

- Don't touch the current directory from build code: it runs in parallel with saving and other work. Use absolute
  paths from the project's `ProjectPath`.
- Never write into the disc folder or into a file of a staging folder: replace through `DiscStaging`.
- `ChunkResolved` runs on several threads at once. Keep no state between calls that isn't thread-safe.
- A chunk's resources may only read data in its own `AssetDataScope`; don't cache item objects across chunks.
- Anything new a build output depends on goes into the cache's fingerprints (see above).
- The default chunk is built after the levels, Extras and Language, and has only a resource file (no scenery file).

## Extending it

- **A new kind of chunk resource**: implement `ResolveChunkResources(factory, section)` on the asset (see
  [assets.md](assets.md)); the build picks it up from the chunk's `ChunkResources`.
- **A new global file**: an asset in the global package's `Startup`, `Extras` or `Language` folder whose
  `ExportToFile(factory, directory)` writes `ExportFileName` into the given absolute directory.
- **Code that runs during builds**: a `BuildStep` registered with `BuildSteps.Register`, from a plugin's core part or
  from TT Lab's own static setup. Add items to chunks with `ChunkSlots.Put`; files to the image with `ImageRun`.
- **A new build dependency**: record it with the chunk's values or a `TrackValues` prefix in `LoadCache`.

## Tests

`TT Lab.Core.Tests/Build`: `BuildCacheTests`, `BuildDirectoryTests`, `BuildFilesTests`, `ChunkSlotsTests`,
`ChunkListingTests`, `DiscArchiveTests`, `DiscImageTests`, `DiscStagingTests`, `HardLinksTests`, `Ps2ImagePackerTests`,
`XboxImageTests`, `LegacyModeCacheTests`, `EngineImageTests`, `PlayBuildTests`, `ScriptReferenceBuildTests`,
`LayoutIndexesTests`. Also `Plugins/BuildStepsTests`, `Projects/MemoryGateTests` and `TwinTech/ArchiveFormatTests`.
`TT Lab.Tests/Build`: `BuildFailureTests`, `BuildProfileTests`, `PlayFromAnOpenSceneTests`.

## See also

- [play-in-pcsx2.md](play-in-pcsx2.md): Play's partial builds
- [engine.md](engine.md): the engine's executable on the image
- [mods.md](mods.md): installs build a composed project
- [ids.md](ids.md): graphics IDs, layout indexes, ID remapping
- [chunks.md](chunks.md): what a chunk holds and its overrides
- [plugins.md](plugins.md): how plugin build steps are owned and revoked
- [threading.md](../architecture/threading.md): what may run where

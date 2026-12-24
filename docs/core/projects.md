# Projects

A TT Lab project is a folder: a project file, the game's packages unpacked from the player's discs, the project's own package, the mods it
depends on and what builds write. This page covers its lifecycle (creating, opening, saving, closing), how it copes with folders named in
another case and with being shared without the game's assets, how both versions of the game live in one project, and the rules about the
current directory. Read it before you change anything `Project` or `ProjectManager` do, or add a step to creating or opening a project.

## Where in the code

| File | What it does |
|---|---|
| [`Project/Project.cs`](../../TT%20Lab.Core/Project/Project.cs) | The project: its packages, its file (`.tson`), reading it (`Deserialize`), writing it (`Serialize`, `WriteProjectFile`), unpacking a disc (`UnpackAssetsPS2`/`UnpackAssetsXbox`), the build entry points |
| [`Project/IProject.cs`](../../TT%20Lab.Core/Project/IProject.cs) | The interface plugins and the rest of the code see |
| [`Project/ProjectManager.cs`](../../TT%20Lab.Core/Project/ProjectManager.cs) | Creates, opens, closes and rebuilds the tree of projects; asks its host the questions opening needs |
| [`Project/ProjectContext.cs`](../../TT%20Lab.Core/Project/ProjectContext.cs) | The open project (`Current`) and the manager that opened it |
| [`Project/RetailPackages.cs`](../../TT%20Lab.Core/Project/RetailPackages.cs) | The game's four packages' fixed names and URIs |
| [`Project/RetailReleases.cs`](../../TT%20Lab.Core/Project/RetailReleases.cs) | Which release of the game a folder of game files is |
| [`Project/RetailAssets.cs`](../../TT%20Lab.Core/Project/RetailAssets.cs), [`RetailUnpack.cs`](../../TT%20Lab.Core/Project/RetailUnpack.cs) | Which versions a shared project needs unpacked again, and the request to unpack them |
| [`Project/RetailManifest.cs`](../../TT%20Lab.Core/Project/RetailManifest.cs) | `retail.manifest`: every file a game package was unpacked as, to tell what changed |
| [`Project/RetailWrites.cs`](../../TT%20Lab.Core/Project/RetailWrites.cs) | Marks the flows that unpack the game's packages, the only ones allowed to write them |
| [`Project/CreationWriter.cs`](../../TT%20Lab.Core/Project/CreationWriter.cs) | Imports and writes the unpacked assets in parallel |
| [`Project/VariantMerger.cs`](../../TT%20Lab.Core/Project/VariantMerger.cs) | Turns chunks' variants of shared items into chunk overrides (see [chunks](chunks.md#variants-and-how-they-become-overrides)) |
| [`Project/MemoryGate.cs`](../../TT%20Lab.Core/Project/MemoryGate.cs) | Keeps parallel work within the memory budget (shared with the build) |
| [`Project/ProjectComposition.cs`](../../TT%20Lab.Core/Project/ProjectComposition.cs) | A project put together in memory from other folders (the ModManager's install) |
| [`Project/Migration/ProjectMigration.cs`](../../TT%20Lab.Core/Project/Migration/ProjectMigration.cs) | The migration framework for future 2.x project versions |
| [`AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/) | Turn the game's items into assets |
| [`Assets/Factory/AssetDeserializerFactory.cs`](../../TT%20Lab.Core/Assets/Factory/AssetDeserializerFactory.cs) | Reads asset files in parallel when a project opens |
| [`Util/DirectoryCase.cs`](../../TT%20Lab.Core/Util/DirectoryCase.cs) | Finds directories named in another case |
| [`Hosting/IProjectHost.cs`](../../TT%20Lab.Core/Hosting/IProjectHost.cs) | The questions the manager asks the program (TT Lab answers with dialogues, `HeadlessProjectHost` declines) |

## A project on disk

| Path in the project folder | What it is |
|---|---|
| `<Name>.tson` | The project file: `UUID`, `Name`, `Path` (the folder the project's folder was made in), `DiscContentPathPS2`/`DiscContentPathXbox`, `LastModified`, `Version`, `LegacyMode`, `Releases`, `Mods`, `Plugins` |
| `assets/Global PS2/`, `assets/PS2/`, `assets/Global XBOX/`, `assets/XBOX/` | The game's packages, unpacked from the discs. Read-only outside legacy mode. Each has a `retail.manifest` |
| `assets/<Name>/` | The project's own package: its new assets, its overrides of the game's and mods' assets, what it adds to the game's chunks |
| `assets/<other>/` | Packages the user made |
| `disc/ps2/`, `disc/xbox/` | Copies of the player's game files. Builds never write them |
| `mods/<id>/` | The extracted packages of the mods the project depends on, read-only |
| `prefabs/` | The prefab library ([prefabs](prefabs.md)) |
| `profiles/` | Build profiles ([building](building.md)) |
| `build/` | Build outputs, `build/cache/` (the build cache, `links.ttindex`), `build/journal/last-replace`, `build/fresh-retail` and `build/legacy-backup-*` while legacy mode is turned off |
| `legacy.json` | In legacy mode, the game's assets TT Lab wrote in place ([legacy mode](overrides-and-mod-layers.md#legacy-mode)) |
| `migration_backup_<version>_<time>.zip` | What a migration step changed, backed up before it wrote |

The game's packages have the same names in every project ([`RetailPackages`](../../TT%20Lab.Core/Project/RetailPackages.cs): `Global PS2`,
`PS2`, `Global XBOX`, `XBOX`), so the same asset of the game has the same URI in every project. That's what lets overrides, mods and
shared projects refer to the game's assets. `RetailPackages.WhyNotPackageName` refuses those four names, in any case and with the dots
and spaces Windows drops at a folder name's end, for projects, new packages and copies of packages. Each version's *global* package holds
the default chunk (`Startup\Default.rm2`) and the startup, extras and language files; the other holds the levels.

## Lifecycle

```mermaid
stateDiagram-v2
    [*] --> Creating: CreateProject
    [*] --> Opening: OpenProject(folder)
    Creating --> Ready: tree built
    Opening --> Ready: tree built
    Opening --> [*]: refused / declined
    Ready --> Ready: editors save assets
    Ready --> Reopening: CloseAndReopenAsync (mods, legacy mode)
    Reopening --> Ready
    Ready --> [*]: CloseProject
```

`ProjectManager` raises `ProjectReady` once a created or opened project's tree is built (then it starts the
[link index](links-and-references.md#the-link-index)), `ProjectClosing` before anything of it goes, and `StateChanged` with the name of
what changed (`OpenedProject`, `IsCreatingProject`, `WorkableProject`, `ProjectOpened`). `IsOpeningProject` and `ProjectReadyAt` say
where the manager is. `CloseAndReopenAsync` closes the project (asking the editors first), runs work while it's closed and opens it
again; changing the project's mods and leaving legacy mode use it.

### Creating a project

`ProjectManager.CreateProject(name, path, ps2Folder, xboxFolder, copyDiscContents)` checks that each folder given is the right disc (the
PS2 one has `SYSTEM.CNF`, the Xbox one `default.xbe`), makes the project and its folders, then runs on the task pool:

1. **Read the releases.** `RetailReleases.Read` identifies each folder's release before anything is copied and records it in the
   project's `Releases` (a `ReleaseRecord` per version, the PS2 version's first; `ReleaseOf(platform)`, `RecordRelease`). Files of a
   release TT Lab doesn't know still make a project, without a record; such a version's mods can't be exported.
2. **Copy the discs** into `disc/ps2` and `disc/xbox` (`CopyDiscContents`), by their place on the disc.
3. **Make the packages** (`CreateBasePackages` = `CreateProjectPackage` + `CreateRetailPackages`). The project's own package depends on
   all four of the game's; each version's level package depends on its global one.
4. **Unpack each version** (`UnpackAssetsPS2`, `UnpackAssetsXbox`, see below), import and write its assets, merge its variants into chunk
   overrides, one version after the other.
5. **Record retail IDs and write.** `RetailIds.Record` notes what each texture, material and sky is made of ([IDs](ids.md#graphics-ids)),
   `Project.Serialize` writes what isn't written yet, `RetailManifest.Write` records every file of each unpacked package.
6. **Make prefabs** of every different object instance and scenery placement ([prefabs](prefabs.md#prefabs-made-of-the-chunks)).
7. **Build the tree** and raise `ProjectReady`.

Steps 2 to 5 run inside `RetailWrites.AllowAll()`, the only flows the [write guard](overrides-and-mod-layers.md#the-write-guard) lets
write the game's packages. The project's `UUID` is made once, with the project. A version whose disc isn't given has its packages empty
and turned off (`Package.Enabled`), so they stay out of builds and of what new packages depend on.

`ProjectManager.UnpackRetail(RetailUnpack, progress, cancel)` is the same unpack for other destinations: a shared project's missing
versions, a fresh unpack to compare a legacy project with, the ModManager's cache of a release. It never makes a project's own package,
reads the releases of its `DiscFolders` before writing anything, refuses game files of another release than `RetailUnpack.Releases` with a
`ProjectException` naming both, and takes out what it made when it fails or is cancelled. It returns a `RetailUnpacked` with the packages,
where each version's game files are and their releases.

### Unpacking a disc

```mermaid
flowchart LR
    BD["PS2: Crash6/Crash.BH + .BD<br/>Xbox: loose files"] --> files["DiscFile list<br/>(path, reader)"]
    files --> starters["Read every chunk once<br/>for its behaviour starters"]
    files --> globals["Text files, fonts, PSMs,<br/>PTCs, Crash.ico, Frontend.bin"]
    files --> chunks["Each .rm / .sm chunk"]
    chunks --> resolvers["ResolverManager.PerformResolve<br/>(DefaultChunk / ResourceChunk /<br/>SceneryChunk resolvers)"]
    resolvers --> assets["IAssets"]
    globals --> assets
    assets --> writer["CreationWriter.ImportAndWrite<br/>(parallel, MemoryGate)"]
    writer --> merge["VariantMerger"]
```

- **The PS2 version's files** come from its archive: `Crash6/Crash.BH` and `Crash.BD`, found whatever their case (NTSC names them
  `CRASH6/CRASH.BD`), read one file at a time because the whole archive takes as much memory as the disc.
- **The Xbox version's files** are loose on the disc. `Project.GetXboxDiscFiles` takes the `Startup`, `Levels`, `Extras` and `Language`
  folders in that order, whatever their case, named the game's way in the files' paths, each folder's files ordered by their paths with
  `/` between folders on every system. The order matters: the chunk an item is first found in gets its asset, the others get variants,
  and the default chunk shares items with levels, so it must come first.
- **Behaviour starters** are read first: every chunk is read in parallel for its starters and dropped (all of them in memory take
  gigabytes), then read again one after another for resolving. A graph gets its own chunk's starter, else another chunk's of the same
  script (`AssetResolvers/UnpackedScripts`).
- **Resolvers** ([`AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/)) turn each chunk's `ITwinItem`s into `IAsset`s through
  `ResolverManager.PerformResolve`: `DefaultChunkResolver` for `Default.rm*`, `ResourceChunkResolver` for other `.rm*` files,
  `SceneryChunkResolver` for `.sm*` files. A resolver finds an item already resolved by its identity (`AssetResolver.IdentityOf`), so
  an item of the same ID and content in a later chunk is the same asset and one of other content becomes a variant. See
  [chunks](chunks.md#variants-and-how-they-become-overrides).
- **Names**: textures, OGIs, sounds, skies, command sequences, instance templates and OGIs' animations get names from TwinTech's
  `Enumerations/DefaultHashes` (`Assets/RetailNames.Of`); objects, behaviours and collision surfaces keep the game's own names.
- **Writing** (`CreationWriter`): assets are imported and written in parallel as soon as a version's chunks are resolved, and their
  data let go of, within the build memory budget (`Preferences.BuildMemoryBudget`) through a `MemoryGate`. Writes run on at most as
  many threads as there are cores; work beyond that waits in the loops, not at the gate. A chunk's file is written once when the
  version's writes end (`ChunkWriteBatch`). Internal assets (the models, skins and meshes that end up inside OGIs' and sceneries' model
  files) are imported when a write first looks them up (`AssetManager.HookLookups`) and let go of once no write uses them. Creating
  removes every internal asset once a disc's assets are written (`CreationWriter.RemoveInternalAssets`).

`RetailUnpack.FormatVersion` (currently 16) is the version of what unpacking writes. Unpacking the same disc again gives the same files;
bump it whenever you change what an unpack writes, and unpacks kept of an older version are made again.

> **Rule:** an asset's `Import()` may only read other assets' *metadata* and must never touch the current directory, and writing an
> asset may only read the data of the internal assets it's made of. Imports and writes run in parallel and other assets' data may not
> be loaded (or may be in the middle of being written).

### Opening a project

`ProjectManager.OpenProject(folder)` closes the open project, finds the folder's `.tson` and runs `OpenProjectFileAsync` on the task pool.
Every step can stop the opening; a `ProjectException` (or the first inner exception of an `AggregateException` from the parallel reads)
is reported through the host, in Debug builds too.

1. **Migrate** an older project version when a migration step exists (`MigrateIfOlderAsync`, see [Versions](#project-versions-and-migration)).
2. **Provide missing mods** (`ProvideMissingModsAsync`): a project listing mods whose folders it doesn't have asks for their packages
   ([mods in a project](overrides-and-mod-layers.md#mods-in-a-project)).
3. **Check plugins** (`CheckPluginsAsync`): a project needing plugins this process hasn't loaded doesn't open ([plugins](plugins.md)).
4. **Unpack missing game packages** (`UnpackRetailAssetsIfMissingAsync`, see [below](#projects-shared-without-the-games-assets)).
5. **Record missing releases** (`RecordMissingReleases`) from the project's disc folders, writing the `.tson` only when it recorded
   something. A project whose file can't be written opens without them.
6. **Read it** (`Project.Deserialize`): the version must be `Project.CURRENT_VERSION`; mods are loaded; every override file is scanned
   (`OverrideStore.Scan`); every package folder's `*.json` files are read in parallel (`AssetDeserializerFactory.GetAssets`, four
   packages at a time) with their layers' values applied; what the layers added to chunks is read from their overrides
   (`ReadAdditions`); the assets go into a new `AssetManager`; each asset's `PostDeserialize` runs. The game's packages are found by their
   URIs and the project's own by `res://<project name>`; a missing one is a `ProjectException` naming it.
7. **Build the tree** and raise `ProjectReady`.

Things that go wrong while reading:

- A second file of an asset's URI (a file manager's copy) is left out with a warning, the first by path kept.
- A file that doesn't read fails the opening with its path. An asset that only fails with its layers' values applied fails naming the
  override's file (`OverrideValuesException`).
- An asset file naming a type TT Lab doesn't make assets of is refused ("unknown asset type"), see [assets](assets.md#type-keys).
- A project whose layout instances have files of their own (an instance's own `.json`, an `.override` of format 1), a shape no released
  TT Lab wrote, is refused with a message saying to create it again ([chunks](chunks.md#refused-shapes)).

**A project opened from another folder** (copied, moved, cloned under another name) is used where it is: `Project.ReadProjectFile` sets
`Location` to the folder the `.tson` is in, and disc folders that were inside the folder the project was made in are rebased there. The
paths are split on both separators and a Windows path's folders compared without case, so a project made on Windows rebases on Linux too.
`ProjectPath` is `Location ?? Path.Combine(Path, Name)`; always use it, never `Path` and `Name`.

`ProjectManager.OpenToRead(folder)` opens a project on the calling thread to read it only (the PC converter): nothing of it is written, and
a project that needs anything done to open (another version, missing mods or game packages, unloaded plugins) is refused instead.

### Saving

Editors save the assets their documents touched (`IAsset.Serialize`, see [assets](assets.md#saving)). `Project.Serialize` writes every
asset at once (creation uses it): assets are serialized in parallel inside one `ChunkWriteBatch`, their references are worked out again,
their data let go of, internal assets removed and empty folders deleted (not in read-only packages). Assets of a mod's package are never
written: what the project changes of them goes into its overrides. `WriteProjectFile` writes the `.tson`; the open project's records the
plugins its assets need (`ProjectPlugins.Recompute`).

A composed project ([below](#a-composed-project)) has no file of its own: `Serialize` and `WriteProjectFile` throw.

### Closing

`CloseProject` raises `ProjectClosing`, stops the tree watcher, forgets the file stamps and the particle system names, clears the open
project and the tree, and collects memory. The log stays for a composed project and for one opened to read.

## Projects shared without the game's assets

A project can't be shared with the game's assets in it (a repository mustn't hold the game's data), so it's shared with only its own
packages. Before such a project is read, the versions it needs are unpacked again from the user's own discs
(`ProjectManager.UnpackRetailAssetsIfMissingAsync`, [`RetailAssets`](../../TT%20Lab.Core/Project/RetailAssets.cs)):

- `RetailAssets.Of(projectFile, name, releases, mods)` works out what's needed. A version is needed when a file of the project's packages
  (not the project's own package file, which depends on every version) has a URI of that version's packages, or a package depends on
  one, and so is every version the project's mods install on. The result is a `Check` with a `Version` per platform (missing, required,
  its release) and a `Problem` when it can't be fixed (half of a version's packages there, the game's packages in folders named after
  the project).
- The folders of the game's files in the preferences are used without asking when they have what's needed (`RetailAssets.FromPreferences`
  and `Suffice`; only folders of the project's releases count, `WhyNotDisc` tells a folder of another release by its executable).
  Otherwise the host is asked (`IProjectHost.AskForRetailDiscsAsync` with a `RetailDiscsRequest`; TT Lab shows `RetailDiscsDialogue`
  naming the releases the project was made from). Declined, or with nobody to ask, the project doesn't open.
- `UnpackRetail` then makes the missing versions' packages like creation does. The project's own packages and its file stay, but for its
  disc folders and releases.

Prefabs of the chunks aren't made for an unpack like this; the Prefabs panel's *From the chunks* makes them. Each unpacked package gets
`assets/<package>/retail.manifest` (`RetailManifest`: gzipped JSON of the unpack format, the package and every file's path, length and
SHA-256). `RetailManifest.VerifyAsync` lists the files `Changed`, `Extra` and `Missing` since, which tells whether the game's packages
were edited in place (legacy mode) and gates exporting mods (`RetailState`). It hashes the files synchronously in a parallel loop on
purpose: hashing through async reads tells an attached debugger of a cross-thread dependency at every step, and under a debugger that
stalls the process for minutes.

## Both versions in one project

The PS2 and Xbox versions' assets share game IDs, so lookups by ID have to know which version is asking.

- **A package is the version of its first dependency** (`Project.GetPlatform(package)` follows first dependencies to one of the game's
  packages; PS2 when it finds none). `Project.VersionOf(asset)` is the version of the asset's *home* package.
- **ID lookups** (`AssetManager.GetUriByTwinId<T>(requester, id, layoutId)`) only match assets of the requester's home package and the
  packages it depends on (then the ones depending on it, then, for what the project keeps of the game's assets, the project's package of
  the same version), its own version's first. Code scanning every asset of a type for an import uses `GetRelatedAssetsOf<T>(package)`.
- **Version-bound kinds**: a package can depend on the other version's packages to use their assets (a PS2 model's texture in an Xbox
  mod), but never for game objects, their instances and behaviours (`AssetVersions.IsVersionBound`): some behaviour commands differ
  between the versions, and what runs them has to be of the version playing them. A link to the other version's one is shown with the
  reason (`AssetVersions.WhyNotUsableBy`), a paste refuses it and the build refuses it in a chunk.
- **Home packages** ([`HomePackages`](../../TT%20Lab.Core/Assets/HomePackages.cs)): what the project adds to one of the game's chunks
  is an asset of the project's package with `Extends` naming the game's package it extends. `asset.HomePackage()` is `Extends ?? Package`,
  and it's what versions, ID lookups, scopes and `LevelChunk.Owns` go by.
- **Reused texture IDs**: the game reuses texture IDs for other pictures in other chunks' sceneries, so among the assets with an ID the
  lookup takes the requester's own folder (`AdditionalPath`) first, then the package's shared ones, then another chunk's, in URI order.
- **Circular dependencies** are allowed: every walk over the dependencies keeps what it visited (`DependsOn`, `GetPlatform`, the scopes).

## Folders named in another case

Assets find their files by their URIs, and the global packages' URIs name the startup folder twice: `Startup` (the disc's files, the disc's
case) and `startup` (the default chunk and its assets, the chunk's lower-case path). Windows keeps one folder for both, Linux two.
[`DirectoryCase`](../../TT%20Lab.Core/Util/DirectoryCase.cs) makes both work:

- `DirectoryCase.Resolve` gives a path whose directories are named as the file system names them: a directory that isn't there takes the
  name of one named alike, the exact name first. `SerializableAsset.LoadPath` (and so `FullPath` and `FullDataPath`) goes through it.
  Each directory is asked of the file system once and remembered until the open project changes (`DirectoryCase.Forget`, called by
  `ProjectContext.Set`).
- `DirectoryCase.Create` looks a directory up and makes it under one lock, so assets written in parallel don't make a folder of each
  case and split an asset's data from its metadata.
- Creating a project makes the default chunk's folder first (`Project.MakeStartupFolder`), so new projects have one `Startup` folder.
- Chunk paths (`AdditionalPath`, instances' `Chunk`) keep the separators of the system they were made on; everything that reads them
  accepts both (`Project.LevelFoldersOf`, chunk links, the level select, the scenery's own path). `TwinChunkLink` always writes
  backslashes, the game's separator.

`StartupFolderTests` covers it.

## Project versions and migration

`Project.CURRENT_VERSION` ("2.0.0") is the only project version `Project.Deserialize` reads. TT Lab 2.0.0 broke with 1.x without a
migration: a 1.x project is refused with a message saying to create it again from the game's files. The model files' format
(`TlmFile.FormatVersion`, 2) and the Blender link's protocol changed with it, so TT Lab and the add-on it ships with only work with each
other.

The migration framework stays for later 2.x versions ([`ProjectMigration`](../../TT%20Lab.Core/Project/Migration/ProjectMigration.cs)),
without steps (`ProjectMigration.Steps`, which tests replace with their own):

1. Opening a project of a version a step starts from asks first (`IProjectHost.AskToMigrateAsync`, TT Lab's `MigrationDialogue`).
   Declined, or with nobody to ask, the project stays as it is and doesn't open.
2. One step runs per version. Every file a step changes is backed up into `migration_backup_<version>_<time>.zip` before it's written.
3. The `.tson`'s version is written last, and every step leaves alone what it already did, so a migration that stopped runs again.
4. What the user has to do afterwards is the result's `MigrationResult.Notes`, told once it's done (`IProjectHost.TellMigrated`,
   `ProjectManager.MigrationSummary`: the first six, the log has all of them).

> **Rule:** once 2.0.0 is released, a change that breaks how projects store their assets bumps `CURRENT_VERSION` and adds the step that
> brings projects of the version before to it. Renames and format changes keep no readers for what projects stored before: the step
> converts the files.

## A composed project

`ProjectManager.OpenComposed(ProjectComposition)` opens a project put together in memory: the game's packages of an unpack elsewhere
(`RetailRoot`), mods' folders and an install package depending on them all (`ProjectComposition.InstallPackageName`). The ModManager
installs mods this way. It's opened without migration, the retail check, the tree watcher or `ProjectReady`; every package is
read-only and nothing of it is written (`Serialize` throws); its build goes into its `Location`. See [mods](mods.md).

## The current directory

Creating, opening and saving the project still call `Directory.SetCurrentDirectory`, and a lot of older code is relative to the current
directory. Everything that runs in parallel resolves absolute paths and leaves the current directory alone: loading and saving asset data,
`SerializableAsset.Delete`, package and chunk serialization, new folders (`AssetDataFactory.CreateFolderData`) and the whole build (global
files through `IAsset.ExportToFile(factory, directory)`, `ResolveGlobalAssets` handing each folder's absolute directory down). That's what
lets a chunk be saved while a build runs (`BuildDirectoryTests`).

> **Rule:** never change the current directory from code that a build or project creation can run in parallel with. Pass absolute paths
> (`ProjectPath`, `SerializableAsset.FullPath`/`FullDataPath`, `SerializableAsset.PackageRootOf`) instead.

## Rules and pitfalls

- **Use `ProjectPath`**, not `Path`/`Name`: a project cloned under another folder name isn't at `Path/Name`.
- **`Import` reads metadata only** and never touches the current directory (see [Unpacking](#unpacking-a-disc)).
- **Bump `RetailUnpack.FormatVersion`** when you change what unpacking writes.
- **Keep the Xbox files' order**: the first chunk an item is found in gets its asset.
- **Don't keep `ProjectContext.Current`** in fields; read it when needed.
- **Report opening failures as `ProjectException`s** with a message for the user; nothing observes the opening task.
- **Hash files synchronously** in parallel loops where a debugger may be attached (see `RetailManifest`).

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Projects/ProjectManagerTests` | Opening projects headless |
| `TT Lab.Core.Tests/Projects/RetailUnpackTests` | `UnpackRetail` on a `FakeDisc`, cancel and failure taking the packages out |
| `TT Lab.Core.Tests/Projects/ReleaseRecordTests` | Release records, `RetailReleases` |
| `TT Lab.Core.Tests/Projects/RetailManifestTests` | `retail.manifest` |
| `TT Lab.Core.Tests/Projects/VariantMergeTests` | Merging variants into chunk overrides |
| `TT Lab.Core.Tests/Assets/HomePackageTests` | Home packages, scopes of what the project adds |
| `TT Lab.Core.Tests/Build/BuildDirectoryTests` | Builds and saves leaving the current directory alone |
| `TT Lab.Tests/Projects/RetailAssetsTests` | Shared projects, rebasing a moved project's disc folders |
| `TT Lab.Tests/Projects/RetailPackagesTests` | The fixed package names |
| `TT Lab.Tests/Projects/StartupFolderTests` | Folders named in another case |
| `TT Lab.Tests/Projects/ProjectMigrationTests` | 1.x refused, the migration framework with test steps |
| `TT Lab.Tests/Assets/AssetVersionsTests` | Both versions in one project, circular dependencies |

## See also

- [Assets](assets.md), [chunks](chunks.md), [overrides and mod layers](overrides-and-mod-layers.md)
- [Building](building.md), [discs and patching](discs-and-patching.md), [mods](mods.md)
- [Files and chunks of the game](../game-reference/files-and-chunks.md)
- [The project tree](../editor/project-tree.md) (the tree the manager builds)

# The PC package (TT Lab.Pc)

There's a handwritten PC port of Crash Twinsanity. It doesn't read the PS2 disc: it reads a **resource package**
(`Resources.zip`, plain JSON, PNG, WAV and TT Lab model files) and **level files**, both made by TT Lab from an open
project's PS2 version. The format itself, written for the port's author, is [`PC_FORMAT.md`](../../PC_FORMAT.md); this
page describes the code that writes it: `TT Lab.Pc`, the library the converter and the ModManager's PC port target use.

Read it before changing `TT Lab.Pc`, adding an asset type (which needs a PC kind), or changing what a build writes into
a chunk (the package must stay what a build would put in).

## Where in the code

| File / type | What it does |
|---|---|
| [`PcPackager.cs`](../../TT%20Lab.Pc/PcPackager.cs) and its partial files (`.Assets`, `.Contents`, `.Index`, `.Levels`, `.Objects`, `.Sceneries`, `.Sounds`) | Making a package of a project |
| [`PcPackage.cs`](../../TT%20Lab.Pc/PcPackage.cs) | `PcPackageSource` (what it's made of), `PcPackage` (what's made), `PcProgress` |
| [`PcFormat.cs`](../../TT%20Lab.Pc/PcFormat.cs) | File names and the format number (`Number` = 2), reserved package names |
| [`PcKinds.cs`](../../TT%20Lab.Pc/PcKinds.cs) | Which PC kind each asset type becomes |
| [`Packaging/`](../../TT%20Lab.Pc/Packaging/) | `ContentStore`, `ResourceZip`, `PackageIndex`, `PackagePaths`, `PackageBase`, `Crc32` |
| [`Documents/`](../../TT%20Lab.Pc/Documents/) | JSON, model, picture and sound documents; WAV files |
| [`Levels/`](../../TT%20Lab.Pc/Levels/) | `LevelSource` (a chunk and what it's made of), `LevelDocuments` (a level's own file) |
| [`Tables/`](../../TT%20Lab.Pc/Tables/) | `GameTables`, `ExecutableData`: tables read from the game's executable |
| [`Mods/`](../../TT%20Lab.Pc/Mods/) | `PcTarget` (the install target), `ConvertedGame`, `ModsPackage`, `LeftOut` |
| [`Project/Project.Listing.cs`](../../TT%20Lab.Core/Project/Project.Listing.cs), [`Project/Build/ChunkListing.cs`](../../TT%20Lab.Core/Project/Build/ChunkListing.cs), [`Assets/Factory/ChunkLister.cs`](../../TT%20Lab.Core/Assets/Factory/ChunkLister.cs) | In the core: what a level has, by the build's own resolution |

`TT Lab.Pc` is internal, references TT Lab.Core alone, and has namespace `TT_Lab.Pc`.

## Making a package

`PcPackager.Make(PcPackageSource, MemoryGate, progress, cancel)` → `PcPackage`. The caller opens the project and puts the
build's IDs on the flow around the call (`ModIds.Remap(project, PS2).Use()`), so colliding mod assets get the IDs a build
would give them.

`PcPackageSource` has the `Project`, the build `Factory` (one for the whole package, for compiling bytecode), a
`SpoolFile`, the `ReleaseId`, the `Tables` (`Tables.json`, read from the executable) and an optional `Base` (a package
this one goes over).

Nothing of the project is written: every asset is read in an `AssetDataScope { IsDryRead = true }`, in parallel through
the memory gate (`ForEach`). A problem with one asset is recorded and the others go on.

```mermaid
flowchart TD
    find["FindAssets, ListLevels<br/>(Project.ListChunk per chunk)"] --> read["ReadFrontEnd, ReadModels, TakeDefaults,<br/>ReadMaterials, LeaveOutPictureParts, TellUntaken"]
    read --> kinds["Make, kind by kind, in link order:<br/>Textures, Sounds, Materials, DiscFiles, Surfaces,<br/>Models, Sceneries, Scripts, Objects, other documents,<br/>raw items, cutscenes"]
    kinds --> levels["MakeLevels"]
    levels --> finish["Finish: index, every link checked"]
    finish --> pkg["PcPackage: entries in a ContentStore,<br/>levels, problems, warnings"]
```

### What a level has

`Project.ListChunk(chunk, factory)` (in the core) runs the **build's own resolution** of the chunk with
`ChunkResolution.Lister` set: models, sounds, pictures and sceneries are leaves nothing is read of, and nothing is
exported. So a level's listing (`ChunkListing`: its assets and starters) is exactly what a build puts into the chunk.
This was checked against the PAL disc: every kind's IDs, starters and languages of all 135 chunks.

### Which assets

`PcPackager.Assets` takes the packages a build takes levels of, in its order (the project package's dependencies and
that package, enabled, of the PS2 version), and whatever else the levels use (their listings and skies, their models'
materials, the materials' textures), whichever package it's in. A level is the first package's chunk at a path.

Problems: a chunk outside a levels folder or at a path that can't be a file's, a URI leading out of its package, an
asset that doesn't read, two files of the disc at one path.

### Contents

Every entry's content is stored once by its SHA-256 (`ContentStore`: deflated as it comes in, from any thread, into the
spool file). `ResourceZip` writes the package as a plain ZIP: entries sorted, one fixed time, stored entries (PNG, WAV)
aligned to 64 bytes so the port can map them, no ZIP64. **The same project is always the same bytes.**

### Versions of an asset

An asset is made as no level has it, then again for each level with values of its own (`LevelSource.Values`, through
`AssetOverrides.CreateView`, see [chunks.md](chunks.md)) and wherever what it links has another path in a level (a link
leads to what the level lists of that type and ID, `LevelSource.ItemOf`). This goes kind by kind in the order of what
links what, so a link's path is known by the time what has it is made: textures and sounds, materials, the disc's
files, surfaces, models, sceneries, scripts, objects, the rest, levels.

- **Objects** link each other, in circles too (`PcPackager.Objects`). An object in a level is its data there plus the
  objects it links, all the way down, so the levels' objects are put into classes that split while some of one link
  another class than the rest; a class is an entry. A link to what the level doesn't have is the asset's most common
  one.
- **The default chunk**: what it has, a level has the way the default chunk does (`LevelSource.TakeFrom`), because the
  game skips a level's copy of an ID it has loaded.
- **Materials**: a project's values of one the startup draws with are the level's own; the disc's versions share one ID;
  a model the default chunk has is drawn with its materials in every level.
- Left out of objects is what the PS2 packs its files by (`ReferencesResources`, `GraphsWithoutStarter`, the behaviour
  pack, which is an entry of its own).

### Spoken sounds

`PcPackager.Sounds`: the languages' assets of one ID (and variation) of a package are one sound with one link, named
alike in their languages' folders, each language its own entry whatever its samples. A level's own value of one is a
version of all languages. A release language it isn't spoken in is a warning. The front end's sounds are the startup's.

### Paths

`PackagePaths` and `EntryNames` give every entry its path:

- `<Kind>/<Name>` for the game's assets, whichever package they're in;
- textures, sound effects (not spoken ones) and materials share a path where their content is the same
  (`PcKinds.IsShared`); the others' paths are the asset's own;
- the path most levels have an asset at is its plain one; a version's takes its first level's name; names compare
  without case; what belongs next to an entry follows it (`AssetContent.Beside`: a graph's starter, a spoken sound's
  languages);
- scenery meshes and command packs by their content's hash; the disc's files at their disc path; other packages' at
  their URIs, with what Windows can't have in a name as `_`;
- a package named `Levels` or `Mods` is refused (`PcFormat.IsReserved`), because those are folders of the format.

### Documents

- **JSON entries** and levels' elements are the data's JSON (`JsonDocuments.DataOf`) with what a build works out as it
  writes it (`AbstractAssetData.WorkOutBuiltValues`: a link's object matrix and hulls, triggers' quaternions, a boss
  camera's other matrix, materials' shader types, particle counts, instance properties, an object's model slot). Links
  are paths (`JsonDocuments`, `ModelDocuments`); spoken sounds' links have `{language}`.
- **Models** are TT Lab's model files with materials (and collision surfaces) as package entries and Blender's
  bookkeeping left out (`ModelDocuments`).
- **Pictures** (`PictureDocuments`): a PSM, a PSF or a PTC is one PNG and one material, the right way up. Tiles are put
  together, icons laid out on `PsmLayout`'s sheet with their edges continued around them, a font's pages side by side
  with a box per character in the PNG's pixels. The first part's material stands for all of them when the others only
  differ in what the game doesn't read (parts that differ in more are a warning).
- **Sound effects** are WAVs at the rate the game plays them, with their loop in a sampler chunk (`SoundDocuments`,
  `WaveFiles`).
- **Sceneries** (`PcPackager.Sceneries`): every mesh a model file of its own named by its content; placements, the tree
  (`SceneryTree`, `BuildTree`), lights and fog in the level's file; the collision with `BvhBuilder`'s tree as arrays;
  the dynamic scenery's model files.

### Tables

`GameTables` reads the fog, movies, level titles, screen pictures and languages from the game's PS2 executable, found by
what they hold (each release has them elsewhere; PAL 1.01, NTSC 1.00 and 2.00). A table not found is left out with a
warning. They become `Tables.json`.

### The index

`PackageIndex` (`Index.json`) has every entry's kind, hash, size, IDs, URIs (with the levels it's their version in) and
levels, and every level's file. At the end every link is checked to lead somewhere; one that doesn't is a problem.

## A package over a base

With a `Base` (`PackageBase.Read` of an existing `Resources.zip`):

- what's the same keeps its path;
- what changed everywhere replaces its entry;
- what changed in some levels gets a path under `Mods/`;
- content the base has of a shared kind takes the base's path;
- what's as the base has it keeps its path however few levels have it, an object while what it links keeps its own
  (`HashesOf`).

This is how the ModManager's mods for the PC port are made small.

## Mods for the PC port

`PcTarget` is an `InstallTarget` ([mods.md](mods.md#installing)), PS2 only:

1. The output is the folder the converter converted the same release into (`ConvertedGame` reads its manifest and
   package; `WhyNot` says, in the player's words, why it can't take mods). It's never a package made of a project:
   mods go over the game itself.
2. The composed project's package is made over the folder's package (`PcPackager.Make` with `Base`, the same `Tables` so
   spoken sounds are named alike).
3. What differs is written as one `Mods.zip` next to the last one and moved over it, only while the folder still has
   the package it was made over (`CheckSame` by the index's hash).

`ModsPackage` is what `Mods.zip` has: `mod.json` (the mods in load order, the base's index hash, what's left out, the
index of what it has), then the changed and new entries and whole levels. `LeftOut` lists, a line each for the player,
what the port takes nothing of: engine changes, what plugins' build steps do (`BuildSteps.PluginsOf`), assets only
plugins know (`PcPackage.Unknown`) and models Blender wrote that TT Lab hasn't read (`PcPackage.Untaken`).

## Rules and pitfalls

- **The package is what a build would make.** Levels are listed by the build's own resolution and values a build works
  out are worked out here too (`WorkOutBuiltValues`). When you change what a build writes, check the PC package follows.
- **Deterministic output**: contents by hash, sorted entries, fixed times. Don't add anything time- or order-dependent.
- **Read-only**: dry-read scopes only; never save or write project files from here.
- **A new asset type needs a kind in `PcKinds`**: `PcKindTests` fails without one. A plugin's type is a warning, the port
  can't read what only a plugin knows.

## Tests

`TT Lab.Pc.Tests`: `PackageTests`, `PackageAssetTests`, `PackageContentTests`, `PackageFileTests`, `PackagePathTests`,
`PcKindTests`, `LevelTests`, `BuiltValueTests`, `PictureTests`, `SpokenSoundTests`, `GameTablesTests`, `DiscFileTests`,
`CutsceneEntryTests`, `OverlayTests`, `VersionTests`, `ConvertedGameTests`, `LeftOutTests`, `PcTargetTests`,
`PcInstallTests` (with `PackagedProject`). `TT Lab.Core.Tests/Build/ChunkListingTests`.

## See also

- [`PC_FORMAT.md`](../../PC_FORMAT.md): the format
- [apps/converter.md](../apps/converter.md): the converter, which writes packages of the game
- [apps/modmanager.md](../apps/modmanager.md): the PC port target in the ModManager
- [chunks.md](chunks.md), [ids.md](ids.md), [building.md](building.md)

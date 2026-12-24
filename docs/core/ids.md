# IDs

The game finds most of its items by 32-bit IDs, unique only among the items of a kind in one chunk: other chunks and the other version
reuse them. TT Lab never links by those IDs (assets link by [URI](assets.md#laburi-addresses)); it keeps each asset's game ID in
`IAsset.ID` and works out the ID the build writes, `ExportTwinID`. This page covers how: graphics IDs made of the data and kept equal to
the disc's while nothing changed, IDs made of URIs, the places of layout elements, the IDs new and duplicated assets get, and the IDs builds
give mods' assets that collide. Read it before you change how anything is built or how new assets are numbered.

Animation IDs are kept per OGI and given by the build in a table per version; they're described in
[skeletons and animations](../models/skeletons-and-animations.md).

## Where in the code

| File | What it does |
|---|---|
| [`Assets/SerializableAsset.cs`](../../TT%20Lab.Core/Assets/SerializableAsset.cs) | `ID`, `ExportTwinID`, `GetDataHash`, `HashOf`, `Fingerprint`, `SetIdFromDataHash`, `KeepsRetailId` |
| [`Assets/Factory/RetailIds.cs`](../../TT%20Lab.Core/Assets/Factory/RetailIds.cs) | The disc's IDs of graphics items, kept while they're made of what the disc's were |
| [`Assets/Factory/PartRecorder.cs`](../../TT%20Lab.Core/Assets/Factory/PartRecorder.cs) | Records the disc's IDs of the parts model files hold, when a project is made |
| [`Assets/Factory/LayoutIndexes.cs`](../../TT%20Lab.Core/Assets/Factory/LayoutIndexes.cs) | The places of a chunk's layout elements, the IDs the game finds them by |
| [`Services/Implementations/TwinIdGeneratorService.cs`](../../TT%20Lab.Core/Services/Implementations/TwinIdGeneratorService.cs), [`ServiceProviders/TwinIdGeneratorServiceProvider.cs`](../../TT%20Lab.Core/ServiceProviders/TwinIdGeneratorServiceProvider.cs) | IDs of new assets |
| [`Assets/AssetRelocation.Copy.cs`](../../TT%20Lab.Core/Assets/AssetRelocation.Copy.cs) (`IdAllocator`) | IDs of duplicates |
| [`Mods/ModIds.cs`](../../TT%20Lab.Core/Mods/ModIds.cs) | ID collisions between layers and the IDs builds give (`IdRemap`) |
| [`Assets/Factory/AnimationIds.cs`](../../TT%20Lab.Core/Assets/Factory/AnimationIds.cs) | Animation IDs (see [models](../models/skeletons-and-animations.md)) |

## What the build writes

`SerializableAsset.ExportTwinID` decides, and can depend on what's being built (read it only while building):

```mermaid
flowchart TD
    A["ExportTwinID"] --> G{"SetIdFromDataHash?<br/>(textures, materials, skies, models, ...)"}
    G -- yes --> V{"the chunk being built<br/>has a view of it?"}
    V -- yes --> VI["the view's ExportTwinID"]
    V -- no --> R{"RetailIds.IdOf:<br/>still made of the disc's item?"}
    R -- yes --> RI["the disc's ID"]
    R -- no --> H["GetDataHash()"]
    G -- no --> L{"LayoutIndexes.Current<br/>has a place for it?"}
    L -- yes --> LI["its place in the chunk"]
    L -- no --> M["IdRemap.BuildIdOf:<br/>a new ID for a colliding mod asset,<br/>else ID"]
```

## Graphics IDs

The game's tools made the IDs of textures, materials and the other graphics items out of something the files don't keep (byte-identical
materials have different IDs; within a scene the ID is linear in the name's last characters). No known hash reproduces them. So TT Lab
makes them of the data, and keeps the disc's while an item is still made of what the disc's was.

### IDs made of the data

Asset types that set `SetIdFromDataHash` get `GetDataHash()`: the CRC32 of the data file as saved, with a *salt* after it.

- **The salt** (`DataSalt`, from `HashSalt`): a PSM's parts (PTCs, their textures and materials) are salted with their URI
  (`PTCData`), and so is every material (`Material.DataSalt`): two materials of identical files would otherwise have one ID, and the parts
  drawing them, named after their materials' hashes, would become one part.
- **What is hashed**: the data file, whatever is loaded, so a build doesn't depend on what editors have open or on unsaved edits. Data
  with an override's values is the text of what its file and the layers' values make of it, read into data of its own
  (`AbstractAssetData.ReadLayered`). Data without a file of its own (internal assets, unsaved ones, chunks' views) is hashed as its
  `GetStringified()` text and the salt.
- **As the project's mod has it**: when the project has a mod manifest, a data file it renames is hashed as the mod's export writes it
  (`Mods/Export/ModNames`, `ModExporter.DataAsExported`), so a mod's new graphics get the same IDs in its author's build and its players'.
- **Cached** while the file's length and write time, the layers, the names and the salt stay; never for data with values, and not for a
  file written in the last 2 seconds (`AssetFileStamps.SameTickWindow`: file systems keep write times to their clock's tick).

`GetDataHash` can't tell some edits apart: the text hashed leaves out a shader's float params, custom blend values and animation, and has
linked textures by their own hashes.

### Keeping the disc's IDs

The disc's textures, materials and skies (`KeepsRetailId`) keep the game's ID while they're made of what the disc's were:

1. **Recording.** When a project is created, once the variants are merged, `RetailIds.Record` stores what each is made of in
   `IAsset.RetailFingerprints`: the asset's `Fingerprint()` (the data's `GetFingerprint()` plus `BuildSettings()`: a texture's function,
   format, mips, reserved memory and leftovers), the asset's and every chunk's view's, read from the files as a build reads them.
2. **Building.** `RetailIds.IdOf(asset)` gives the disc's ID when the asset's fingerprint is one recorded, but only the first item of an
   ID of its kind in each file built takes it (`RetailIds.Current`, a scope per file: a chunk's RM and SM apart, each global file). The game
   reuses texture IDs for other pictures in other chunks, and the disc has a texture of one ID in a chunk's RM and SM both.
3. Everything else gets its data's hash.

**Parts** kept in model files (an OGI's rigid models and the models they're made of, its skin and blend skin, a scenery's meshes, LODs and
dynamic scenery meshes, a sky's meshes) are made again whenever the file is read, without IDs. So creation records the disc's IDs of what
they're made of in their owner while it writes the owner ([`PartRecorder`](../../TT%20Lab.Core/Assets/Factory/PartRecorder.cs) from
`CreationWriter.Write`, `IAsset.RetailPartIds`: kind and fingerprint to the IDs). A part two owners share is recorded with the first
owner; `PartRecorder.FinishVersion` gives the second the IDs its version recorded of the same, written into its owner's file
(`RetailIds.WriteInto`). A build gives a part one of its owner's IDs (`InternalOwner` up to the asset) for what it's made of. The disc has
parts made of the same under IDs of their own (a scenery's models); each takes one nothing in the file took yet, then they share one.

The meshes of `Default.rm2` are found by the game's code by their IDs, so they always keep `ID` (`SerializableAsset.PostResolveResources`).
A duplicate given an ID of its own drops its recorded fingerprints and part IDs: it's no item of the disc's. (A chunk's contents keep
their IDs when the chunk is copied, and their records with them.)

## IDs from URIs

Packages, chunks and the game's files outside chunks (text files, fonts, PSMs, PTCs, the save icon, the front end's sounds, cutscenes)
have no ID of the game's. Theirs is `SerializableAsset.HashOf(URI)`: the CRC32 of the URI's UTF-8 text, set wherever the URI is made
(`Package.RegenerateUri`, `LevelChunk.RegenerateUri`, `GlobalAsset.RegenerateUri`, `Cutscene`). Unpacking the game again gives them the same
IDs. Moving or renaming one gives it its new URI's, which no build reads. Folders keep random IDs; they're never written.

> **Rule:** never use `string.GetHashCode` for anything stored or built: .NET seeds it anew in every process.

## Layout indexes

The game numbers a layout's elements of a kind in the order it reads them, which is the order of their IDs, and an element's references
are those places. An element taken out (a gap in the IDs) would make every reference past it point at the next one. So building a chunk
gives each layout element its place among the chunk's elements of its kind and layout
([`LayoutIndexes`](../../TT%20Lab.Core/Assets/Factory/LayoutIndexes.cs), the decompilation's `instancesection.cpp`): `ExportTwinID` while
the chunk's `LayoutIndexes.Current` is in use, the stored `ID` outside a build.

| Reference | How the game finds it | Member |
|---|---|---|
| An instance from an instance, trigger or camera | Among its own layout's instances | `InstanceReference(fromLayout, instance)` |
| A position | One list per chunk, the layouts' after each other: the chunk's own layouts (0-2 and 7) from the list's start, the others past the positions of the last own layout before them that has any | `PositionReference` |
| A path | From the start of the chunk's list | `PathReference` |
| An AI path's positions | In the chunk's one AI layout (every layout with AI data makes the table anew; the game keeps the last) | `AiLayouts` |

The build refuses what the game can't find (retail never crosses a layout). Every chunk's collision finds the default chunk's surfaces by
ID, so those are numbered without gaps (`CollisionSurfaceData.CheckPlace`; making a surface fills the lowest gap, and they can't be taken
out). What the game does with layouts is in [objects and instances](../game-reference/objects-and-instances.md).

## IDs of new assets

New assets get IDs from a generator ([`TwinIdGeneratorServiceProvider`](../../TT%20Lab.Core/ServiceProviders/TwinIdGeneratorServiceProvider.cs)):

| Kind | Generator | ID |
|---|---|---|
| Objects, OGIs, sounds (one sequence for all languages), command sequences, graphics | `TwinIdGeneratorService<T>` | The lowest free among assets of the type, from 1 |
| Behaviour graphs | `TwinIdGeneratorServiceBehaviour` | The lowest free odd one: a graph's starter has the ID before it |
| Folders, packages, chunks | `TwinIdGeneratorServiceFolder` | Random; packages and chunks then get their URI's hash |
| A chunk's layout elements | `GetGeneratorForChunk(type, chunk, layout)` → `TwinIdGeneratorServiceInstance` | The lowest free from 0 among the kind's elements of that layout, chunk path and home package (the PS2 and Xbox chunks of a path are numbered apart; what the project added to a game's chunk is numbered with the game's; taken-out elements keep theirs) |
| A plugin's type | `GetGenerator(type)` | The lowest free among its assets |

Graphics' stored IDs matter little: the build gives them their data's hash. **Duplicates** get the lowest free IDs of their kind from the
duplication's own `IdAllocator` (graphs odd ones; a sound's languages are one kind), packages, chunks and the game's global files their
URI's hash.

## IDs of mods' assets

When a project depends on mods, a mod's asset can share an ID with the game's, another mod's or the project's assets of a kind the game
finds by ID (`ModIds`: objects, behaviours, command sequences, models, sounds, the default chunk's collision surfaces). A project without
mods has no collisions: TT Lab gives its own new assets IDs nothing has.

Builds don't refuse these; they give the later layers' assets other IDs, in memory:

- `ModIds.FindCollisions(project)`: every ID of a kind and version shared by assets of different layers where one is a mod's, in the order
  of the kinds, then by version and ID, each one's assets by URI.
- `ModIds.NewIds(project)`: each collision's layers in load order (the game's keep theirs, then the mods' as their layers apply, the
  project's last); every later layer's assets of the ID get one new ID, the lowest free of the kind and version (from 1; a collision
  surface's from 0, its place among the default chunk's; a behaviour's odd with its starter's ID free too, and neither a command
  sequence's pack). The result is the same every time for the same project. Each `GivenId` has a `Description` for the user.
- `ModIds.Remap(project, version)` makes the `IdRemap` a build uses (`IdRemap.Use()`); `IdRemap.BuildIdOf(asset)` is what `ExportTwinID`
  falls back on.

The ModManager's conflict list shows them as "New ID" rows ([mods](mods.md)).

## Rules and pitfalls

- **Never link by ID.** IDs are reused; links are URIs.
- **Read `ExportTwinID` only while building**: outside a build it's the stored ID or the data hash.
- **Use the lookups that record** (`AssetManager.GetUriByTwinId`, `GetAsset`) to find what an ID refers to during a build, so the build
  cache sees the dependency.
- **Number new layout elements with `GetGeneratorForChunk`**, never with the type's generator: the game finds them by place.
- **Hashes are CRC32 of stable text or bytes**, never `GetHashCode`.
- **Change what a type hashes** (its `GetStringified`, `GetFingerprint`, `BuildSettings`) only knowingly: it changes every built ID of the
  kind and breaks retail IDs of existing projects.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Projects/PartRecorderTests` | Recording parts' IDs, independent of the order of parallel writes |
| `TT Lab.Tests/Assets/IdFromUriTests` | IDs of packages, chunks and global files |
| `TT Lab.Tests/Projects/RetailPackagesTests` | The game's packages' fixed URIs and IDs |
| `TT Lab.Core.Tests/Mods/ModIdsTests`, `TT Lab.Core.Tests/Projects/ModLayersTests` | ID collisions between layers and the IDs builds give |
| `TT Lab.Core.Tests/Mods/ModExportRoundTripTests` | A mod's new graphics having the IDs its author's build gives them |

## See also

- [Building](building.md), [the build cache](building.md)
- [Chunks](chunks.md#layouts), [objects and instances](../game-reference/objects-and-instances.md)
- [Skeletons and animations](../models/skeletons-and-animations.md) (animation IDs)
- [Mods](mods.md)

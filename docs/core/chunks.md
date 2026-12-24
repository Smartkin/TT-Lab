# Chunks

A chunk is one of the game's level files: a resource file (`.rm2` on PS2, `.rmx` on Xbox) and, for a level, a scenery file (`.sm2`,
`.smx`). In TT Lab a chunk is a [`LevelChunk`](../../TT%20Lab.Core/Assets/LevelChunk.cs) asset that lists its resources, keeps its layouts'
instances in one JSON file, and keeps its own values of the assets it shares with other chunks as *chunk overrides*. This page covers the
chunk asset, its layouts, its file, chunk overrides and the views built from them, how unpacking turns chunks' variants into overrides,
what a chunk holds when it's built, and raw items. What the game itself does with chunks is in
[files and chunks](../game-reference/files-and-chunks.md).

## Where in the code

| File | What it does |
|---|---|
| [`Assets/LevelChunk.cs`](../../TT%20Lab.Core/Assets/LevelChunk.cs) | The chunk asset: `ChunkResources`, `ItemVersions`, `Overrides`, `Skydome`, ownership |
| [`Assets/Instance/ChunkLayouts.cs`](../../TT%20Lab.Core/Assets/Instance/ChunkLayouts.cs) | The names TT Lab gives the game's eight layouts |
| [`Assets/Instance/SerializableInstance.cs`](../../TT%20Lab.Core/Assets/Instance/SerializableInstance.cs) | Base of a layout's instances; `IsEmbedded` and the paths of one kept in its chunk's file |
| [`Assets/Chunks/ChunkDocument.cs`](../../TT%20Lab.Core/Assets/Chunks/ChunkDocument.cs) | A chunk's JSON file taken apart and put together as text; `ChunkElements` (what's kept there) |
| [`Assets/Chunks/ChunkJsonFile.cs`](../../TT%20Lab.Core/Assets/Chunks/ChunkJsonFile.cs) | One chunk file's document, `ChunkFiles` (the project's), `ChunkWriteBatch` |
| [`Assets/Chunks/EmbeddedAssets.cs`](../../TT%20Lab.Core/Assets/Chunks/EmbeddedAssets.cs) | The seam between assets and chunk files |
| [`Assets/AssetOverride.cs`](../../TT%20Lab.Core/Assets/AssetOverride.cs), [`AssetOverrides.cs`](../../TT%20Lab.Core/Assets/AssetOverrides.cs) | A chunk's own values of a shared asset, by JSON path; views |
| [`Assets/ChunkOverrideSession.cs`](../../TT%20Lab.Core/Assets/ChunkOverrideSession.cs) | A chunk document's editing of what it shares |
| [`Assets/Factory/ChunkOverrides.cs`](../../TT%20Lab.Core/Assets/Factory/ChunkOverrides.cs) | The views a chunk's build uses |
| [`Project/VariantMerger.cs`](../../TT%20Lab.Core/Project/VariantMerger.cs) | Turns unpacked variants into chunk overrides |
| [`Assets/Factory/ScriptChunkResources.cs`](../../TT%20Lab.Core/Assets/Factory/ScriptChunkResources.cs), [`StartedGraphs.cs`](../../TT%20Lab.Core/Assets/Factory/StartedGraphs.cs) | What scripts bring into a chunk being built |
| [`Assets/Raw/`](../../TT%20Lab.Core/Assets/Raw/), [`AssetData/RawItemData.cs`](../../TT%20Lab.Core/AssetData/RawItemData.cs), [`AssetResolvers/RawItemResolver.cs`](../../TT%20Lab.Core/AssetResolvers/RawItemResolver.cs) | Raw items: what TwinTech doesn't read |
| [`Assets/Factory/ChunkSlots.cs`](../../TT%20Lab.Core/Assets/Factory/ChunkSlots.cs) | Where an item is in a chunk's files (`ChunkSlot`, `ChunkFile`) |

## The chunk asset

| Member | What it is |
|---|---|
| `AdditionalPath` | The chunk's path in its package (`levels/earth/hub/beach`), with the separators of the system it was made on |
| `ChunkResources` | The URIs of what the chunk has, in order: its layouts' instances, its scenery, links and particles, its raw items, plugins' kinds. Building resolves each into the chunk's files. Change it through the chunk's scene, never directly |
| `ItemVersions` | The chunk's own versions of objects, sounds and OGIs that differ between chunks (see [variants](#variants-and-how-they-become-overrides)) |
| `Overrides` | The chunk's own values of assets it shares ([chunk overrides](#chunk-overrides)) |
| `Skydome` | The sky the chunk draws first, `LabURI.Empty` for none |

- `IsGlobalDefaultChunk`: a version's default chunk (`Startup\Default`, in a global package). The game reads it as it boots and keeps
  it; it has no scenery file, and what it has is every level's (crates, wumpa fruit, collision surfaces). It can't be deleted.
- `LevelChunk.IsDefaultChunk(package, path)`: the same, known without the chunk or the open project.
- `Owns(asset)`: the asset's `Chunk` is the chunk's path and its home package is the chunk's (what the project added to a game's chunk
  is the chunk's, the other version's chunk at the same path isn't). `LevelChunk.Owning(asset)` finds a resource's chunk.
- `KeepsElements`: whether its file keeps its resources' elements (every level chunk, not a default chunk).
- `GetChunkFolder()`: the tree's folder of the chunk, named alike whatever the case ([folders named in another case](projects.md#folders-named-in-another-case)).

## Layouts

Every instance of a chunk belongs to one of its 8 layouts (`LayoutID`, part of its URI and folder:
`.../Trigger/Layout_0/Trigger 0`). The game doesn't name them;
[`ChunkLayouts`](../../TT%20Lab.Core/Assets/Instance/ChunkLayouts.cs) names them after what retail chunks keep in each.

| ID | Name | What retail chunks keep there |
|---|---|---|
| 0 | Main | Actors, triggers, positions and paths, used by nearly every chunk |
| 1 | Extra cameras | Cameras besides the ones in layout 4, all path cameras |
| 2 | Extra crates | Crates and wumpa fruit besides layout 5's, a few cavern chunks |
| 3 | Extra actors | Chickens, rats, butterflies, seagulls, some chase and set-piece actors |
| 4 | Cameras | Cameras of most chunks |
| 5 | Crates | Crates, wumpa fruit and gems |
| 6 | AI navigation | AI positions and AI paths |
| 7 | Collision surfaces | Only the default chunk's collision surfaces (`ChunkLayouts.CollisionSurfaces`) |

How the game numbers and finds a layout's elements, and what that means for the IDs a build writes, is in [IDs](ids.md#layout-indexes).

## A chunk's file

A level chunk keeps its layouts' instances (`ObjectInstance`, `Trigger`, `Camera`, `Position`, `Path`, `AiPosition`, `AiPath`), its
`ChunkLinks` and its `Particles` in its own `<chunk>.json` (`ChunkElements` lists the kinds and their order). They'd otherwise be tens of
thousands of small files. Its `Scenery` (`.json` and `.tlm`), its textures and materials, raw items, plugins' kinds, and a version's
default chunk with everything in it keep files of their own.

These are still assets in memory, of the same classes, URIs, `LayoutID`, `Chunk` and `GetData()`: nothing above the storage needs to know
where an asset is kept. `SerializableAsset.IsEmbedded` says one is kept in its chunk's file (`SerializableInstance`: a kind of
`ChunkElements`, `Chunk` set, not internal, not of a default chunk). Then its `MetadataFile` and `FullDataPath` are the chunk's file and
its `FullPath` the chunk's folder. Code that needs an asset's metadata file uses `IAsset.MetadataFile`, never
`Path.Combine(asset.FullPath, $"{asset.Name}.json")`.

### The file's shape

```json
{
  "Type": "TT_Lab.Assets.LevelChunk",
  "...": "the chunk's own metadata, ChunkResources reduced to what has files of its own",
  "ChunkLinks": { "Name": "...", "ID": 0, "Data": { "...": "what its .data file would hold" } },
  "Particles": { "Name": "...", "ID": 0, "Data": { } },
  "Layouts": [
    {
      "Layout": 0,
      "Trigger": [ { "Name": "Trigger 0", "ID": 0, "Data": { } } ],
      "ObjectInstance": [ ]
    }
  ]
}
```

An element has `Alias` only when it isn't its `Name`, `Parameters` only with any, `Variation` when it has one, `LayoutID` when the
inspector moved it to another layout (its URI keeps the layout it was made in), and `TakenOut` when the chunk owns it without listing it
([taken out](overrides-and-mod-layers.md#adding-to-and-taking-out-of-the-games-chunks)). `References` isn't stored:
`EmbeddedAssets.ReferencesIn` works it out of the data's links as it's read. In memory `LevelChunk.ChunkResources` stays the full list:
reading puts the file's elements after its own list in the file's order (scenery first, then links, particles, layouts), writing takes
them out (`ChunkDocument.TakeSavedChunk`).

### Reading and writing

- **Text, not a JSON tree.** [`ChunkDocument`](../../TT%20Lab.Core/Assets/Chunks/ChunkDocument.cs) parses the file into its head and its
  elements and keeps each element's `Parameters` and `Data` as the text the file has. Only what's saved changes, so saving twice writes
  the same bytes and floats keep their text (`1E+10` would become `10000000000.0` after a trip through a double). Indented, LF, written
  whole through `AtomicFile`, and nothing is written when the text is what the file has.
- **One document per file.** [`ChunkJsonFile`](../../TT%20Lab.Core/Assets/Chunks/ChunkJsonFile.cs) is a file's document (`Contents`,
  `Find`, `Put`, `Remove`, `SaveChunk`, `Flush`, `Forget`), with a lock so builds can read elements while other chunks are written. The
  project's `IProject.ChunkFiles` (`At(path)`) holds parsed documents weakly, all but the last 32 read, and reads a file again by its stamp;
  `ChunkFiles.Elsewhere(path)` reads one of no project (a fresh unpack's).
- **Batches.** [`ChunkWriteBatch`](../../TT%20Lab.Core/Assets/Chunks/ChunkJsonFile.cs) (an `AsyncLocal`, which `Parallel.ForEach` takes
  along) writes what's saved on the flow once, when it ends: chunk files and chunk overrides. Saving a chunk, `Project.Serialize`,
  `DocumentViewModel.Save`, creation, making and deleting chunks, taking out, Replace everywhere, copying and moving use one. A save outside
  a batch writes at once. Pending documents are read as they are.
- **Failures.** An asset that doesn't serialize leaves the file as it was; a write that fails stays waiting, and the next save of the file
  writes it.
- **Never headless.** A file is never written without the chunk's metadata (it wouldn't open: "it names no asset type"). A chunk's first
  write has it (`ChunkDocument.HasHead`): `AssetFactory.CreateAsset` makes a chunk in a batch, and `EmbeddedAssets.Save` of an asset whose
  chunk has no file yet saves the chunk first. What's saved into a file that's gone with no chunk to go with it is dropped with a warning.
- **The seam.** [`EmbeddedAssets`](../../TT%20Lab.Core/Assets/Chunks/EmbeddedAssets.cs) (`Has`, `DataOf`, `MetadataOf`, `Save`,
  `SaveDataText`, `Copy`, `Remove`, `FollowFiles`) is the only code that reads or writes elements. `FollowFiles` reads a chunk file another
  program wrote again with what it keeps.
- **Links** are JSON strings in a chunk's file like in any `.data` file; moving and merging variants rewrite the file as a whole.
  `AssetFiles.DataTextOf` is an asset's data text; a link's spans of an embedded holder are in that text.

### Refused shapes

Shapes no released TT Lab wrote aren't migrated. A layout instance with a `.json` of its own (`AssetFiles.RefuseOwnFile`) or an
`.override` of format 1 (`OverrideFile.Parse`) refuses the project with a message saying to create it again, before the game's packages
are unpacked for a shared project.

The project's overrides of a game's chunk are one file per chunk and layer too: see
[the override store](overrides-and-mod-layers.md#chunks-in-the-override-store).

## Chunk overrides

The game has many items that several chunks share under one ID but with slightly different values (a level's version of a startup object,
a material in another render bucket). Rather than keeping a copy per chunk, a chunk keeps *its own values* of the assets it shares
(`LevelChunk.Overrides`, a list of [`AssetOverride`](../../TT%20Lab.Core/Assets/AssetOverride.cs)): the asset's URI and a sorted map of
JSON paths to values.

- **What can have chunk values** ([`AssetOverrides`](../../TT%20Lab.Core/Assets/AssetOverrides.cs)): the asset's metadata without what
  makes it an asset of the project (its type, names, alias, URI, package, ID, chunk, layout, references, variation), and its data under
  `AssetData` when the data is kept as JSON the default way (`AssetOverrides.CanOverrideData`: the data class doesn't override
  `LoadInternal` or `SaveInternal`). Models, pictures, sounds and code can't have a chunk's own values; only their metadata can.
- **`[NoChunkOverrides]`** on data (objects' names: the game only goes by IDs) leaves it out of views and overrides.
- **Paths** are Newtonsoft paths walked a segment at a time; `AssetOverrides.Segments` reads quoted names with escapes.

### Views

A *view* is a copy of the shared asset with the chunk's values applied, with the asset's URI and data file
(`AssetOverrides.CreateView`). Views never save themselves (`Serialize` returns at once for an asset with an `OverriddenAsset`).

- **Building** a chunk exports its overridden assets as views ([`ChunkOverrides`](../../TT%20Lab.Core/Assets/Factory/ChunkOverrides.cs),
  active on the chunk's flow through `Use()`). A view is made once per chunk, because the chunk's resolution tells assets apart by their
  object.
- **Editing.** A chunk's document edits the assets it shares through its views
  ([`ChunkOverrideSession`](../../TT%20Lab.Core/Assets/ChunkOverrideSession.cs), the property graph's `Overrides`). Saving turns what they
  differ in into the chunk's overrides; a view's own values are what still differs from the asset (`GetOwnValues`). The chunk's own
  assets (its resources, instances, what's in its folder) are edited as they are; data without values of its own is the asset's, edited
  for every chunk.
- **Following the asset.** What another editor changes in the asset, the open chunks' views take wherever the chunk has no value of its
  own (`ChunkOverrideSession.Follow`, set in place by `AssetOverrides.Take`, so the chunk's nodes keep showing the view's objects). That's
  not a step of the chunk's history and nothing it saves. `Share(view, path)` puts a value back to the shared one.
- **Deleting** an asset fixes the values of chunks' overrides that link to it the way the asset's own would be
  (`LevelChunk.FixOverrideValues`).

The inspector shows a chunk's own values with blue names and lets them be put back or shared
([inspector](../editor/inspector.md)).

```mermaid
flowchart LR
    A["Shared asset<br/>(one file)"] --> V1["Chunk A's view<br/>(asset + A's values)"]
    A --> V2["Chunk B's view<br/>(asset + B's values)"]
    O1["A.Overrides[asset]"] --> V1
    O2["B.Overrides[asset]"] --> V2
    V1 -- "save: what differs" --> O1
    V1 -- "build A" --> F1["A's .rm2"]
    V2 -- "build B" --> F2["B's .rm2"]
```

Chunk overrides are not the same thing as [package overrides](overrides-and-mod-layers.md): those are what a *project* changes of the
game's assets, kept in its own package. A game's chunk's own values are part of that chunk's document, so the project changing them goes
into the project's override of the chunk.

## Variants and how they become overrides

When a disc is unpacked, an item with the ID of an item already resolved but other content becomes a *variant* for each chunk after the
first (`Variation` is the chunk's path with `_` for separators; `GetUriByTwinId` finds the requester chunk's variants first). Then
[`VariantMerger.Merge`](../../TT%20Lab.Core/Project/VariantMerger.cs) turns every variant that only differs in values into an override of
the first chunk's asset, for every chunk using the variant, and redirects whatever referred to the variant to the asset (models' material
URIs and chunks' own values included).

- **What's the same item.** `AssetResolver.IdentityOf` is an item's content; for OGIs and rigid models it includes their parts in the
  chunk, because the game reuses the IDs of rigid models and models for other geometry in other chunks under OGIs of the same bytes. An
  OGI's parts are found as the assets they are in its chunk (`SerializableAsset.UnpackedParts`, which `GetUriByTwinId` takes first). Of an
  ID's OGIs, the one most chunks have becomes the asset without a variation (`OgiResolver.PreferWhatMostChunksHave`).
- **Order doesn't matter.** Every variant's asset is decided first and each one's values worked out with every link to a merged variant
  already leading to its asset, so the order of merging changes nothing. Overrides are added by kind (what they refer to first), then
  URI, and sorted by asset stably.
- **Materials** are a chunk's when the chunk's own item became the asset (`SerializableAsset.UnpackedIn`). A chunk's values of a material
  are only what the game reads with its settings (`LabShader.UnreadOf`); its textures are the chunk's own of their IDs
  (`VariantMerger.OverrideMaterial`).
- **Texture variants that stay.** The game reuses texture IDs for other pictures, so a texture variant of another picture stays a variant.
  The merger then gives every chunk having the variant's picture an override on every material linking the base, pointing the link at the
  variant (`LinkMaterialsToTextureVariants`); without it the chunk would build with the other picture.
- **What stays a variant**: data that differs where it can't have values of its own (a picture of another size, other code, a model of
  other geometry). Variants no chunk uses go without values.
- **`ItemVersions`.** Each chunk still lists the objects and sounds it has, and the OGIs it has another one of than most chunks. The build
  resolves those through `ITwinItemFactory.ChunkVersions` (`SerializableAsset.ChunkVersionOf`), which only swaps in the variants that
  stayed.

Behaviours are one asset per name: the chunks' copies only differ in leftover memory in unused parameters.

## What a chunk holds

Building a chunk resolves its resources and everything they reference into its files. Retail chunks follow rules TT Lab keeps (checked on
every chunk of the game; the game's side is in [files and chunks](../game-reference/files-and-chunks.md)):

- **Objects bring their behaviours, models, animations and sounds.** A chunk holds the behaviours its objects list, and the OGIs,
  animations and sounds they list or name in their slots.
- **Starters.** A graph's starter makes the game run the graph on its own and is only in chunks with objects listing it. So objects keep
  the graphs they list without their starter (`GameObjectData.GraphsWithoutStarter`) and put the starters in when built
  (`BehaviourGraphData.AddStarter`).
- **Startup objects in levels.** The game's copies of the startup chunk's objects in levels list nothing (`ReferencesResources` off). A
  startup object a level gets without having it on the disc is a copy too (`GameObjectData.ListsResources`). Those bring no behaviours
  into the level, only their slots' OGIs, animations and sounds and the objects they or their behaviours spawn (a crate's extra life).
- **Spawned objects.** Of the objects scripts name, the ones they make instances of (`ScriptReferenceSet.SpawnedObjects`: the
  definitions' spawns) come into the chunk with what they refer to. [`ScriptChunkResources`](../../TT%20Lab.Core/Assets/Factory/ScriptChunkResources.cs)
  works through that list until nothing new turns up, every graph gone over once. An object the disc already had in the chunk makes
  nothing new into it while the chunk, the object and the script are the game's as the disc had them; in legacy mode everything is brought
  in (`ScriptChunkResources.AddSpawned`).
- **Templates and spawn scripts** refer to starters (the ID before their graph's) and go through
  [`StartedGraphs.Resolve`](../../TT%20Lab.Core/Assets/Factory/StartedGraphs.cs): each graph with its starter, then what they run and make.
  A level's reference to a global package's graph leaves the graph in the default chunk and only brings in what it makes.
- **Templates are their object.** The game reads instance templates into a table nothing looks up, so a template is its object, its
  `BehaviourStarters`, `InstanceStateFlags` and properties; the tools' copies of the object's header bytes are written again from the
  object (`InstanceTemplateData.Export`).

See [building](building.md) for how chunks are built.

## Raw items

Unpacking keeps every item of a chunk's files TwinTech doesn't read (exactly a `BaseTwinItem` or `BaseTwinSection` with bytes: the
scenery's unused items, the code's unused section) as a [`RawItem`](../../TT%20Lab.Core/Assets/Raw/RawItem.cs) asset of its `ChunkSlot`,
named after its slot (`Code_Unused`, `Scenery_Unused_1`), its bytes in a `.bin` data file, listed after the chunk's other resources
(`AssetResolvers/RawItemResolver`).

- **Written back only when changed.** The build leaves the factory's placeholder in the item's slot until `WrittenBack` is set (its bytes
  replaced with *Replace from file...*, or a format's model of them edited and saved), then puts its bytes there through `ChunkSlots.Put`
  (a plugin's asset of the same slot is refused naming both). So keeping raw items changes nothing in what an unedited project
  builds.
- **Formats.** A plugin's [`RawItemFormat`](../../TT%20Lab.Core/Assets/Raw/RawItemFormats.cs) (`RawItemFormats.Register`; the first whose
  `Reads(slot, platform)` is true) shows a raw item in the inspector as a model (`Decode`), encoded into bytes again when saved (`Encode`).
  Without a format the inspector shows the size. The functions are pure conversions of bytes and run on any thread.
- **Importing and exporting** the bytes go through `RawItemFiles` (`tt-lab.import.raw-item`, `tt-lab.export.raw-item`).
- A game's raw item edited outside legacy mode is an override with `WrittenBack` and a replacement `.bin`.

## Rules and pitfalls

- **Don't edit `ChunkResources` directly**; go through the chunk's scene (its document), which keeps the chunk's file and the tree in step.
- **Use `IAsset.MetadataFile`** for an asset's metadata file; an embedded asset's is the chunk's file.
- **Save in a `ChunkWriteBatch`** when you save several assets of a chunk, or each save rewrites the file.
- **Only `EmbeddedAssets` touches elements**; never parse a chunk's file with a JSON library and write it back (it rewrites every float).
- **Data with a format of its own can't have chunk values**; give it JSON data if chunks need their own values of it.
- **Mark values the game never reads per chunk `[NoChunkOverrides]`** so they don't turn into overrides.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Assets/ChunkFileTests` | The chunk file's shape, byte-stable saves, `References` worked out of the data |
| `TT Lab.Core.Tests/Assets/ChunkOverrideTests` | Chunk overrides and views |
| `TT Lab.Core.Tests/Projects/VariantMergeTests` | Merging variants, order independence, texture variants |
| `TT Lab.Core.Tests/Projects/ReusedModelIdTests` | OGIs whose parts' IDs other chunks reuse |
| `TT Lab.Core.Tests/Assets/RawItemTests`, `Plugins/RawItemFormatTests` | Raw items and formats |
| `TT Lab.Tests/Plugins/RawItemEditingTests` | Editing a raw item through a format |
| `TT Lab.Tests/Editor/ChunkExternalChangeTests` | A chunk's file changed by another program |
| `TT Lab.Core.Tests/Mods/ModExportRoundTripTests` | A mod's changes of a game's chunk in one file |

## See also

- [Files and chunks of the game](../game-reference/files-and-chunks.md), [objects and instances](../game-reference/objects-and-instances.md)
- [Overrides and mod layers](overrides-and-mod-layers.md), [IDs](ids.md#layout-indexes), [building](building.md)
- [The scene editor and viewport](../rendering/viewport-editing.md), where a chunk is edited

# Overrides and mod layers

The game's packages are read-only. What a project changes of the game's assets is kept in its own package as *overrides*: small JSON
deltas against the asset as the layers below it make it. Mods the project depends on are read-only layers in between. This page covers the
override engine (diffing and applying deltas), the override store that reads a project's layers, saving the game's assets, the write
guard, legacy mode, editing, adding to and taking out of the game's chunks, the tree's marks, and mods in a project. Read it before you
touch saving, reading asset files, or anything that writes under `assets/`.

[Chunk overrides](chunks.md#chunk-overrides) (a chunk's own values of an asset several chunks share) are a different mechanism: they're
part of a chunk's metadata, so what the project changes of a game's chunk's own values goes into the project's override *of the chunk*.

## Where in the code

| File | What it does |
|---|---|
| [`Assets/Overrides/OverrideDocuments.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideDocuments.cs) | The document a package's layers change: an asset's JSON without its identity |
| [`Assets/Overrides/OverrideDelta.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideDelta.cs) | What one layer changes: `Set`, `Unset`, `Lists` |
| [`Assets/Overrides/LayerDiff.cs`](../../TT%20Lab.Core/Assets/Overrides/LayerDiff.cs), [`LayerApply.cs`](../../TT%20Lab.Core/Assets/Overrides/LayerApply.cs) | Diffing two documents into a delta, applying a delta (with conflicts) |
| [`Assets/Overrides/ListRules.cs`](../../TT%20Lab.Core/Assets/Overrides/ListRules.cs) | How each list in a document is kept (by URI, by key, by position) |
| [`Attributes/OverrideListAttribute.cs`](../../TT%20Lab.Core/Attributes/OverrideListAttribute.cs) | `[OverrideList(...)]` on keyed lists |
| [`Assets/Overrides/OwnValues.cs`](../../TT%20Lab.Core/Assets/Overrides/OwnValues.cs) | A layer's own values by the current document's paths (the blue names) |
| [`Assets/Overrides/JsonPaths.cs`](../../TT%20Lab.Core/Assets/Overrides/JsonPaths.cs) | Walking Newtonsoft paths a segment at a time |
| [`Assets/Overrides/OverrideFile.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideFile.cs) | The `.override` file format |
| [`Assets/Overrides/OverrideStore.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideStore.cs) | The project's layers and their override files, indexed by asset |
| [`Assets/Overrides/PackageAccess.cs`](../../TT%20Lab.Core/Assets/Overrides/PackageAccess.cs) | Which packages are read-only, layered, where saves go |
| [`Assets/Overrides/OverrideWriter.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideWriter.cs) | Saving a game's or mod's asset into the project's override |
| [`Assets/Overrides/WriteGuard.cs`](../../TT%20Lab.Core/Assets/Overrides/WriteGuard.cs) | The backstop refusing writes into read-only packages |
| [`Assets/Overrides/LegacyWrites.cs`](../../TT%20Lab.Core/Assets/Overrides/LegacyWrites.cs), [`Project/LegacyConversion.cs`](../../TT%20Lab.Core/Project/LegacyConversion.cs) | Legacy mode: recording in-place writes, switching it on and off |
| [`Assets/Overrides/LayerSession.cs`](../../TT%20Lab.Core/Assets/Overrides/LayerSession.cs) | A document's view of a game asset's own values and baseline |
| [`Assets/Overrides/OverrideMarks.cs`](../../TT%20Lab.Core/Assets/Overrides/OverrideMarks.cs) | What the tree's badges say |
| [`Assets/AssetPlacement.cs`](../../TT%20Lab.Core/Assets/AssetPlacement.cs), [`Assets/ChunkTakeOut.cs`](../../TT%20Lab.Core/Assets/ChunkTakeOut.cs) | Adding to and taking out of the game's chunks |
| [`Assets/AssetFiles.cs`](../../TT%20Lab.Core/Assets/AssetFiles.cs) | Reading asset files with their layers applied |
| [`Mods/ModLayers.cs`](../../TT%20Lab.Core/Mods/ModLayers.cs), [`ModFiles.cs`](../../TT%20Lab.Core/Mods/ModFiles.cs), [`ModConflicts.cs`](../../TT%20Lab.Core/Mods/ModConflicts.cs), [`ProjectMods.cs`](../../TT%20Lab.Core/Mods/ProjectMods.cs) | Mods in a project: layers, validation, conflicts, adding and removing |

Editor side: `TT Lab/Commands/LayerCommands` (Revert to retail), `OverrideCommands` (Revert override, Put back), `LegacyCommands`,
`ModCommands`, `TT Lab/ViewModels/ResourceTree/OverridesListing`, `TT Lab/Controls/ProjectModsDialogue`.

## Layers

```mermaid
flowchart LR
    F["The game's files<br/>(assets/Global PS2, PS2, ...)"] --> M1["Mod A's layer<br/>(mods/A/assets/A)"]
    M1 --> M2["Mod B's layer<br/>(mods/B/assets/B)"]
    M2 --> P["The project's layer<br/>(assets/&lt;project&gt;, writable)"]
    P --> E["The asset in memory<br/>and its loaded data"]
```

An asset of the game's packages (or of a mod's) is read from its file, then each layer's override of it is applied in order. The
asset TT Lab has in memory, and the data it loads, are always the *effective* ones. Saving it diffs it against what the layers *below the
project's* make (the baseline) and writes only the difference.

Only the game's and mods' assets are layered (`PackageAccess.IsLayered`: not internal assets, not chunks' views). The project's layer
overrides both; a mod's layer overrides the game's assets and those of the mods it depends on.

## The engine

### Documents

`OverrideDocuments.Package(asset, data)` is the document a package's layers change: the asset's JSON without what makes it an asset of its
package (`Type`, `InvariantName`, `Raw`, `AdditionalPath`, `FolderInPackage`, `ID`, `Chunk`, `SkipExport`, `URI`, `Package`,
`References`, `Variation`) and what unpacking and building work out (`RetailFingerprints`, `RetailPartIds`, `Extends`,
`BehaviourGraphLinks`), with its data under `AssetData` when the data is kept as JSON the default way. Unlike a chunk override's document,
its alias, layout and `[NoChunkOverrides]` values are values too. A package's document is its `Enabled` alone.

### Deltas

[`LayerDiff.Of(below, current, rules)`](../../TT%20Lab.Core/Assets/Overrides/LayerDiff.cs) is what a layer changes, an
[`OverrideDelta`](../../TT%20Lab.Core/Assets/Overrides/OverrideDelta.cs):

| Part | What it holds |
|---|---|
| `Set` | Values by their Newtonsoft paths; a missing last property is added to its object |
| `Unset` | Properties and dictionary keys only the layer below has |
| `Lists` | For keyed lists: what the layer took out (`Remove`, by key), appended (`Add`, whole elements) and changed inside elements of a key (`Change`, deltas relative to the element) |

**Keyed lists** are marked with [`[OverrideList(...)]`](../../TT%20Lab.Core/Attributes/OverrideListAttribute.cs): `ListOverride.ByUri`
for lists of links, `ListOverride.ByKey` with a `Key` property for lists of objects, and `Ordered = false` when order doesn't matter (then
applying keeps them sorted by key). Today: `LevelChunk.ChunkResources` and `ItemVersions` (by URI), `LevelChunk.Overrides` (by `Asset`,
unordered), `TriggerData.Instances`, `ObjectInstanceData.Instances`, `GameObjectData.GraphsWithoutStarter` (by URI),
`ChunkLinksData.Links` (by `Path`) and the blueprint layout's lists. A keyed list is diffed that way only while it's the list below with
some elements taken out and others appended and every element has a key of its own; otherwise, like every other list, it goes element by
element while it's as long and is one value (the whole list set) when it isn't. Mark a new list `[OverrideList]` when two layers may both
add to it.

Links and objects of another `$type` are one value. Values compare by their text (`JsonValues.Same`), because Newtonsoft's `DeepEquals`
takes a serializer's float and the double of its text for different values. `ListRules` finds a list's attribute by walking Newtonsoft's
contracts along its path; paths are walked a segment at a time (`JsonPaths`), never with `SelectToken`, whose wildcards and lack of `\u`
escape support break on real paths.

### Applying and conflicts

[`LayerApply.Apply(document, delta, rules, conflicts, layer)`](../../TT%20Lab.Core/Assets/Overrides/LayerApply.cs) unsets, then changes
the lists (removals, changes, appends of keys the list doesn't have), then sets. What isn't there and a value set over another layer's
different one are reported to `OverrideConflicts` (the ModManager's conflict list). **Applying a delta never throws**: what it can't do is
a conflict.

`OwnValues.Of(below, current, rules)` gives a layer's own values by the current document's paths (`Values`, keyed elements lined up by
key; `Exact`, a list it took elements out of and data it replaced). `OwnValues.BaselineValueAt` gives the value below a path.

### The `.override` file

[`OverrideFile`](../../TT%20Lab.Core/Assets/Overrides/OverrideFile.cs) is `<Name>.override` next to where the asset is in its package
under the layer's folder:

```json
{
  "Format": 2,
  "Asset": { "_uri": "res://PS2/..." },
  "Type": "TT_Lab.Assets.Code.GameObject",
  "Set": { "AssetData.Name": "..." },
  "Unset": [ ],
  "Lists": { },
  "Data": { "File": "<Name>.data", "BaseSha256": "..." },
  "Sidecars": { ".blab": { } }
}
```

- `Data` names a replacement data file next to the override (data that isn't JSON, replaced whole) with the SHA-256 of what it replaced.
- A chunk's override also has `Resources` (an entry per asset its file keeps) and `Added`, see
  [chunks in the override store](#chunks-in-the-override-store).
- Written the same bytes for the same override: indented, LF, maps in ordinal order, UTF-8 without a byte order mark, through
  `AtomicFile`.
- Reading keeps date-like text as text, refuses duplicate keys, newer formats and format 1 (files of projects whose chunks' assets had
  files of their own). It throws only `JsonException` (not JSON) or `InvalidDataException` (not an override file, naming where).
- `ChangesWhatsBuilt` is whether the build reads anything of it: an override of nothing but sidecars isn't a layer for the build.

## The override store

[`OverrideStore`](../../TT%20Lab.Core/Assets/Overrides/OverrideStore.cs) (`Project.Overrides`) holds the layers (`Layers`, from
`ModLayers.Of`: a read-only layer per mod in the project's order, then the project's own package folder `assets/<project>`, writable) and an
index of their `*.override` files by the URI they name.

- **Read first.** `Scan` reads every override file in parallel before `Project.Deserialize` reads the asset files. A file that doesn't
  read fails the opening naming itself.
- **Where an override goes**: `OverrideStore.PathOf(layer, asset)`, where the asset is in its package under the layer's folder.
- **Reading assets with their layers.** Asset files are read through `AssetFiles.ReadMetadata(path, store, type)`: the metadata part of
  the layers' deltas is applied to the file's JSON before Newtonsoft reads it, and `References` gets every link the layers set or add.
  Data kept as JSON is read with the data part applied before it's populated (`AbstractAssetData.Load` → `ReadLayered`, then `OnRead`).
- **Finding the culprit.** An asset or data that doesn't read with its layers' values is read again with one layer more at a time
  (`AssetFiles.FaultOf`): the file's own error when it doesn't read alone, else an `OverrideValuesException` naming the override's file.
- **Replacements.** A layer's replacement data file is the asset's data: `DataLoadPath` is the store's `ReplacementLoadPath` (else
  `RetailDataLoadPath`), so `FullDataPath` and everything reading it follow; `FullPath` stays the game's folder.
- **Baselines.** `Baseline(asset, withData)` is the document the project's override is worked out against (the layers below it; the last
  32 kept while their files hold).
- **Queries**: `DeltasOf`, `LayersOf`, `HasProjectOverride`, `ProjectOverrideOf`, `SetterOf(asset, path)` (which layer a value is from),
  `SetterBelowProject`, `FilesOf`, `ReplacementPath`, `DataValuesOf`, `EffectiveDataDocument`. They only see overrides of the asset's own
  type.
- **Changes.** `Refresh(files)` reads changed override files again; `OnFilesChanged` for another program's writes; `ReadRewritten` after
  TT Lab rewrote overrides as text (a move, a journal put back). What changes raises `LayerChanged` and the static `AnyLayerChanged`,
  which TT Lab's `CoreWiring` hands to every open document.
- **Reverting.** `RevertAsync(asset)` closes the editors showing the asset (asking about unsaved changes; cancelled, nothing changes),
  deletes the project's override and its data file, reads the metadata again in place (`ReadSaved`), lets the data go, raises
  `LayerChanged` and has the editors that drew it draw it again.

**Orphans** (`Orphans`, told once each): a file away from its place (applied from there), a second file of an asset (the one at its place
wins), an override of an asset the project doesn't have, of one its layer doesn't override, or of another type. Orphans are kept and
applied to nothing; an asset of the URI and type the project reads later takes their values. Also told: what a file has that no override
changes (paths of identity members, links to no asset), a replacement that isn't there, values that can't apply.

### Chunks in the override store

A level chunk keeps its layouts' instances in [its own file](chunks.md#a-chunks-file), so a layer's override of a game's chunk is one file
per chunk and layer too: `OverrideStore.PathOf(layer, asset)` is the chunk's for an embedded asset (`UriOfFile`). Its sections are
`Resources` (an `OverrideFile` of `Type` and the delta's sections per asset URI) and `Added` (what the layer added to the chunk, an
`AddedElement` each: `Type`, `Layout`, `Name`, `ID`, `URI`, `Package`, `Extends`, `Data` and the optional ones).

The engine stays per asset: `OverrideStore.Read` turns a chunk's file into a `LayerOverride` per URI sharing its `FilePath`, so the diff,
apply, marks and conflicts code doesn't need to know. `OverrideWriter.Save` of an embedded asset sets its entry through `ChunkOverride`,
one per file and batch, under `WriteLockOf` (the chunk's): a batch's saves are applied to the file as it is when it's written, under the
lock. A file left with nothing is deleted. An entry or addition outside its chunk (`IsOfChunk`) is told and kept.

## Saving the game's assets

[`PackageAccess`](../../TT%20Lab.Core/Assets/Overrides/PackageAccess.cs) decides:

| Member | True for |
|---|---|
| `IsRetail(package)` | `Global PS2`, `PS2`, `Global XBOX`, `XBOX` and their assets |
| `IsMod(package)` | A mod's package the open project depends on |
| `IsReadOnly(package)` | The game's packages outside legacy mode, mods' packages always, every package of a composed project |
| `IsLayered(asset)` | A game's or mod's asset that isn't internal or a chunk's view |
| `SavesIntoOverride(asset, project)` | A layered asset whose package is read-only, or one the project overrides in legacy mode; never in a composed project |
| `KeepingPackage(asset, project)` | The package that keeps what's saved of the asset (the project's own for an asset saved into its override), which its links must be able to reach |
| `WhyNotDeletable(asset)` | The game's assets of read-only packages, mods' assets |

`SerializableAsset.Serialize`, `LevelChunk.Serialize` and `Package.Serialize` hand such an asset to
[`OverrideWriter`](../../TT%20Lab.Core/Assets/Overrides/OverrideWriter.cs) (`Takes`, `Save`). The writer:

1. Diffs the asset and its JSON data against `OverrideStore.Baseline` (the override's own data values are kept while the data isn't saved).
2. Data that isn't JSON is written to a temporary file and kept as the override's data file (`<Name><DataExt>` next to it) only when its
   bytes aren't the ones below (a replacement the override has already stays whatever its bytes: Blender edits through one,
   `EnsureReplacement`); saving JSON data drops a replacement.
3. Writes the override only when the file hasn't that text already, and deletes it (with the folders that leaves empty) once it changes
   nothing.
4. Records the stamps (`AssetFileStamps`), refreshes the store and tells `LayerChanged` and the link index.

An asset the game's package has no files of (new or missing), and data whose data below is missing, are refused naming them
(`ReadOnlyPackageException`). `LevelChunk.Save` refuses a new resource of a game's package before the chunk is written
(`OverrideWriter.CheckHasFiles`). `OverrideWriter.SaveEdited(asset, document, data)` writes an override from an edited package document,
for Replace everywhere and for the placeholder materials deleting gives a game's model file.

## The write guard

[`WriteGuard`](../../TT%20Lab.Core/Assets/Overrides/WriteGuard.cs) is the backstop of the game's packages being read-only: everything that
writes, replaces, deletes or makes files and folders under the project's assets or its `mods` folder checks the path first
(`WriteGuard.Check(fullPath)`; `CheckReadOnly`, which records nothing, for folders and an asset's own save, which watches its files itself).

- Under a read-only package it's refused with a `ReadOnlyPackageException` naming the file and the package, unless the flow is unpacking
  the game's packages (`RetailWrites.AllowAll`); the mods folder and a composed project's files are refused even then
  (`FixedPackageOf`).
- In legacy mode it's done, and the game's asset whose file it is gets recorded once its file changed (`LegacyWrites`).
- Guarded: `SerializableAsset.Serialize` and `Delete`, chunks' and packages' saves, a chunk's file (`ChunkJsonFile.Flush`,
  `EmbeddedAssets`), `AbstractAssetData.Save`/`SaveTo`, `TlmFile.Save`, the texture's PNG, `AssetLinks`' writes, `Folder.Delete`,
  `DirectoryCase.Create`, new folders, `FileJournal`, `RetailIds.WriteInto` and `VariantMerger`.
- Reading a game's model file doesn't write it back while it's read-only (`WriteGuard.CanWriteBack`, said once).

> **Rule:** any new code that writes under `assets/` must go through `WriteGuard.Check`, or through one of the guarded writers above.

What links to what moves keeps its links in its keeping package: a game's asset gets the new links in its override's files as text, a
game's script through its save. Copies of the game's assets are made of their files with the layers' values
(`AssetFiles.EffectiveMetadataText`, `EffectiveDataDocument`). Override values that aren't links where the asset's types have one are left
out and told (`ListRules.HasBadLink`).

## Legacy mode

Legacy mode writes the game's packages in place, the way projects did when the packages weren't read-only. A project file without
`LegacyMode` is in legacy mode; new projects aren't (`Project.NewProjectsAreLegacy` is false). In legacy mode the game's assets without an override are written in place
and recorded (`LegacyWrites.Watch`: the files' length and SHA-256 before and after) in `<project>/legacy.json` (`{"Written": [URIs]}`),
written half a second after the last record and when the process ends. The window's title says " (legacy)".

[`LegacyConversion`](../../TT%20Lab.Core/Project/LegacyConversion.cs) switches it:

- **On** (`TurnOnAsync`): asks once and opens the project again in it.
- **Off** (`TurnOffAsync`): closes the editors (their unsaved changes still write in place), works out what the project changed of the
  game's packages (`ChangesOfAsync`: the written list and the files `RetailManifest.VerifyAsync` finds changed), and when there's anything
  asks (`IProjectHost.AskLegacySwitchOffAsync`: `Convert` to overrides, `Discard`, `Cancel`). Then, with the project closed and reopened
  as needed (`ProjectManager.CloseAndReopenAsync`):
  1. the changed versions' packages are unpacked fresh from the project's disc folders into `build/fresh-retail`;
  2. the project is opened to diff each changed asset against the fresh one (`LayerDiff`, a data file of other bytes as the override's
     data file), its existing override included;
  3. it's closed to write the overrides, move what was made in the game's packages into the project's package under the game's package's
     name (`Extends`, its links following; what was made in a chunk's file becomes an element of the chunk's `Added`), and put the fresh
     packages in place of the written ones (kept in `build/legacy-backup-*` until done);
  4. it's opened again.

  Every write, copy, delete and move goes through one `FileJournal`; any failure puts every file back (`Rollback`). A chunk or package
  made in the game's packages keeps legacy mode on.

`RetailState.WhyNotExportableAsync` is the export gate (legacy mode, the written list, changed files of the game's packages, orphan
overrides). A project out of legacy mode tells once it's ready about the game's files changed since unpacking
(`RetailState.TellIfChangedAsync`).

## Editing the game's assets

[`LayerSession`](../../TT%20Lab.Core/Assets/Overrides/LayerSession.cs) (one per document, `PropertyGraph.Layers`) tells an editor what
the project's override of a game's asset has of its own against the layers below (`OwnValues`, `Marks`), worked out again when the asset
changes, the document saves, or any layer changes. The inspector shows those values blue, like a chunk's own values, with the game's
value in the hint. *Revert to retail* (`Commands/LayerCommands`) puts a value back through the graph as one undo step:
`BaselineValue` of a layered asset's value, or a chunk view's `ViewBaseline`. See [the inspector](../editor/inspector.md).

## Adding to and taking out of the game's chunks

- **Adding.** What's made in a game's chunk while its package is read-only is an *addition* of the project's package
  ([`AssetPlacement`](../../TT%20Lab.Core/Assets/AssetPlacement.cs)): `Extends` names the game's package, the chunk's path is in its URI,
  the chunk's override lists it, and it's in no folder. What TT Lab makes for a game's asset (a placeholder, Blender's materials) is the
  project's under the owner's home package (`AssetPlacement.ForReadOnlyOwner`). Nothing else is made in a read-only package
  (`WhyNotIn`: Create Asset grayed out), and a name can't take the place of the game's asset there (`WhyNotNamed`).
- **IDs** of new instances are the lowest free among what the chunk owns, taken-out ones included ([IDs](ids.md#ids-of-new-assets)).
- **Taking out.** Deleting a game's chunk's layout instance takes it out of the chunk
  ([`ChunkTakeOut.TakeOutAsync`](../../TT%20Lab.Core/Assets/ChunkTakeOut.cs)): the chunk's override stops listing it, and what linked to
  it is fixed like deleting fixes it, through the holders' overrides. It stays an asset of the chunk, its element still in the game's
  chunk file and its ID taken (a chunk's file the project writes marks such elements `"TakenOut": true`).
- **Collision surfaces stay.** The default chunk's collision surfaces are never taken out (`ChunkTakeOut.WhyStays`): the game finds them
  by their IDs, which must go without gaps.
- **Putting back.** `ChunkTakeOut.PutBackAsync` puts a taken-out instance back where the game has it: before the first of what the layers
  below have after it that's listed, else right after the last of what they have before it, ahead of the project's additions. It's refused
  while another listed instance has its ID in its kind and layout (`WhyNotPutBack`).

## The tree's marks and the overrides listing

[`OverrideMarks`](../../TT%20Lab.Core/Assets/Overrides/OverrideMarks.cs) says what the tree's badges say: Read-only on the game's packages'
rows, Overridden for what the project's override has of its own (a data file identical to the game's isn't its own), Added for additions,
and the rows' tips. A chunk's folder row lists what it owns but doesn't list in a *Taken out* group. Under the project's package, a group
per package its layer overrides or adds to lists every changed asset and chunk (`OverridesListing`). These are editor views: see
[the project tree](../editor/project-tree.md).

## Mods in a project

A project can depend on mods (`IProject.Mods`, the `.tson`'s `[{Id, Version, Sha256}]` in the order their layers apply). A mod the project
depends on is its extracted package in `mods/<id>`, never shown itself; its packages are read from `mods/<id>/assets/<package>`
(`Project.PackageFolders`) and shown in the assets folder marked as a mod's, read-only in every mode. Paths go through
`IProject.PackageRoot`.

### Mod layers

[`ModLayers.Of(project)`](../../TT%20Lab.Core/Mods/ModLayers.cs) gives the layers: one per mod, its own package's folder
(`LoadedMod.LayerRoot`, `mods/<id>/assets/<id>`: its overrides of the game's assets and of the mods it depends on,
`OverrideLayer.ModPackages`), then the project's own. What the project edits of a mod's asset is its own override under the mod's package's
name; a mod's chunk's instances are taken out like the game's. `OverrideStore.SetterOf` names the layer a value is from.

- **Variations.** What a mod made has the variation its manifest records, which lookups take for none (`AssetManager.ModVariationOf`).
- **Checked on opening.** `ModLayers.Problems` (the order and versions the `.tson` lists) and `ModFiles.Validate` (the ID, its packages
  its own, its assets' URIs, packages and what they extend, its overrides under `assets/<id>/<package>` with their data files next to
  them, the type keys, elements in the chunks their URIs say). Nothing of a mod may lead out of its folder.
- **Missing mods** are asked for (`IProjectHost.AskForModsAsync`, `ProjectMods.ProvideMissingAsync`), staged in `mods/.adding-<id>`.
- **Conflicts.** `ModConflicts.Compute` lists what mods do to each other (`SameValue`, `Replaced`, `Skipped`), what blocks them (chunks at
  one path), and the IDs builds give to resolve collisions ([mod IDs](ids.md#ids-of-mods-assets)).

### Changing the project's mods

Project > Mods... (`Commands/ModCommands`, `Controls/ProjectModsDialogue`, the core's
[`ProjectMods`](../../TT%20Lab.Core/Mods/ProjectMods.cs)) adds, updates, removes and reorders mods. Everything the project would refuse to
open with is refused first with every reason (another release, missing or unmet dependencies, package names, removing a mod something
depends on). Then the change asks about the plugins the mods carry, extracts the packages into `mods/.adding-<id>`, checks their files,
closes the editors only once nothing refuses the change, and runs `CloseAndReopenAsync`: the folders go into place, the `.tson`'s `Mods`
and the project package's `Dependencies` are written through a `FileJournal`, and the project opens again; the change is taken back when
it doesn't open with it.

### A composed project

The ModManager installs mods by opening a [composed project](projects.md#a-composed-project): the game's packages of an unpack elsewhere,
the mods' folders and an install package depending on them all, with no layer of its own. See [mods](mods.md).

## Rules and pitfalls

- **Never write under `assets/` without the write guard.**
- **Never write a game's or mod's asset's file directly**: `Serialize` routes it to its override.
- **Keep data as JSON** if layers and chunks should be able to change single values of it; a data class with its own format is replaced
  whole by any layer that changes it.
- **Mark mergeable lists `[OverrideList]`** with a stable key.
- **Applying a delta never throws**; report what can't apply as a conflict.
- **Read override files through `OverrideFile.Parse`**, which refuses duplicate keys and old formats; don't parse them with `JObject`.
- **Wrap writes into the game's packages in `RetailWrites.AllowAll()`** only for unpacking.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Assets/OverrideEngineTests` | Diff, apply, keyed lists, conflicts, the file format |
| `TT Lab.Core.Tests/Assets/OverrideStoreTests` | Layers, scanning, orphans, baselines |
| `TT Lab.Core.Tests/Assets/OverrideWriterTests` | Saving into overrides, replacement data files |
| `TT Lab.Core.Tests/Assets/WriteGuardTests` | The write guard |
| `TT Lab.Core.Tests/Assets/ChunkTakeOutTests`, `TT Lab.Tests/Editor/ChunkTakeOutUiTests` | Taking out and putting back |
| `TT Lab.Core.Tests/Assets/OverrideMarksTests`, `TT Lab.Tests/Editor/ProjectTreeOverrideTests`, `OverridesListingTests` | Marks and the listing |
| `TT Lab.Core.Tests/Projects/LegacyConversionTests`, `TT Lab.Tests/Commands/LegacyModeCommandTests` | Legacy mode |
| `TT Lab.Tests/Editor/LayerEditingTests` | Own values and Revert to retail in the inspector |
| `TT Lab.Tests/Editor/ReadOnlyChunkSavingTests` | Saving a game's chunk |
| `TT Lab.Core.Tests/Projects/ModPackagesTests`, `ModLayersTests` | Mod packages and layers |
| `TT Lab.Core.Tests/Mods/ProjectModsTests`, `TT Lab.Tests/Mods/ProjectModsWindowTests`, `ModMarksTests` | Changing the project's mods |

## See also

- [Chunks](chunks.md) (chunk overrides, a chunk's file), [projects](projects.md), [assets](assets.md#saving)
- [Mods](mods.md) (the `.ttmod` format, export and install), [IDs](ids.md#ids-of-mods-assets)
- [The inspector](../editor/inspector.md) and [the project tree](../editor/project-tree.md) for the UI of all this

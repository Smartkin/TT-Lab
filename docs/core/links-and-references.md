# Links and references

Assets link to each other by `LabURI` (in data), by name (in AgentLab scripts) and by URI in files that aren't assets (prefabs, build
profiles, model files). This page covers what knows about all those links (the link index), and everything that uses it: Find usages,
the link rules every link field and paste goes by, moving and duplicating assets, Replace everywhere, and fixing links when an asset is
deleted. It also covers the plain-ASCII rule for names. Read it before you add a new kind of link, a new place links are kept, or code that
renames, moves or deletes assets.

## Where in the code

| File | What it does |
|---|---|
| [`Project/Links/LinkIndex.cs`](../../TT%20Lab.Core/Project/Links/LinkIndex.cs) | The open project's index of which holders link to which assets |
| [`Project/Links/LinkExtractor.cs`](../../TT%20Lab.Core/Project/Links/LinkExtractor.cs) | `ILinkExtractor`, `LinkHolder`, `LinkSink`, `LinkLocation`, `LinkFlags` |
| [`Project/Links/LinkExtractors.cs`](../../TT%20Lab.Core/Project/Links/LinkExtractors.cs) | The registry of extractors by kind, and the kinds TT Lab has |
| [`Project/Links/Extractors/`](../../TT%20Lab.Core/Project/Links/Extractors/), [`OverrideExtractor.cs`](../../TT%20Lab.Core/Project/Links/OverrideExtractor.cs) | TT Lab's extractors |
| [`Project/Links/LinkModel.cs`](../../TT%20Lab.Core/Project/Links/LinkModel.cs), [`LinkIndexFile.cs`](../../TT%20Lab.Core/Project/Links/LinkIndexFile.cs) | What the index keeps, and its file `build/cache/links.ttindex` |
| [`Project/Links/LinkPlaces.cs`](../../TT%20Lab.Core/Project/Links/LinkPlaces.cs), [`JsonLinkSpots.cs`](../../TT%20Lab.Core/Project/Links/JsonLinkSpots.cs) | Which property a link at a JSON path is kept in; finding strings in JSON text |
| [`Project/Links/ILinkRewriter.cs`](../../TT%20Lab.Core/Project/Links/ILinkRewriter.cs), [`PluginLinks.cs`](../../TT%20Lab.Core/Project/Links/PluginLinks.cs) | Plugins' links and rewriting their files |
| [`Assets/ProjectLinks.cs`](../../TT%20Lab.Core/Assets/ProjectLinks.cs) | What moves, deletes and take-outs ask the index (`Linking`) |
| [`Assets/AssetLinks.cs`](../../TT%20Lab.Core/Assets/AssetLinks.cs) | Finding and rewriting URIs in JSON text, model files and metadata |
| [`Assets/Code/ScriptHolders.cs`](../../TT%20Lab.Core/Assets/Code/ScriptHolders.cs), [`BehaviourScriptLinks.cs`](../../TT%20Lab.Core/Assets/Code/BehaviourScriptLinks.cs), [`ScriptReferences.cs`](../../TT%20Lab.Core/Assets/Code/ScriptReferences.cs) | The scripts an asset keeps and the references in them |
| [`Assets/LinkRules.cs`](../../TT%20Lab.Core/Assets/LinkRules.cs) | What a link may take: `FieldRule`, `HolderContext`, `LinkChecks` |
| [`Assets/AssetRelocation.cs`](../../TT%20Lab.Core/Assets/AssetRelocation.cs), [`.Move.cs`](../../TT%20Lab.Core/Assets/AssetRelocation.Move.cs), [`.Copy.cs`](../../TT%20Lab.Core/Assets/AssetRelocation.Copy.cs) | Moving, renaming and duplicating |
| [`Assets/Replace/`](../../TT%20Lab.Core/Assets/Replace/) | Replace everywhere: `ReplacePlan`, `ReplaceExecutor`, `ReplaceJournal`, `LinkEdits` |
| [`Assets/FileJournal.cs`](../../TT%20Lab.Core/Assets/FileJournal.cs) | Writes that can all be taken back together |
| [`Assets/AssetDeletion.cs`](../../TT%20Lab.Core/Assets/AssetDeletion.cs), [`DeletedReferenceFixer.cs`](../../TT%20Lab.Core/Assets/DeletedReferenceFixer.cs), [`PlaceholderAssets.cs`](../../TT%20Lab.Core/Assets/PlaceholderAssets.cs) | Deleting and fixing links to what's deleted |
| [`Util/NameRules.cs`](../../TT%20Lab.Core/Util/NameRules.cs) | Names are plain ASCII |

Editor side: `TT Lab/ViewModels/Usages/` (the Usages panel), `TT Lab/ViewModels/Editors/UriLinkViewModel` (link fields),
`TT Lab/Commands/ReplaceEverywhereCommands`, `TT Lab/Controls/ReplaceEverywhereDialogue`, `TT Lab/Controls/LinkChoice`.

## Where links are kept

| Place | Example | Found by |
|---|---|---|
| `LabURI` members of data marked `[ReferencesAssets]` | An instance's object, a material's texture | Reflection (`DeletedReferenceFixer`, prefabs), the index's `metadata` and `data` extractors |
| Metadata | A chunk's `ChunkResources`, `ItemVersions`, `Skydome`, its overrides' values; `Parameters` that are URIs | `AssetLinks.MetadataLinks`, `ChunkLinks` |
| Model files' JSON | A part's material, a collision surface | `AssetLinks.UrisInModelFile` |
| AgentLab scripts | `state S(COM_X)`, objects and surfaces scripts name, `"res://..."` strings | `BehaviourScriptLinks.Find` through the compiler's references |
| Command packs | A game object's commands, a chunk's own values of them | the `object-pack` extractor |
| Prefabs, build profiles | A prefab's data, a profile's `ExcludedChunks` | the `prefab` and `profile` extractors |

`IAsset.References` is worked out of the data's `LabURI` members (only in `[ReferencesAssets]` types) and kept in the metadata; it's not
what the index or the features below go by.

## The link index

[`LinkIndex`](../../TT%20Lab.Core/Project/Links/LinkIndex.cs) knows which *holders* link to which assets, so that Find usages, Replace
everywhere, moving and deleting know exactly what to look at.

- **A holder** ([`LinkHolder`](../../TT%20Lab.Core/Project/Links/LinkExtractor.cs)) is an asset (keyed by its URI: every asset but internal
  ones, folders, disc files, packages and ones never saved; what a chunk's file keeps is a holder of its own) or a file of the project
  that isn't an asset (`file:` and its path: `prefabs/**/*.json` with a scenery prefab's `.tlm`, `profiles/*.json`).
- **Its links** are what the extractors read. TT Lab's kinds ([`LinkExtractors`](../../TT%20Lab.Core/Project/Links/LinkExtractors.cs)):

| Kind | What it reads |
|---|---|
| `metadata` | The asset in memory: a chunk's links, resources, item versions, sky, overrides' values (keys included), `Parameters` that are URIs |
| `data` | Every `res://` string of a JSON data file, with its layers' data values for a game's asset |
| `model` | A model file's JSON header |
| `script` | Behaviour graphs and command sequences |
| `object-pack` | Game objects' command packs and chunks' own values of them |
| `prefab` | A prefab's package, data, items and model file |
| `profile` | A build profile's excluded chunks |
| `override` | Stamps a game's asset's override files, so one made while TT Lab was closed reads the holder again |

  Scripts give links of the source kinds `script-child`, `script-object`, `script-surface`, `script-particle` and `script-cutscene`, one
  per kind of reference the compiler binds (`LinkExtractors.KindOf`). A script that doesn't parse has what the lexer finds
  (`BehaviourScriptLinks.FindLexically`: children and URI strings) and is *partial* (`LinkIndex.PartialHoldersAsync`).
- **Names.** Script references by name are kept as (kind, name) with what they find from the holder (`ScriptReferences.Lookup`), found
  again when what they name comes and goes and when packages' dependencies change. The AgentLab definitions a script is read with are a
  value stamp of the holder, so a change of definitions reads its holders again.

### Lifecycle and threading

```mermaid
sequenceDiagram
    participant PM as ProjectManager
    participant LI as LinkIndex thread
    participant F as links.ttindex
    participant C as Callers (UI, moves, deletes)
    PM->>LI: TellReady → LinkIndex.Start
    LI->>F: load the kept index
    LI->>LI: first build: read holders whose files changed (2 threads)
    LI-->>C: Ready, ProgressChanged
    Note over LI: Saved / Written / FilesChanged / Synced<br/>batched after 0.3 s quiet (3 s at most)
    C->>LI: HoldersOf / UsagesOf / HoldersOfName / LinksInto
    LI-->>C: answers after what's queued
    LI->>F: write 10 s after the last change (never on closing)
```

- `LinkIndex.Current` is the open project's index, started by `ProjectManager` after `ProjectReady`'s handlers and stopped by
  `ProjectClosing`. It runs on a thread of its own below normal priority. The project works without it.
- It's kept in `build/cache/links.ttindex` (`LinkIndexFile`: gzipped JSON, format 3, with the core's and TwinTech's module versions, the
  mods the project depends on and the extractors' fingerprint, then each holder's flags, the stamps of the files it read, its links and
  names). A holder whose files are as they were is taken from the file; a file of another version or build is made again whole. It's
  written through `links.ttindex.tmp`.
- **What changes it**: `LinkIndex.Saved` (assets, chunks, packages serialized), `Written` (data files, `AssetLinks`' writes),
  `AssetsChanged` (a chunk's file read again), `FilesChanged` (prefab and profile libraries), `Synced` (the end of `SyncProjectTree`),
  the asset manager's adds and removes, and other programs' writes by their stamps.
- **Queries** (`HoldersOf`, `UsagesOf`, `HoldersOfName(name, packages)`, `LinksInto(package)`) wait for the first build, run on the
  index's thread after what's queued, look at the prefabs' and profiles' folders again (nothing tells the index of other programs' changes
  there) and read again the holders they answer with whose files changed. `UsagesOf` reads where each link is (`LinkLocation`: kind,
  file, JSON path, the span of the string or name, the text as written). `OwnerChunkOf(holder)` answers at once on the caller's thread.
- **Reading never blocks writers.** The extractors open files with `AssetLinks.SharedReading` (`FileShare.ReadWrite | FileShare.Delete`):
  on Windows a file open for reading alone can't be written, and TT Lab's saves and Blender's exports would fail while the index reads in
  the background. What changes under a read is read again by its stamp, taken before the read.

Moving, deleting and taking instances out ask through [`ProjectLinks`](../../TT%20Lab.Core/Assets/ProjectLinks.cs): `IndexAsync` (the
project's index once ready, else one started for the project that keeps no file, which is what tests get) and
`HoldersAsync(targets, isLeftOut)`, a `Linking` of holders by where they keep the links (`Metadata`, `ModelFiles`, `Scripts`,
`Parameters`, `Files`).

### Adding a link kind

An extractor implements [`ILinkExtractor`](../../TT%20Lab.Core/Project/Links/LinkExtractor.cs) (`Reads(holder)`,
`Extract(holder, sink)`, `Locate(holder)`, and optionally `FileHolders`, `SourceKinds`, `ResolveName`, `NamesOf`) and is registered with
`LinkExtractors.Register(kind, extractor)`. A plugin's kind starts with its ID and a `/` (`smartkin.notes/links`), and a kind TT Lab or
another plugin has is refused with a warning naming both. `Extract` reports to a `LinkSink`
(`Link(uri)`, `Link(uri, kind)`, `Name`, `File(path)` for every file it reads, `Partial()`, `Value`).

Data kept as JSON the default way needs no extractor: the `data` extractor finds its links. A data format of its own (a plugin's) needs
one, and to have its files rewritten by Replace everywhere, moves, duplicates and a mod's export the extractor implements
[`ILinkRewriter`](../../TT%20Lab.Core/Project/Links/ILinkRewriter.cs) (`Rewrite` and `Remap`, pure functions from bytes to bytes that TT
Lab writes through its journal). Without it, its links are left ("<plugin> can't rewrite its files"). A plugin's extractor is called
through `PluginLinks`, which logs what it throws once per plugin and function and skips that result. See [plugins](plugins.md).

## Find usages

The Usages panel (Window > Usages, `TT Lab/ViewModels/Usages/UsagesViewModel.FindAsync`) lists what links to an asset through
`LinkIndex.UsagesOf`: each holder with where it keeps its links, captioned the way the inspector names them (`UsageCaptions`,
`LinkPlaces`). It says how far the index's first build is while it waits, and, for an object, a collision surface or the default
particles, how many scripts don't parse (their references can't be known). Double-clicking a usage opens its holder where it keeps the
link (`UsageNavigation`). The command is registered by `UsagesCommands` on assets and on link fields; a default particle system has its
own "Find usages of <name>". See [commands and menus](../editor/commands-and-menus.md).

`LinkPlaces` (core) gives a JSON path's segments through the types they're in and the property a link at a path is kept in, which Replace
everywhere's field rules go by.

## Link rules

[`LinkRules`](../../TT%20Lab.Core/Assets/LinkRules.cs) is the one rule set of what a link may take, used by link fields, their browsers,
Replace links, Replace everywhere and pasted values.

- A **`FieldRule`** is a field's: its kind (`EditorParams.BrowseType`; any asset without one), scope (`LinkScope`: `Project`, `Document`,
  `Chunk`), `ExcludeWhen`, `ExcludesOwnerChunk` and `IncludesEmpty`. `FieldRule.For(ownerType, property)` reads it off the property's
  `[EditorParam]`s; `FieldRule.Of(parameters)` off an editor's.
- A **`HolderContext`** is where the link is: the holder, the package keeping its value (`LinkRules.PackageKeeping`: the asset's; a chunk
  view's the chunk's; a game's asset's the project's package), the chunk it's in, and in an editor the document's assets.
- **`rule.WhyNot(context, candidate, checks)`** gives a `LinkRefusal` (the `LinkChecks` flag it failed and a reason) or null, making
  only the checks asked for, in flag order:

| Check | Fails when |
|---|---|
| `Exists` | The project doesn't have it (an empty link only where the field takes none) |
| `Kind` | It isn't of the field's kind (or a command sequence without the pack alias's key) |
| `Version` | It's of the other version and version-bound (`AssetVersions.WhyNotUsableBy`), or of another version than the rule's |
| `Scope` | It's not in the field's scope (the chunk's assets, the document's) |
| `OwnerChunk` | It's the chunk the link is in, where the field leaves it out |
| `Excluded` | The field's condition is true of it |
| `Dependency` | The keeping package doesn't depend on its package (adding the dependency fixes it) |

  `Takes` is all but `Dependency` (what the browser offers); `All` is everything.
- **`rule.Candidates(context)`** is what a browser offers: the assets of exactly the kind (`AssetManager.GetAllAssetUrisOf`, by their own
  type) that pass `Takes`, each once, `Empty` last when the field takes none.
- **Links outside data** have rules of their own: `ScriptChild` (a graph), `ScriptObject`, `ScriptSurface` (the default chunk's),
  `ScriptCutscene`, `ScriptRule(kind, version)`, `ModelMaterial`, `ModelSurface`, `ProfileChunk(platform)` (never the default chunk) and
  `PackAlias(key)`.

In the editor, `UriLinkViewModel` (a link field) takes its candidates, its warning sign (`Version | Dependency`) and its keeping package
from these. A link to an asset whose package the keeping package doesn't depend on gets a sign and an *Add dependency* button
(`PackageDependencies.Add`); a link to the other version's version-bound asset gets the sign with the reason and no button. Empty is
offered only where the game takes none (`IncludeEmpty`: an object's slots, a collision surface's sounds, a shader's texture, a chunk's
sky, an instance's spawn script). See [the inspector](../editor/inspector.md).

## Moving and duplicating

[`AssetRelocation`](../../TT%20Lab.Core/Assets/AssetRelocation.cs) moves (`MoveAsync`, `MoveToAsync`), renames folders (`RenameAsync`,
which is moving a folder into its parent under the new name) and duplicates (`DuplicateAsync`). The tree's Duplicate and Move To...
entries and rows dragged onto folders use it.

**Where things can go** (`Destinations`, `WhyNotInto`): chunks into a package's levels folder and the folders in it, folders into a
package's folders, other assets into folders outside the levels folders; never where something has the name. An asset moves with
everything under its directory (a chunk's folder takes its instances, scenery and materials).

**What stays** (`WhyNotMovable`, `WhyNotDuplicable`): the startup's `Crash.ico`, `Frontend`, `Decal.ptc`, `Icons.psm`, `LevelSelect.txt`
and the default chunk, and a folder holding one; instances (copied with Ctrl+D and as prefabs); packages (duplicated only, root packages
not); PSMs, fonts and text files are duplicated but not moved (the build only writes the game's pictures, fonts and texts where they are).
The game's assets don't move while their packages are read-only.

### A move

```mermaid
flowchart TD
    P["PlanMoveAsync: ask the index for<br/>the holders of the moved URIs and names"] --> C["Close the editors of what's affected<br/>(asking about unsaved changes)"]
    C --> P2["Plan again"]
    P2 --> J["ExecuteMove through one FileJournal"]
    J --> F["move the files"]
    F --> U["give the moved assets their URIs"]
    U --> R["rewrite: metadata, packages' dependencies,<br/>data files, overrides, scripts,<br/>prefabs, build profiles"]
    R --> OK{"failure?"}
    OK -- yes --> RB["Rollback: files and what<br/>the move changed in memory"]
    OK -- no --> LS["the level select follows"]
```

- **Links follow as text** (`AssetLinks`): every JSON string of an old URI in metadata (`MetadataLinks`/`RemapMetadata`), data files,
  model files' JSON headers, scripts and command packs (`RewriteScripts`), prefabs and build profiles. A script name that would find
  something else from where its script is now names what it found before, by URI when the name doesn't find it.
- **Exactly what links**: the holders come from the link index (`ProjectLinks`), including holders of the moved behaviours' and objects'
  *names* (`HoldersOfName`), because a script naming another asset of the name might start finding the moved one. The index failing says
  why and moves nothing.
- **Another package**: a move takes along what it links to that the target package can't link to (asked first; the other version's game
  objects, instances and behaviours whatever the package depends on), and asks to add the package as a dependency of the packages linking
  to what moves. A root package linking to it refuses the move, and so does an asset that would use game objects, instances or behaviours
  of the other version (`CheckVersions`).
- **Chunks** get their new path: their instances' `Chunk`, their assets' `AdditionalPath`, the level select's line
  (`LevelSelect.MoveChunk`). What a chunk's file keeps moves with the file.
- **All or nothing.** Every step goes through one [`FileJournal`](#the-file-journal); any failure takes the files back and what the move
  changed in memory with them (URIs, pack aliases, metadata, the store's overrides). `AssetRelocation.BeforeRewrite` is the tests' hook
  run before every rewrite step.

### Duplicates

Duplicates are made of what's saved, named the way Windows names copies (`Name (2)`, `Name (3)`, `AssetRelocation.SuggestName`), and given
the lowest free IDs of their kind ([IDs](ids.md#ids-of-new-assets)). Copies made together link to each other; scripts and command packs
name a copy by its name (quoted when it isn't an identifier) or by its URI when the name doesn't find it. A chunk's contents keep their
names and IDs; the `SkipExport` parts of the game's files (a PSM's or font's PTCs and their textures and materials) are copied along into
a copy of their folder; copied chunks go into the level select; a copied package depends on what the original does and the project's
package on it. Copies of the game's assets are made of their files with the layers' values.

The dialogues are hooks the tests answer (`AssetRelocation.Ask`, `AskName`, `AskFolder`): TT Lab's dialogues once `CoreWiring` connects
them, else null, which cancels.

## Replace everywhere

Replace everywhere puts another asset in the place of one wherever it's linked.

- **Planning** ([`ReplacePlan.MakeAsync(target, replacement)`](../../TT%20Lab.Core/Assets/Replace/ReplacePlan.cs)): every link to the
  target the index finds (`UsagesOf`), each a `ReplaceUsage` with what's written in its place (the replacement's URI; its behaviour pack
  of the same key for a pack alias; a name that finds it from a script's holder, else its URI) or why it's left (`ReplaceSkip`: a rule's
  refusal with the `LinkChecks` it failed, unsaved changes in an editor, the file changed, a plugin's links it can't rewrite, a Blender
  material's owner, particle systems scripts name, references in scripts that don't parse). The rule is the field's the link is kept in
  (`LinkPlaces.PropertyOf`), `LinkRules`' for scripts, model files and profiles. Usages are keyed by holder, kind, file, path, text and
  occurrence, so a plan made again finds the same links.
- **What can replace an asset** (`ReplacePlan.WhyNotReplacement`, `Candidates`): the same type, the same version for version-bound kinds
  and chunks, a command sequence with every pack the asset has, a chunk's instance only an instance of its own chunk; a chunk's scenery,
  links, particles, collision and dynamic scenery have nothing to be replaced by.
- **Running** ([`ReplaceExecutor.RunAsync(plan, ticked)`](../../TT%20Lab.Core/Assets/Replace/ReplaceExecutor.cs)): refused while the
  project is busy; closes the holders' editors (a cancel leaves everything), makes the plan again, writes only the ticked links still
  allowed. A user's asset is edited by spans in its JSON data, model files' JSON and scripts (`LinkEdits.ReplaceSpans`, checked to still
  be the link) and by JSON path in its metadata (`LinkEdits.ReplaceAt`). A game's asset is edited in its effective document and written as
  the project's override (`OverrideWriter.SaveEdited`). Prefabs and profiles are edited by spans. Every write goes through a `FileJournal`;
  a failure takes everything back and is thrown as an `IOException`.
- **Undo** ([`ReplaceJournal`](../../TT%20Lab.Core/Assets/Replace/ReplaceJournal.cs)): the journal is kept as the last replace in
  `build/journal/last-replace` (one level, across openings). `ReplaceJournal.UndoAsync` closes the holders' editors, puts the files' bytes
  back, deletes what was made and reads the holders again. It's refused (`WhyNotUndoable`) once a file the replace wrote changed, while a
  linked Blender has unsaved changes of a holder, and once the replaced asset isn't in the project any more.

`ReplaceExecutor.Replaced` is raised after a replace; TT Lab's `CoreWiring` tells the documents showing the assets and the Blender link.
The dialogue (`Controls/ReplaceEverywhereDialogue`) is described in [undo, copy and paste](../editor/undo-copy-and-paste.md).

## The file journal

[`FileJournal`](../../TT%20Lab.Core/Assets/FileJournal.cs) is the one way to make many writes that must all happen or none: moves,
copies, Replace everywhere, legacy mode's conversion and changing the project's mods use it.

| Member | What it does |
|---|---|
| `Overwrite(path)` | Keeps a file's bytes (or that it wasn't there) before its first write by anyone |
| `WriteBytes`, `WriteText`, `Delete`, `MoveFile`, `MoveDirectory`, `CreateDirectory`, `Created` | Writes like TT Lab's own writes: through the write guard, recording stamps, telling the link index |
| `KeepSaveOf(asset, withData)`, `KeepOverrideOf(asset)` | Keeps what saving an asset will write before it's saved |
| `Seal()`, `ChangedSince(byTime)` | Records what every touched file is after (length, write time, SHA-256), then names the ones that changed (the same bytes written again is no change). By time, for the menu's entry, a file of the same length and write time isn't read; undoing reads them all |
| `Rollback()` | Takes its steps back, last first (written files get their bytes back, made ones go, moves go back), then deletes made folders left empty |
| `Persist(folder, root)`, `Load(folder, root)` | Keeps it with paths relative to the project, its steps in order |

`Rollback` replays the steps in reverse order rather than grouping them by kind: a file written before its folder moved has to go back
into the folder's new place before the folder can move back.

## Deletion and reference fixing

[`AssetDeletion.DeleteAsync`](../../TT%20Lab.Core/Assets/AssetDeletion.cs) (see [assets](assets.md#deleting) for the overall flow) fixes
exactly what the link index finds linking to the deleted assets (`ProjectLinks.HoldersAsync`):

- **Links in metadata and JSON data** are fixed by [`DeletedReferenceFixer`](../../TT%20Lab.Core/Assets/DeletedReferenceFixer.cs) (a
  game's asset through the project's override of it). It walks the data by reflection and follows each `LabURI` member's
  [`[OnReferenceDeleted]`](../../TT%20Lab.Core/Attributes/OnReferenceDeletedAttribute.cs) policy:

| `DeletedReferenceAction` | What happens |
|---|---|
| `ReplaceWithPlaceholder` (the default) | The link gets a placeholder of the deleted asset's type (`PlaceholderAssets.GetOrCreateFor(deleted, holder)`: in its package, made the first time; the project's under the holder's package's name for a holder the project's overrides keep; nothing is made in a read-only package) |
| `Clear` | The link becomes `LabURI.Empty` |
| `Remove` | The link is taken out of its list; in a list of objects, the object holding it |

  Annotate new `LabURI` members whose placeholder wouldn't make sense (a chunk's sky is cleared, its resources removed).
- **A command sequence's pack aliases** are deleted with it (the slots linking to them emptied).
- **Model files** naming a deleted material name the placeholder material instead, without what Blender made of it
  (`AssetLinks.ReplaceModelMaterials`).
- **Build profiles** leaving a deleted chunk out leave it out no more.
- **What can't be fixed** is said first and left as it is (`AssetRelocation.Ask`): scripts, command packs and chunks' own packs naming a
  deleted object, behaviour or surface; prefabs naming it; a model file's other links (pictures, surfaces); links in a place the fixer
  doesn't walk. Declined, nothing is deleted. With `unlessNamed` (what cleans up on its own, like Blender's unused materials), an asset
  something still names is kept without asking.

Only game objects, materials and textures have placeholders (`PlaceholderAssets`; a texture's is boat guy, `MiscUtils.BoatGuyPath`): a
link to another kind that would need one keeps the asset from being deleted ("there is no placeholder ... that could replace it"). What
closing the editors saved is planned again before anything's deleted; the index failing says why and deletes nothing. Chunks' own values
linking to a deleted asset are fixed the same way (`LevelChunk.FixOverrideValues`).

## Names are plain ASCII

The game keeps names and paths a byte per character (TwinTech's `GameText`): characters past that became `?` in its files, and two names
differing only in them got the same path. So names typed into TT Lab are plain ASCII ([`NameRules`](../../TT%20Lab.Core/Util/NameRules.cs):
`IsAscii`, `ToAscii`, characters from space to `~`): assets' aliases, materials', instance templates', particle systems', emitters' and
decal types' names (the `TextFieldAsciiOnly` editor param), new assets and projects, renames in the project tree and the chunk's resources,
and the names of moved or duplicated assets refuse other characters. A paste turns them into `?` and lists it.

## Rules and pitfalls

- **Put links in `LabURI` members of `[ReferencesAssets]` data** with a sensible `[OnReferenceDeleted]` policy. Anything else needs an
  extractor (and a rewriter) of its own.
- **Ask the index, not `References`,** for what links to an asset.
- **Read files the index may read with `AssetLinks.SharedReading`**, and never hold a file open longer than the read.
- **Make multi-file changes through a `FileJournal`**, and plan them again after closing editors (an editor saved from its close question
  writes past the plan).
- **Use `LinkRules`** for every new place that offers or accepts links; don't re-implement scope or version checks.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Projects/LinkIndexTests`, `LinkIndexOverrideTests` | The index, its file, overrides as holders |
| `TT Lab.Core.Tests/Assets/LinkRulesTests` | Field rules, contexts, checks |
| `TT Lab.Core.Tests/Assets/ReplaceTests`, `TT Lab.Tests/Editor/ReplaceEverywhereTests` | Replace everywhere and its undo |
| `TT Lab.Tests/Assets/AssetRelocationTests`, `TT Lab.Tests/Editor/ProjectTreeDragTests` | Moving, renaming, duplicating |
| `TT Lab.Tests/Editor/FindUsagesTests` | The Usages panel |
| `TT Lab.Tests/Editor/QuickOpenTests` | Open Asset |

## See also

- [Assets](assets.md), [overrides and mod layers](overrides-and-mod-layers.md), [IDs](ids.md)
- [AgentLab references](../twintech/agentlab-compiler.md), [the inspector](../editor/inspector.md), [the project tree](../editor/project-tree.md)
- [`Plugins/API.md`](../../Plugins/API.md) for `ILinkExtractor` and `ILinkRewriter` in plugins

# Assets

Everything a project holds is an asset: a chunk, a texture, a game object, a behaviour, a trigger. An asset has two halves: its
*metadata* (what it is, where, its name, URI and game ID), always in memory, and its *data* (the payload editors edit and builds export),
loaded when something asks for it. This page covers both halves, how assets are addressed and found, how long data lives, saving,
deleting, the texture pixel rules, importers and exporters, and how to add a new asset type. You need it for nearly any change to TT Lab.

## Where in the code

| File | What it does |
|---|---|
| [`Assets/IAsset.cs`](../../TT%20Lab.Core/Assets/IAsset.cs) | The asset interface, `SerializationFlags` |
| [`Assets/SerializableAsset.cs`](../../TT%20Lab.Core/Assets/SerializableAsset.cs) | The base class of every asset type: paths, IDs, data handling, saving, deleting, build hooks |
| [`Assets/Instance/SerializableInstance.cs`](../../TT%20Lab.Core/Assets/Instance/SerializableInstance.cs) | Base of a chunk layout's instances (triggers, cameras, object instances, ...) |
| [`Assets/LabURI.cs`](../../TT%20Lab.Core/Assets/LabURI.cs) | An asset's address, `res://<package>/<folders>/<name>` |
| [`Assets/AssetManager.cs`](../../TT%20Lab.Core/Assets/AssetManager.cs) | The open project's registry of assets by URI, type and game ID |
| [`Assets/TypeKeys.cs`](../../TT%20Lab.Core/Assets/TypeKeys.cs) | How asset types are named in files and found again |
| [`Assets/AssetFiles.cs`](../../TT%20Lab.Core/Assets/AssetFiles.cs) | Reading asset files with their override layers |
| [`Assets/AssetDataScope.cs`](../../TT%20Lab.Core/Assets/AssetDataScope.cs) | Data loaded apart from the assets' own (a build's chunk, a check read) |
| [`AssetData/AbstractAssetData.cs`](../../TT%20Lab.Core/AssetData/AbstractAssetData.cs) | The base class of every data type: load, save, import, export |
| [`AssetData/ISidecarData.cs`](../../TT%20Lab.Core/AssetData/ISidecarData.cs) | Data with JSON files of its own next to its data file |
| [`Assets/AssetDeletion.cs`](../../TT%20Lab.Core/Assets/AssetDeletion.cs), [`DeletedReferenceFixer.cs`](../../TT%20Lab.Core/Assets/DeletedReferenceFixer.cs), [`PlaceholderAssets.cs`](../../TT%20Lab.Core/Assets/PlaceholderAssets.cs) | Deleting assets and fixing what linked to them |
| [`Assets/Importing/`](../../TT%20Lab.Core/Assets/Importing/) | Importers and exporters of files |
| [`Assets/Factory/`](../../TT%20Lab.Core/Assets/Factory/) | `AssetFactory` (new assets), `AssetDataFactory` (their first data), `ITwinItemFactory` (the build's item factories) |
| [`Assets/AssetSearch.cs`](../../TT%20Lab.Core/Assets/AssetSearch.cs), [`Util/FuzzyMatch.cs`](../../TT%20Lab.Core/Util/FuzzyMatch.cs) | Finding assets by name (Open Asset) |
| [`Util/AtomicFile.cs`](../../TT%20Lab.Core/Util/AtomicFile.cs) | Files written whole or not at all |

Asset classes live in `Assets/<Category>/` (`Code`, `Global`, `Graphics`, `Instance`, `Cutscenes`, `Raw`), their data classes in
`AssetData/<Category>/`, and their resolvers in [`AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/).

## The two halves of an asset

```mermaid
flowchart LR
    subgraph memory["In memory"]
        meta["SerializableAsset<br/>(metadata, always loaded)"]
        data["AbstractAssetData<br/>(loaded on demand)"]
        parts["Internal assets<br/>(parts the data makes)"]
    end
    subgraph disk["On disk (assets/&lt;package&gt;/...)"]
        json["&lt;Name&gt;.json"]
        dfile["&lt;Name&gt;.data / .tlm / .png / .lab / ..."]
        side["&lt;Name&gt;&lt;ext&gt;<br/>(sidecars)"]
    end
    json <--> meta
    dfile <--> data
    side <--> data
    meta -- "GetData()" --> data
    data -- "loading recreates" --> parts
```

A level chunk's instances, links and particles are kept in the chunk's own JSON file instead of files of their own; they're still assets
of the same classes in memory ([chunks](chunks.md#a-chunks-file)).

## Metadata: `IAsset` and `SerializableAsset`

[`IAsset`](../../TT%20Lab.Core/Assets/IAsset.cs) is the interface, and every asset type derives from
[`SerializableAsset`](../../TT%20Lab.Core/Assets/SerializableAsset.cs) (the interface has members only TT Lab implements). The metadata
is written to `<Name>.json` with Newtonsoft (`[JsonObject(MemberSerialization.OptIn)]`, members opted in with
`[JsonProperty(Required = ...)]`).

| Member | Meaning |
|---|---|
| `URI` | The asset's address, what everything links to it by ([`LabURI`](#laburi-addresses)) |
| `ID` | The game's ID of the item, unique among its kind in a chunk only. The build writes `ExportTwinID`, which can differ ([IDs](ids.md)) |
| `Package` | The URI of the package it's in |
| `Extends` | For what the project adds to one of the game's chunks: the game's package it extends ([home packages](projects.md#both-versions-in-one-project)) |
| `InvariantName`, `Variation`, `Name` | `Name` is `InvariantName`, plus `_<Variation>` when there's a variation (a chunk's own version of a shared item). `Name` is the file name |
| `Alias` | The name shown in the UI, editable |
| `Section` | The game's section ID the asset's items go in (`Constants.GRAPHICS_TEXTURES_SECTION`, ...) |
| `IconPath` | Its icon in TT Lab's `Media/LabIcons` |
| `AdditionalPath`, `FolderInPackage` | Where it is in its package (a chunk's path, a folder the user made it in) |
| `Chunk`, `LayoutID` | For a layout's instances, the chunk path and layout (see [chunks](chunks.md#layouts)) |
| `References` | The assets its data links to, worked out of the data (`[ReferencesAssets]` types) |
| `Parameters` | Free-form values (a collision surface's editor color, a Blender material's owner) |
| `IsInternal`, `InternalOwner` | An asset made by another asset's data, never saved ([internal assets](#internal-assets)) |
| `IsUnsaved` | Never saved yet (a layout's instances until their chunk is saved) |
| `SkipExport` | Written by its owner, not on its own (a PSM's PTCs) |
| `RetailFingerprints`, `RetailPartIds` | What the disc's item was made of, to keep the game's ID ([graphics IDs](ids.md#graphics-ids)) |

### Type keys

An asset's `Type` is written as its type's full name without the assembly (`TT_Lab.Assets.Graphics.Texture`) through
`TypeKeyConverter`. [`TypeKeys.Resolve`](../../TT%20Lab.Core/Assets/TypeKeys.cs) finds a key, an alias (`[TypeKeyAlias("Old.Name")]` on
a renamed type) or the type part of an assembly-qualified name, and only among the types of *registered* assemblies: TT Lab.Core's,
TwinTech's, and a plugin's core assembly, which the plugin loader registers as it loads it (`PluginLoader` calls `TypeKeys.Register`).

The reason is security: `Type.GetType` on a file's text could load any assembly the text names, and mods are untrusted files. A key that a
type of an earlier-registered assembly has stays with that type (a warning names both), so a plugin can't take over TT Lab's types.
Asset files may only name types TT Lab makes assets of (`TypeKeys.ResolveAsset`): opening a project refuses others with "<file> couldn't
be read: unknown asset type <key>". Prefabs and copied values read their types through `TypeKeys.Resolve` too, never comparing type
names as text.

### Paths

| Member | What it is |
|---|---|
| `SavePath` | `<package>/<path in package>` |
| `FullPath` | The asset's folder (absolute), through `DirectoryCase` |
| `MetadataFile` | `<FullPath>/<Name>.json`; for an asset kept in a chunk's file, the chunk's file |
| `Data` | `<Name><DataExt>`; `DataExt` is `.data` unless the type overrides it (`.png`, `.tlm`, ...) |
| `DataLoadPath`, `FullDataPath` | Where the data is read from: an override's replacement data file when a layer replaces the data ([overrides](overrides-and-mod-layers.md#the-override-store)), else `RetailDataLoadPath` |

Paths are resolved through `SerializableAsset.PackageRootOf(package)`, which is `IProject.PackageRoot`: a mod's packages are under
`mods/<id>/assets/`, a composed project's anywhere.

## `LabURI` addresses

A [`LabURI`](../../TT%20Lab.Core/Assets/LabURI.cs) is `res://<package>/<folders>/<name>`, for example
`res://PS2/levels/earth/hub/beach/Trigger/Layout_0/Trigger 0`. It's compared and hashed as its text, case included. `LabURI.Empty` is a
link to nothing. Assets link to each other by URI, never by the game's ID: IDs are reused across chunks and versions and the build works
them out.

> **Rule:** keep links as `LabURI` members of a data class marked `[ReferencesAssets]`, never as plain text. Moving, renaming, deleting,
> Replace everywhere and a mod's export find and rewrite them only there. See [links and references](links-and-references.md).

## The asset manager

[`AssetManager`](../../TT%20Lab.Core/Assets/AssetManager.cs) is the open project's registry (`AssetManager.Get()`, or
`IProject.AssetManager`). Every member can be called from any thread: the assets are kept under a lock.

| Lookup | What it gives |
|---|---|
| `GetAsset(uri)`, `GetAsset<T>(uri)`, `DoesAssetExist(uri)` | The asset of a URI |
| `GetAssetData<T>(uri)` | The asset's data, loaded |
| `GetUriByTwinId<T>(requester, id, layoutId)` | The asset of a type and game ID the requester refers to by that ID, in its package's scope and version ([both versions](projects.md#both-versions-in-one-project)) |
| `GetSharedUriByTwinId<T>(requester, id)` | The same, ignoring chunks' variants: the asset the chunks share |
| `GetAllAssetsOf<T>()`, `GetAllAssetUrisOf<T>()` | Every asset of exactly that type |
| `GetRelatedAssetsOf<T>(package)` | Every asset of a type related to a package: what an import scanning for something should use |
| `FindByName<T>(requester, name)`, `GetAssetsInScopeOf<T>(requester)` | Assets by name in a script's scope ([AgentLab references](../twintech/agentlab-compiler.md)) |
| `IsRelated`, `IsOwnOrDependency`, `IsSameVersion` | Package relations |

What a build looks up here while it writes a chunk or a global file is what the build cache records that output depending on
(`RecordAccessedAssets`, an `AsyncLocal` flowing into the tasks it starts). Look up what an output is made of through the lookups that
give assets or data (the URI lists, `GetAllAssetUrisOf`, aren't recorded), never through a list kept on the side, or builds go stale
([build cache](building.md)).

Assets come and go only through TT Lab (opening, creating, deleting, moving). A plugin never adds or removes any.

## Data: `AbstractAssetData`

[`AbstractAssetData`](../../TT%20Lab.Core/AssetData/AbstractAssetData.cs) subclasses hold the payload. The asset makes its data in
`GetData()`, which a type implements like this (every type does the same):

```csharp
public override AbstractAssetData GetData()
{
    if (!IsLoaded || AssetData.Disposed)
    {
        AssetData = new SkydomeData(this);
        AssetData.Load(DataLoadPath);
    }
    return AssetData;
}
```

Callers use `asset.GetData<T>()`.

- **Kept as JSON by default.** The data's `[JsonProperty]` members (opted in) go into `<Name>.data`. `Load` fills the data object the
  asset made (Newtonsoft's `Populate`), then calls `OnRead()`. Data kept this way gets everything for free: per-value
  [overrides](overrides-and-mod-layers.md) in the game's and mods' packages, chunk overrides, and links found and rewritten by the link
  index.
- **A format of its own.** A type that overrides `LoadInternal` and `SaveInternal` (textures as PNGs, models as `.tlm` files, behaviours
  as script text) is replaced whole by an override layer, and its links need a link extractor ([link index](links-and-references.md)).
- **Constructors.** Data is made with its `XData(IAsset owner) : base(owner)` constructor, which must be **public**: chunk views, copies
  (`CopyFor`), prefabs and the override store make data with `Activator.CreateInstance(type, asset)`, which only finds public constructors.
  Only data kept inside another data's JSON (a camera's `Trigger`, a `TriggerData`) is made by Newtonsoft itself, and needs a parameterless
  constructor marked `[JsonConstructor]` passing a null owner.
- **Import and export.** `Import(package, variant, layoutId)` fills the data from the game's item (`GetTwinItem<ITwinX>()`, set by the
  constructor taking the item), `Export(ITwinItemFactory)` makes the game's item. `ResolveChunkResources(factory, section, id, layoutId)`
  puts the item and what it needs into the chunk being built.
- **Hashes.** `GetStringified()` (the data's JSON by default) and `GetFingerprint()` are what [graphics IDs](ids.md#graphics-ids) and the
  build cache are made of.
- **Threads.** Data is loaded, exported and let go of on whatever thread needs it, in parallel. Data never touches the UI or the current
  directory.
- **List limits.** `CheckCount(what, count, max)` refuses a list longer than the game can take when building.

### Sidecars

An asset's sidecars (`IAsset.SidecarExtensions`, data implementing [`ISidecarData`](../../TT%20Lab.Core/AssetData/ISidecarData.cs)) are
JSON files next to its data file, read and written with the data. Behaviour graphs keep their blueprint layout in one (`.blab`). A game's
asset's changes of a sidecar are a delta in its override's `Sidecars` section (`OverrideStore.SidecarBaseline`, `EffectiveSidecar`,
`HasSidecarDelta`, `RevertSidecarAsync`). Sidecars move, copy and delete with their asset, are listed in the retail manifest and never
count for the build (`OverrideFile.ChangesWhatsBuilt`).

## Data lifetime

Data is lazy and has an owner at every moment. Getting this wrong shows up as editors showing empty data, renderers drawing disposed
buffers, or memory that grows with every tab opened.

- **`Serialize(SaveData)` disposes** the data after saving it unless `PreserveData` is passed. Saving from an editor passes
  `PreserveData`.
- **Open editors own the data they use.** A document's property graph loads every linked asset's data, and saving keeps it loaded.
- **Closing an editor** (`EditorsViewModel.ReleaseUnusedAssetData` in TT Lab) calls `UnloadData()` on every asset no open editor
  references (`TabbedEditorViewModel.GetReferencedAssets`). `UnloadData()` *detaches* the data without disposing it, because renderers
  may still hold it.
- **Discarding changes** disposes the data only when no other open editor uses the asset, else detaches it
  (`TabbedEditorViewModel.DiscardData`): a chunk's view of a behaviour, model, picture or sound shares the asset's data object, and
  disposing it would empty what the other editor shows.
- **Assets never saved** (`IsUnsaved`) keep their data: there's no file to load it back from. When a scene's tab closes, the instances
  made for its chunk that it no longer lists leave the project (`AssetDeletion.ForgetUnsaved`).
- **Scopes.** Builds load data in an [`AssetDataScope`](../../TT%20Lab.Core/Assets/AssetDataScope.cs) per chunk: what the scope loads
  and the internal assets that data makes stay in the scope and are released when it ends, so parallel chunks never touch each other's
  data or the data editors have open.

### Internal assets

Some assets are made by another asset's data and never saved: the models, rigid models, meshes, skins and blend skins that an OGI's,
scenery's or sky's model file holds. They're `IsInternal`. Loading the owner's data recreates them, so:

> **Rule:** code creating an internal asset must set `InternalOwner` to the asset whose data creates it.
> `AssetManager.RemoveOrphanedInternalAssets` drops internal assets once their owner's data isn't loaded.

Setting an internal asset's data appends the data's hash to its name (`SetData`), so a part's URI changes with its content.

## Saving

`SerializableAsset.Serialize(flags)` decides where an asset goes:

```mermaid
flowchart TD
    S["Serialize(flags)"] --> V{"a chunk's view?"}
    V -- yes --> N["nothing: views share the asset's file"]
    V -- no --> O{"OverrideWriter.Takes?<br/>(game's or mod's asset, read-only)"}
    O -- yes --> OW["OverrideWriter.Save:<br/>the project's override"]
    O -- no --> E{"IsEmbedded?<br/>(kept in a chunk's file)"}
    E -- yes --> EM["EmbeddedAssets.Save:<br/>the chunk's JSON file"]
    E -- no --> F["WriteGuard check,<br/>data file, then &lt;Name&gt;.json"]
```

After writing the data it records the data file's stamp (`AssetFileStamps`, so hot reload doesn't take TT Lab's write for another program's) and tells
the link index (`LinkIndex.Saved`, `LinkIndex.Written`). `FixReferences` works `References` out again from the data. `ReadSaved()` reads
the metadata file back into the asset (discarding an editor's changes).

### Writing files

> **Rule:** make a file's whole content before opening it. A file opened first and then filled is left empty when making the content
> throws: a scenery with a NaN typed into its bounds left its model file unreadable.

`AbstractAssetData.SaveInternal`, `TlmFile.Save` and the metadata writes of assets, packages, chunks and the project all serialize first,
then open the file. Model files' JSON can't hold NaN or infinities; `TlmFile` names the value's JSON path when it gets one.

Files that must never be cut short (a chunk's JSON or an override cut short keeps the project from opening) go through
[`AtomicFile`](../../TT%20Lab.Core/Util/AtomicFile.cs): written to a temporary file next to the target, then moved over it; a failure leaves
the target as it was and nothing next to it. Chunks' files, override files, `FileJournal`'s writes and put-backs, `AssetLinks`' rewrites
and `VariantMerger`'s rewrites use it.

## Deleting

[`AssetDeletion.DeleteAsync(asset, unlessNamed)`](../../TT%20Lab.Core/Assets/AssetDeletion.cs) deletes an asset with everything it
contains and fixes what links to it:

1. One of the game's chunks' instances, while the package is read-only, is *taken out* of its chunk instead
   ([taking out](overrides-and-mod-layers.md#adding-to-and-taking-out-of-the-games-chunks)). Other game assets of a read-only package
   can't be deleted (`PackageAccess.WhyNotDeletable`). The default chunk can never be deleted.
2. The link index gives exactly what links to the deleted assets (`ProjectLinks.HoldersAsync`). Links in metadata and JSON data are fixed
   by `DeletedReferenceFixer`, following each `LabURI` member's `[OnReferenceDeleted]` policy: replace with a placeholder (the default),
   clear, or remove from the list. Links it can't fix (scripts naming the asset, prefabs, model files' other links) are listed and the
   user is asked first; declined, nothing is deleted.
3. The editors of what's affected close first (asking about unsaved changes), and the deletion is planned again after them.

Details of the fixing, placeholders and the policies are in [links and references](links-and-references.md#deletion-and-reference-fixing).

## Textures' pixels

Textures are PNGs that go through Skia *unpremultiplied* (`TextureData.FromPng`, `GetPngBytes`). Avalonia's bitmaps premultiply what they
load and save and lose the color of transparent pixels, which matters to the game (its alpha test and blending read them). So
`TextureData` keeps the exact pixels (`GetPixels`, `Width`, `Height`, `HasPixels`) and the core has no bitmaps at all. TT Lab shows them
through `Util/TextureBitmaps` (`Of(data)`: one bitmap per pixel array, disposed when the data raises `PixelsReleased`;
`Create(pixels, w, h)` for pixels that aren't a texture asset), and the renderer uploads `GetPixels` directly.

`TextureData.ResizedForTheGame` gives a picture the game's sizes (powers of two of 16 to 256). The placeholder texture is boat guy
(`MiscUtils.BoatGuyPath`, `Media/boat_guy.png`, 128x128). What the texture editor shows of a build is in
[pictures, text and sounds](../game-reference/pictures-text-and-sounds.md) and [the inspector](../editor/inspector.md).

## Importers and exporters

[`Assets/Importing/`](../../TT%20Lab.Core/Assets/Importing/) turns files into assets and back:

- An [`AssetImporter`](../../TT%20Lab.Core/Assets/Importing/AssetImporter.cs) has an `Id`, a `Name`, `Extensions` (with their dots),
  an `AssetType` (assets of it and of types deriving from it), `CanCreate`/`CanReplace`, `CreateAsync(ImportCreation)` and
  `ReplaceAsync(asset, file)`. A file it can't take throws an `ImportException` saying why, for the user. Replacing saves the data at once
  and nothing undoes it.
- An [`AssetExporter`](../../TT%20Lab.Core/Assets/Importing/AssetExporter.cs) has an `Id`, a `Name`, an `Extension`, `AppliesTo(asset)`
  and `ExportAsync(asset, file)`.
- `AssetImporters` and `AssetExporters` are copy-on-write registries: `Register`, `Find(id)`, `For(file, assetType)` (by extension,
  case ignored), `For(file)`, `Of(type)`, `AssetExporters.For(asset)`. A plugin can't take TT Lab's IDs or another plugin's.

| ID | Class | What |
|---|---|---|
| `tt-lab.import.texture` / `tt-lab.export.texture` | `TextureImporter`, `TextureExporter` | `.png`, `.jpg`, `.jpeg`, `.bmp`; sides powers of two of 8 to 256 |
| `tt-lab.import.sound-effect` | `SoundEffectImporter` | `.wav`: the pitch of its rate, the sampler chunk's loop |
| `tt-lab.import.psm-picture` / `tt-lab.export.psm-picture` | `PsmImporter`, `PsmExporter` | A PSM's whole picture, replace only |
| `tt-lab.import.raw-item` / `tt-lab.export.raw-item` | `RawItemFiles` | A raw item's bytes as `.bin` ([raw items](chunks.md#raw-items)) |

The texture, sound and PSM editors read files through these importers' `Read` methods; the Create Asset dialogue's sound effects go
through `SoundEffectImporter.Create` too.

## Finding assets by name

[`AssetSearch`](../../TT%20Lab.Core/Assets/AssetSearch.cs) scores assets for Open Asset (Ctrl+Shift+O): every word typed must match the
name or, at half the score, the package and folders of its URI, through [`FuzzyMatch.Score`](../../TT%20Lab.Core/Util/FuzzyMatch.cs)
(every character typed in order in any case, scored by runs, word starts, an early first match and a short name). It runs off the UI
thread and ends a dropped search without throwing. The dialogue is described in [the project tree](../editor/project-tree.md).

## Adding a new asset type

This walks through what a type needs, using `Skydome` (a chunk's sky) as the example; its files are named in each step. A plugin adds
asset types through the plugin API instead ([plugins](plugins.md), [`Plugins/README.md`](../../Plugins/README.md)).

1. **The asset class**, `Assets/<Category>/X.cs`, deriving from `SerializableAsset` (or `SerializableInstance` for a layout's
   instance): `Section`, `IconPath`, a public parameterless constructor (for reading its file), a constructor taking the game's item that
   makes the data with it, and `GetData()` recreating the data when `!IsLoaded || AssetData.Disposed`. Override `DataExt` when the data
   isn't JSON. See [`Assets/Graphics/Skydome.cs`](../../TT%20Lab.Core/Assets/Graphics/Skydome.cs) (`DataExt => ".tlm"`,
   `[SupportsViewport]`, and `SetIdFromDataHash`/`KeepsRetailId` because skies are graphics whose IDs are
   [made of their data](ids.md#graphics-ids)).
2. **The data class**, `AssetData/<Category>/XData.cs`, deriving from `AbstractAssetData` and named after the asset class (`X` →
   `XData`; a name ending in `s` may drop it, `Particles` → `ParticleData`): `AssetFiles.DataTypeOf` finds a type's data class by that name
   in TT Lab.Core, and the override store, chunk overrides and data hashes go by it. It needs a public `XData(IAsset)` constructor, one
   taking the game's item (`SetTwinItem`), `Import(...)` reading `GetTwinItem<ITwinX>()`, `Export(ITwinItemFactory)` and `Dispose(bool)`;
   a `[JsonConstructor]` parameterless one only when it's kept inside another data's JSON ([constructors](#data-abstractassetdata)). Mark
   it `[ReferencesAssets]` when it holds `LabURI`s. Only game objects, materials and textures have placeholders (`PlaceholderAssets`): a
   link to another kind under the default policy keeps what it links to from being deleted, so give it `[OnReferenceDeleted(Clear)]` or
   `Remove`. See [`AssetData/Graphics/SkydomeData.cs`](../../TT%20Lab.Core/AssetData/Graphics/SkydomeData.cs) (which overrides
   `LoadInternal` and `SaveInternal` for its model file).
3. **A resolver** in `AssetResolvers/`, deriving from `AssetResolver<ITwinX>`, whose `CreateAsset` makes the asset (named with
   `RetailNames.Of` when TwinTech's `DefaultHashes` has names for the kind) and which implements the abstract `CreateAssetsFromChunk` (a
   resolver only called per item through `CreateAssetFromId`, like the sky's, throws there), and the chunk resolver that calls it. See
   [`AssetResolvers/SkydomeResolver.cs`](../../TT%20Lab.Core/AssetResolvers/SkydomeResolver.cs), made in `Project.UnpackAssets` and
   handed to `SceneryChunkResolver`. Override `IdentityOf`/`GetTwinItemHash` to say when two chunks' items are the same asset.
4. **A factory method** in [`ITwinItemFactory`](../../TT%20Lab.Core/Assets/Factory/ITwinItemFactory.cs) and
   [`PS2ItemFactory`](../../TT%20Lab.Core/Assets/Factory/PS2ItemFactory.cs) (`GenerateSkydome(Stream)`, which reads the bytes into a
   `Create<PS2AnySkydome>()`), with the Xbox class mapped in [`XboxItemFactory`](../../TT%20Lab.Core/Assets/Factory/XboxItemFactory.cs)
   (`[typeof(PS2AnySkydome)] = typeof(XboxAnySkydome)`) when the versions' items differ.
5. **The tree and creation** (in TT Lab): a row of its own when its kind has one, registered in `ResourceTreeRows`' static constructor;
   an entry in `AssetCreationEntries`' static constructor when users can make one (`Skydome` registers
   `AssetDataFactory.CreateSkydomeData`, which gives a new sky its first mesh); an icon through `AssetIcons.Register` when `IconPath`
   isn't one of TT Lab's `Media/LabIcons`. See [the project tree](../editor/project-tree.md).
6. **An editor** when the default inspector isn't enough ([adding an editor](../editor/documents-and-property-graph.md)), and viewport
   objects when it has `[SupportsViewport]` ([viewport editing](../rendering/viewport-editing.md)).

Also decide: is the kind version-bound (`AssetVersions.IsVersionBound`)? Does the game find it by ID across chunks (then
[mod ID collisions](ids.md#ids-of-mods-assets) matter)? Does the build need it in a chunk or a global file (`ResolveChunkResources` or
`ExportToFile`)? A type's full name is its key in files: renaming it later needs a `[TypeKeyAlias]` and, after release, a
[migration](projects.md#project-versions-and-migration). Asset types in TT Lab.Core are registered with `TypeKeys` automatically.

## Rules and pitfalls

- **Links are `LabURI`s in `[ReferencesAssets]` data.** Nothing finds a URI kept as a string.
- **`Import` reads other assets' metadata only** and never touches the current directory ([creation](projects.md#unpacking-a-disc)).
- **Set `InternalOwner`** on every internal asset you make.
- **Detach, don't dispose,** data that a renderer or another editor may hold (`UnloadData`).
- **Make content before opening files**, and use `AtomicFile` for files the project can't open without.
- **Don't add bitmaps to the core.** Keep pixels as `TextureData` has them.
- **Changing the serialized shape** of metadata or data after release needs a migration step.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Core.Tests/Assets/TypeKeysTests` | Type keys, aliases, refusing unknown assemblies |
| `TT Lab.Core.Tests/Assets/AtomicFileTests` | Whole-or-nothing writes |
| `TT Lab.Core.Tests/Assets/ImportersTests` | The importers and exporters, the registries |
| `TT Lab.Core.Tests/Plugins/PluginLoadingTests` | A plugin's importer and exporter found and taken back with it |
| `TT Lab.Tests/Editor/TextureEditorTests` | Replacing a texture's picture |
| `TT Lab.Tests/Editor/RevertToSavedTests` | `ReadSaved` and discarding changes |
| `TT Lab.Tests/Assets/IdFromUriTests` | IDs of packages, chunks and global files |

## See also

- [Chunks](chunks.md), [overrides and mod layers](overrides-and-mod-layers.md), [IDs](ids.md), [links and references](links-and-references.md)
- [Model files](../models/README.md), which most graphics assets keep their data in
- [Documents and the property graph](../editor/documents-and-property-graph.md), how editors work on asset data
- [TwinTech](../twintech/README.md), the game items assets are made of

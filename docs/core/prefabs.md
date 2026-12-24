# Prefabs

A prefab is something of a chunk saved to be placed again in any chunk of the same version of the game: an object instance, a trigger, a
chunk link, a group of instances, a few meshes of a scenery. The prefab library is the core's; saving the viewport's selection, the
Prefabs panel, dragging prefabs into a scene and taking their pictures are TT Lab's. This page covers the library and its file format, the
kinds of prefab, how capturing and placing work, the prefabs a new project gets made of its chunks, and how their pictures are made.

## Where in the code

| File | What it does |
|---|---|
| [`Project/Prefabs/Prefab.cs`](../../TT%20Lab.Core/Project/Prefabs/Prefab.cs) | `Prefab`, `PrefabItem`, `PrefabKind` |
| [`Project/Prefabs/PrefabLibrary.cs`](../../TT%20Lab.Core/Project/Prefabs/PrefabLibrary.cs) | The library: folders, loading, search, saving, capturing and placing |
| [`Project/Prefabs/InstancePrefabs.cs`](../../TT%20Lab.Core/Project/Prefabs/InstancePrefabs.cs) | A prefab of every different object instance of the chunks |
| [`Project/Prefabs/SceneryPrefabs.cs`](../../TT%20Lab.Core/Project/Prefabs/SceneryPrefabs.cs) | A prefab of every different scenery mesh and LOD |
| [`TT Lab/Project/Prefabs/PrefabPlacement.cs`](../../TT%20Lab/Project/Prefabs/PrefabPlacement.cs) | What prefabs need of a chunk's document: what a selection can be saved as, placing elements |
| [`TT Lab/Project/Prefabs/PrefabPictures.cs`](../../TT%20Lab/Project/Prefabs/PrefabPictures.cs) | Pictures of prefabs that have none, taken in the background |
| [`TT Lab/Rendering/PreviewRender.cs`](../../TT%20Lab/Rendering/PreviewRender.cs), [`PreviewStage.cs`](../../TT%20Lab/Rendering/PreviewStage.cs), [`Util/PreviewImage.cs`](../../TT%20Lab/Util/PreviewImage.cs) | Rendering a picture of a selection, or of a prefab with no scene |
| [`TT Lab/ViewModels/PrefabsViewModel.cs`](../../TT%20Lab/ViewModels/PrefabsViewModel.cs), [`Views/PrefabsView.axaml.cs`](../../TT%20Lab/Views/PrefabsView.axaml.cs) | The Prefabs panel |
| [`TT Lab/Views/PrefabDropTargets.cs`](../../TT%20Lab/Views/PrefabDropTargets.cs) | Finding where a dragged prefab is dropped, in any of TT Lab's windows |
| [`TT Lab/ViewModels/ViewportViewModel.Prefabs.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.Prefabs.cs), [`Rendering/Objects/PrefabPreview.cs`](../../TT%20Lab/Rendering/Objects/PrefabPreview.cs) | Saving the selection, placing at the cursor, the drop preview |

## The library on disk

The library is `<project>/prefabs` ([`PrefabLibrary.FolderName`](../../TT%20Lab.Core/Project/Prefabs/PrefabLibrary.cs)): one JSON file
per prefab, in that folder or folders under it. A prefab may have, next to its file:

- a PNG, its picture (`Prefab.PreviewPath`);
- a `.tlm` model file, a scenery prefab's meshes (`Prefab.ModelPath`; `Prefab.Model` holds the bytes until it's saved). Kept in a file of
  its own rather than base64 in the JSON, which thousands of prefabs made slow to list.

The library moves and deletes the picture and the model with the prefab. `Prefab.Folder` is the folders from the library's own,
separated by `/`. `CreateFolder`, `RenameFolder`, `DeleteFolder` and `Move` only ever reach within the library.

| `Prefab` member | What it is |
|---|---|
| `Name`, `Kind` | Its name and [kind](#kinds) |
| `Platform` | The version of the game it was made from; it's only placed in chunks of that version |
| `Package`, `MadeFrom` | Where it was saved from |
| `AssetType`, `DataType`, `LayoutID` | The instance's type and layout, or the type of the resource an element goes into. Types are read through `TypeKeys.Resolve`, never compared as text |
| `ListPath`, `ElementType` | For an element: the list it goes into, relative to the resource's `[data]` node |
| `Data` | The instance's data or the element, without its links to the chunk's instances. A scenery prefab's has `Content` (see below) |
| `Items` | A group's instances (`PrefabItem`: type, data type, layout, `Offset` from the first, data) |

## Kinds

| `PrefabKind` | What it is | Captured by | Placed by |
|---|---|---|---|
| `Instance` | An instance of one of a chunk's layouts: an object instance, a trigger, a camera, a position, a path, ... | `Capture` | `PlaceInstance`: made in the target chunk's layout (not yet among its resources) |
| `Element` | An element of a list of a resource a chunk has once: a chunk link, a particle emitter | `Capture` | `PrefabPlacement.PlaceElement`: inserted at the end of its list in the chunk's document |
| `Group` | Several selected instances saved together | `CaptureGroup` | `PlaceGroup`: around the cursor, where they stood from the first |
| `Scenery` | Placed meshes and LODs of the scenery mode, with their meshes | `CaptureScenery` | `PlaceScenery`: made into the target scenery's own meshes around the cursor |

What a selection can be saved as is `PrefabPlacement.TryGetSource(resource, element)`, which gives a `PrefabSource` (the resource's asset and
the element's value) or a reason. Scenery, dynamic scenery, collision, chunk links and particles themselves can't be prefabs (they have no
`LayoutID`), nor a part of an instance or of another part (a hull of a chunk link).

## Capturing and placing

- **Capturing** copies the data and strips every link to a layout instance (`PrefabLibrary.StripChunkLinks`, walking `[ReferencesAssets]`
  types like deletion does: lists lose them, single links become empty). Everything else stays: an object instance keeps its object, a
  chunk link keeps the chunk it links to. A prefab is a chunk-independent thing, and links to one chunk's instances mean nothing in
  another.
- **Can it go here?** `PrefabLibrary.CanPlace(prefab, chunk, chunkHasResource, out reason)`: the version must match, and an element or
  scenery prefab needs the resource it goes into (`PrefabLibrary.NeedsResource`), which `PrefabPlacement.CanPlace` reads off the chunk's
  document.
- **Placing** is one undo step in the chunk's document. An element's objects are rebuilt and the ones with a `Position` moved to the
  cursor. Everything of a prefab goes to the scene's new-resource position: the cursor, or in front of the camera without one.
- **Scenery prefabs** read and write their placements with `SceneryData.WritePlacements`/`ReadPlacements`, materials by URI.

## Prefabs made of the chunks

Creating a project ends with prefabs of what's in its chunks, so modders have the game's things ready to place. The Prefabs panel's
*From the chunks* makes them for a project made without (a shared project's unpack doesn't make them). Made again, both only make what the
library has no prefab of, wherever existing ones were moved or renamed, and say how many it had already.

**Object instances** ([`InstancePrefabs.Make`](../../TT%20Lab.Core/Project/Prefabs/InstancePrefabs.cs)): a prefab of every different
object instance of the chunks. Different means different in their object, spawn script, flags, properties and reference index, not in
where they stand or how they're turned (stored at the origin, unturned), the tools' list growths, or their links to the chunk's instances,
positions and paths (`ConfigurationOf`).

- Each goes into the folder of the chunk it's first found in (chunks in the order of their paths, `levels/earth/hub/beach`); the global
  package's objects' (the default chunk's) into `Global` (`InstancePrefabs.GlobalFolder`); with both versions in the project, a folder per
  version above them.
- Named after the object's game name: `|L05river|act_ICE_RIVER_PLATFORM` is `ICE_RIVER_PLATFORM`, `ActorCopy_act_X` is `X`; numbered
  within a folder past the names it has.

**Scenery meshes and LODs** ([`SceneryPrefabs.Make`](../../TT%20Lab.Core/Project/Prefabs/SceneryPrefabs.cs)): a prefab of every different
mesh and LOD placed in the sceneries, read from the scenery files. Each placement is copied on its own into a model file
(`TlmFile.CopyNode`, its views' data and its parts' materials with it) without its transform, `Order`, `Node` and `Matrix`, so it stands
at the origin as it is. What it's made of, the SHA-256 of that file without its `BoundingBox`, is the prefab's `Content`
(`PrefabLibrary.SceneryContentKey`): the box is kept in the prefab but left out of the hash, because other placings of a mesh can have
another box. Each goes into `Meshes` or `LODs` under the folder of the chunk it's first found in, named `Mesh n`/`LOD n`.

## Pictures

Prefabs are shown as tiles with a picture of what they place.

- **Saving from a scene** (`ViewportViewModel.SavePrefabAsync`) renders the selection on its own for its picture
  ([`PreviewRender`](../../TT%20Lab/Rendering/PreviewRender.cs)): on the render thread between two frames, every other object hidden, the
  editor's visuals off, the models' collision hulls hidden, the camera at a three-quarter view framing the selection's boxes, one frame
  rendered and read back, everything put back before the next frame. `Util/PreviewImage` takes the frame's middle square and encodes it
  (`PreviewImage.Png`, the one encoder of preview pictures); `PrefabLibrary.Save(prefab, png)` writes the bytes. A viewport that isn't
  rendering gives no picture.
- **Prefabs without a picture** (the ones made of the chunks) get theirs in the background once a project is created or opened and after
  *From the chunks* ([`PrefabPictures`](../../TT%20Lab/Project/Prefabs/PrefabPictures.cs), a singleton TT Lab starts and stops with the
  project through `ProjectManagerBridge`, finding them by `PrefabLibrary.FilesWithoutPicture`). They're rendered on a viewport nobody sees
  ([`PreviewStage`](../../TT%20Lab/Rendering/PreviewStage.cs), `ViewportHost.StartOffscreen`): a scenery prefab's model file drawn like
  the scenery draws its placements, a folder at a time in one data scope with its materials read once; an object instance's object's model
  drawn like the scene draws an instance of it, one picture for every prefab of the model. Each picture's data is in an `AssetDataScope`,
  and a new stage every 200 pictures lets go of their GL buffers and textures. The panel's tiles show them as they come.

> **Pitfall (Avalonia):** Avalonia saves a `WriteableBitmap` by encoding a zero-copy snapshot of its pixels without holding on to the
> bitmap. A bitmap nothing references past the call can be finalized in the middle of `Save` in Release builds, freeing its pixels and
> ending the process without a word. Keep the bitmap referenced until `Save` returns (`using`, `GC.KeepAlive`), as
> `PreviewImage.Png` does. `PreviewImageTests.PicturesAreMadeWhileTheCollectorRuns` checks it; reproduce failures with `-c Release` and
> `DOTNET_TieredCompilation=0`.

> **Pitfall (GL):** an offscreen viewport's new context has its hidden window's single pixel as its GL viewport and scissor, so the stage
> sets them itself; without that every picture came out black.

## The Prefabs panel and dragging

The panel (Window menu, docked next to the Log) shows one folder at a time (`PrefabsViewModel.CurrentFolder`, `OpenFolder`, `Refresh`, reading it with `PrefabLibrary.Load(folder)`): the way to
it as crumbs, then its folders and prefabs as tiles in natural order (`Util/NaturalStringComparer`: Mesh 2 before Mesh 10). Its search
(Ctrl+F) looks in the folder shown and every folder in it (`PrefabLibrary.Search`: every word typed in a prefab's folders and name, by its
file's name without reading it; the first 200 read and shown).

Dragging a prefab into a scene places it where the drop's ray hits the collision (`ViewportViewModel.PlacePrefabAt`); onto a folder's tile
or a crumb moves it there. While it's dragged, a scene that can take it shows where it would go (`ShowPrefabPreview`,
`Rendering/Objects/PrefabPreview`: its instances drawn like the scene draws them, tinted and outlined in magenta, a ring on the drop point,
what the scene hides of it seen through as a silhouette). See [the preview passes](../rendering/renderer.md) for how that's drawn.

The drag is the panel's own, not Avalonia's drag and drop: on Linux Avalonia has no X11 drag protocol and only tells the window the drag
started in, so a floating Prefabs panel's prefabs never reached the scene. `PrefabsView` keeps the pointer and finds the target by the
screen point ([`PrefabDropTargets.Find`](../../TT%20Lab/Views/PrefabDropTargets.cs): the panel's window first, then TT Lab's others, the
first `IPrefabDropTarget` up from what's hit). The cursor is set through the drag window's override (`TopLevel.SetCursorOverride`,
internal, reached by reflection: recheck it after updating Avalonia). The project tree's drag of game objects onto a scene uses the same
targets. More in [the project tree](../editor/project-tree.md).

## Rules and pitfalls

- **Prefabs never keep links to a chunk's instances**; strip them with `StripChunkLinks` when capturing anything new.
- **Read prefab types through `TypeKeys.Resolve`** (`PrefabLibrary.ResolveType`), never compare them as text: a file may name a type by an
  alias or with its assembly.
- **Keep the library's operations inside the library folder.** Folder names come from users.
- **Make content-based identities ignore what differs between placings** (position, rotation, bounding box), or *From the chunks* makes
  duplicates.

## Tests

| Test class | Covers |
|---|---|
| `TT Lab.Tests/Editor/PrefabLibraryTests` | Capturing, placing, placed instances staying in the project through saving and closing |
| `TT Lab.Tests/Editor/PrefabFoldersTests` | Folders, prefabs of the chunks' instances, made again |
| `TT Lab.Core.Tests/Editor/SceneryPrefabsTests` | Prefabs of the sceneries' meshes and LODs |
| `TT Lab.Tests/Editor/PrefabPicturesTests` | Background pictures (with a fake taker: the tests have no GL) |
| `TT Lab.Tests/Editor/PreviewImageTests` | Encoding pictures while the collector runs |
| `TT Lab.Tests/Editor/PrefabDragAndSearchTests` | The panel's drag between windows, the cursor, search |
| `TT Lab.Tests/Editor/PrefabPreviewTests` | What the drop preview shows where |

## See also

- [Chunks](chunks.md), [viewport editing](../rendering/viewport-editing.md) (selection, scenery mode, the cursor)
- [The project tree](../editor/project-tree.md), [shell and docking](../editor/shell-and-docking.md)
- [Links and references](links-and-references.md) (prefabs are holders in the link index)

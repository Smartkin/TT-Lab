# Viewport editing

How a viewport turns a document into things you can see and drag: viewport objects and the providers that make them, layers, the
`EditingContext` with its selection and transform gizmo, snapping, the cameras, the create menu, scenery mode with its mesh placement
and collision editing, collision generation and the scene's cursor. Read it when you show a new kind of data in a viewport, add a tool
or a create menu entry, or change how selection and dragging reach the document. For the renderer underneath see
[README.md](README.md) and [renderer.md](renderer.md); for documents and the property graph see
[../editor/documents-and-property-graph.md](../editor/documents-and-property-graph.md).

## Where in the code

| File or type | What it does |
|---|---|
| [`ViewModels/Interfaces/ViewportObject.cs`](../../TT%20Lab/ViewModels/Interfaces/ViewportObject.cs) | `ViewportObject`: a rendered object and the document nodes it edits; `ViewportObjectCategory` (layers), `ViewportEditMode`, the converters |
| [`Rendering/Providers/ViewportObjectProviders.cs`](../../TT%20Lab/Rendering/Providers/ViewportObjectProviders.cs) | `ViewportObjectProvider<T>`: what a viewport shows of a model class; the registry |
| [`Rendering/Providers/`](../../TT%20Lab/Rendering/Providers/) | One provider per kind of model (`<Type>Objects`), `ViewportVisuals` for plugins, `CameraHandles` |
| [`Rendering/Objects/`](../../TT%20Lab/Rendering/Objects/) | The renderables: `EditableObject` (base), `ObjectInstance`, `OGI`, `Trigger`, `Camera`, `Scenery`, `LodVisual`, `ParticleEmitter`, `LoadWall`, `LinkHull`, `SceneryLight`, ... |
| [`Rendering/EditingContext.cs`](../../TT%20Lab/Rendering/EditingContext.cs) | Selection, the gizmo, group transforms, the cursor, `TransformMode` |
| [`Rendering/Objects/Gizmo/`](../../TT%20Lab/Rendering/Objects/Gizmo/) | `TransformGizmo`, `GroupTransform`, `GizmoMath` |
| [`Rendering/FrameCamera.cs`](../../TT%20Lab/Rendering/FrameCamera.cs), [`FlyCamera.cs`](../../TT%20Lab/Rendering/FlyCamera.cs), [`OrbitCamera.cs`](../../TT%20Lab/Rendering/OrbitCamera.cs), [`FloorGrid.cs`](../../TT%20Lab/Rendering/FloorGrid.cs) | Picking rays, the two camera controls, the single model's floor |
| [`ViewModels/ViewportViewModel.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.cs) | Input, picking, rebuilding objects when the document changes, tools, layers |
| `ViewportViewModel.Dragging.cs` | `SelectionDrag`: a gizmo drag as one history step |
| `ViewportViewModel.SceneryMode.cs` | Scenery mode: placements, placeholders, collision editing |
| `ViewportViewModel.CreateMenu.cs`, `.Commands.cs` | The right-click create menu |
| `ViewportViewModel.Prefabs.cs` | Placing prefabs and dropped game objects, their preview (see [../core/prefabs.md](../core/prefabs.md)) |
| `ViewportViewModel.Blender.cs`, `.GameLaunch.cs`, `.Cutscene.cs` | Edit in Blender, Play in PCSX2, the cutscene editor's viewport |
| [`TT Lab.Core/AssetData/Instance/Collision/`](../../TT%20Lab.Core/AssetData/Instance/Collision/) | `CollisionGeometry`, `CollisionEdits`, `CollisionBuilder`, `CollisionSimplifier`, `CollisionHulls`, `BvhBuilder` |
| [`TT Lab.Core/AssetData/Instance/Scenery/`](../../TT%20Lab.Core/AssetData/Instance/Scenery/) | `PlaceholderShapes`, `SceneryPlaceholders`, `DefaultLights`, the scenery tree |

## Viewport objects

A `ViewportObject` (a record) is what a viewport shows of part of a document:

| Member | Meaning |
|---|---|
| `Render` | The `EditableObject` drawn (made by the provider, usually through `MeshFactory` or `ViewportVisuals`) |
| `DocumentName` | A name unique in the scene (the property's path is one) |
| `Property` | The model's node it's of: what's inspected when it's selected |
| `Position`, `Rotation`, `Scale` or `Transform` | The nodes the gizmo edits, in the game's space (a `Vector3`/`Vector4` position, Euler degrees as a `Vector3`, a `Matrix4`) |
| `PositionConverter`, `RotationConverter`, `TransformConverter` | For nodes that aren't really a position, rotation or transform (below) |
| `Category` | The toolbar layer it's shown and hidden with (`ViewportObjectCategory`) |
| `Mode` | The edit mode it's picked in (`ViewportEditMode.Instances` or scenery) |
| `InspectorRoot` | What the inspector shows when it's selected, instead of the whole resource (a placed mesh shows only itself) |
| `InspectorFocus` | Part of the resource the inspector brings into view (a path's point) |
| `TransformTarget` | Takes the gizmo's drags itself (`IViewportTransformTarget`: `Preview`, `Commit`, `Cancel`), for what isn't a transform in the data |
| `DuplicatedElement` | The list element it stands for: Ctrl+D inserts a copy right after it, Delete takes it out |
| `RenderDependencies`, `Refresh` | Other nodes its visuals use, and how to update them |
| `Draws` | Whether its visuals are made of an asset's data (an instance's model, the sky, a linked chunk's scenery) |

A drag sets the nodes, which is a step of the document's history, and a node changed anywhere else (the inspector, undo) moves the
object again (`ViewportViewModel.ApplyTransformFromData`). Nodes the inspector makes read-only can't be dragged.

**Converters** map nodes that hold something else:

- `ITransformConverter`: a chunk link's load wall is its 4 corners (`LoadWallCorners`), turned into a transform and back.
- `IPositionConverter`: an AI position's radius handle (`AiPositionRadiusHandle`): the node is the radius, the handle's distance from
  the position.
- `IRotationConverter`: a light's direction (`LightDirectionRotation`), whose length the turn keeps.

Objects with a position converter are handles of something their object has: they're picked on their own, never taken by the rubber
band or Ctrl+A, and never moved to the cursor with their object.

**Dependencies**: `Refresh` runs on the UI thread after any of the `RenderDependencies` changed; returning false recreates all objects
of that resource. A link among the dependencies stands for what it links wherever that changes (`ViewportObject.Links`: the asset owning
the changed node, or the one a chunk's view followed). So every instance of an object is made again when its model is picked through
one instance's link or in the object's own editor, and only when the model it draws changed (`ObjectInstanceDataObjects`' `ModelOf`).

Showing a layer calls `Refresh` again, so objects re-hide what their data hides. Objects are made shown and `AddViewportObjects` hides
those of an unticked layer; an object that hides itself when made stays hidden when it's made again with its layer on.

## Providers

What a viewport shows of a document model comes from `ViewportObjectProviders.Of`: the provider registered for the model's class or the
nearest of its base classes with one, nothing otherwise. The core's data classes have no viewport code; all of it is in providers.

```mermaid
flowchart TD
    Doc[Document model] --> Of[ViewportObjectProviders.Of]
    Of --> P{Provider for class<br/>or nearest base}
    P -->|SerializableAsset| SA[SerializableAssetObjects<br/>the asset's loaded data's]
    P -->|LevelChunk| LC[LevelChunkObjects<br/>sky, scenery, links, then resources]
    SA --> Of
    LC --> Of
    P -->|OGIData, SceneryData, CameraData, ...| VO[ViewportObjects]
```

- An asset shows its loaded data's objects (`SerializableAssetObjects`, through `SerializableAsset.LoadedData`).
- A chunk shows its sky's and its resources' (`LevelChunkObjects`), the scenery and links first so the draw order follows the game's
  ([renderer.md](renderer.md#the-scenes-order)).
- Each kind of data has its own provider in `Rendering/Providers/<Type>Objects`: triggers, cameras, AI paths, AI positions, paths,
  positions, chunk links, scenery, object instances, OGIs, materials, skies, the save icon, particles, the default chunk's particles and
  cutscenes.

TT Lab's providers are found in its assembly through `Util/RegistryEntries` (every registry that fills itself from an assembly goes
through it: the assembly searched once, a class that can't be made logged and left out, the static constructor never throwing). A
plugin's are registered with `ViewportObjectProviders.Register` or found as it loads (`RegisterFrom`); a provider for an interface is
refused. See [../core/plugins.md](../core/plugins.md) and [`Plugins/API.md`](../../Plugins/API.md).

A plugin's provider draws with `Rendering/Providers/ViewportVisuals`: `Marker` (a billboard of its colour, in the editing context's
markers' set), `Box` (a volume like a trigger's), `Lines`/`SetLines` (a `PolylineVisual`) and `Model` (an OGI drawn like an object
instance's). Each is an `EditableObject` at the origin for the provider to place. The `ViewportObjectProvider<T>` class's documentation
has a complete example.

### Adding a provider

1. Derive `ViewportObjectProvider<TModel>` for the model class (it needs a constructor without parameters, public or not) and return
   the `ViewportObject`s of `GetViewportObjects(model, viewportContext, property)`. Find the nodes through `property.Find(...)`. It
   runs on the render thread, as the scene is built and whenever the objects are made again: read the model and its nodes, change
   nothing of the document.
2. Pick a `Category`, set the transform nodes the gizmo may edit, and the dependencies and `Refresh` for anything else.
3. Add the type and its provider to `ViewportCoverageTests.ShownTypes`: the tests check every shown type has a provider of its own and
   every provider of TT Lab's assembly is of a shown type.

### Rebuilding objects

When the document changes, `ViewportViewModel.PropertyGraphOnChanged` works out which resources' objects to update:

- A change under a node an object depends on refreshes or rebuilds that object (`IsWithin` compares nodes and walks parents, never
  paths).
- Elements put into or taken out of a resource's lists from anywhere else (undo, the inspector's list buttons) make its objects again,
  once per batch of changes (`QueueStructureRebuild`): otherwise deleting or undoing many placed meshes would make a scenery's
  hundreds of objects again for each. What the viewport puts in itself it shows and selects on its own (`_isPlacingElement`).
- The rebuild reads the resource from its node (`ViewportViewModel.ResourceOf`): a chunk's resources are links, a single asset's viewer
  has the document's own asset at its root.
- A sky picked for a chunk that had none has no objects yet to follow its link, so the chunk's `Skydome` node is rebuilt itself
  (`IsChunkSky`).
- Data replaced whole in any document (a model Blender wrote) makes the objects that `Draws` it again; see
  [renderer.md](renderer.md#how-meshes-are-let-go-of) and [../blender-addon/live-link.md](../blender-addon/live-link.md).

The threading rules of rebuilds are in [README.md](README.md#what-runs-where).

## Selection and the gizmo

`EditingContext` owns the selection and the `TransformGizmo` (translate, rotate and scale handles picked in screen space).

- **A click** selects on release the object whose box (`EditableObject.GetBoundsTransform`, virtual) the ray enters first. A flat
  model's box is given a thickness of 0.01 (`MinimumBoxSize`): no ray hits a box without volume.
- **Dragging from empty space** selects everything whose box centre is in the rectangle (`RubberBand`, drawn by `ViewportView` over the
  viewport). **Shift** adds to or takes from the selection, **Ctrl+A** selects every instance.
- The first object selected gets the gizmo (`EditingContext.SelectedInstance`); the others (`ExtraSelection`) follow its drag: the same
  offset, and turns and scales about the first's place where the drag started (`GroupTransform`, applied to their nodes or matrices).
- **Delete** takes the selection out in one step: instances out of the chunk (the default chunk's collision surfaces stay, with a
  warning), objects standing for an element out of their list (a path keeps at least 4 points; selecting every point deletes the path).
  Handles of other parts stay.
- **Ctrl+D** copies every selected instance in place (`PlaceInstances`), or inserts a copy of the `DuplicatedElement` after it, or
  copies another layout object as a new instance (`AbstractAssetData.CopyFor`).
- AI paths are picked by a thin box along their line that follows their positions (`AiPathVisual.GetBoundsTransform`), drawn brighter
  while selected.

`ViewportViewModel` disables the tools the selection can't use (`ViewportObject.IsTransformSupported`) and stands in the first usable one
for the tool the user chose, which comes back once something that supports it is selected.

Drags are worked out from where they started (not added up frame by frame) and written both to the `EditableObject` and to the viewport
object's nodes, so the inspector follows. The rotation rings turn as far as the mouse goes around the gizmo's centre on screen: the angle
from the last mouse position is added up, so a drag goes past a half turn, with the sign from which way a positive turn moves the
grabbed point on screen.

### A drag is one step that always ends

A gizmo drag is a group of the document's history (`ViewportViewModel.Dragging.cs`, `SelectionDrag`). The group ends whenever the
gizmo's drag ends, whatever ends it (`TransformGizmo.DragEnded`: let go of, given up with Escape or another button, its selection
deselected under it), on mouse up, and when the viewport closes; a new drag ends one left going. `CancelGizmoDrag` puts the selection
back first, so the step takes the moves back and is none.

Rebuilds of the resources being dragged wait for the drag (`SelectionDrag.Defer`) and run after it, reselecting what's selected then.
Without that, a model Blender writes while an instance of it is dragged would make the instance again and deselect it, the drag would
stop without ending its group, and every later change would go into that invisible step.

### Snapping

`GizmoSnapping` snaps the move along the gizmo's axes, the angle and the scale factor to steps counted from the drag's start; holding
Ctrl inverts snapping. The selection gets grids on its three planes with a line every move step. The settings and the grids' switch are
preferences every viewport shares (`UiPreferences.ViewportSnapping`, `ViewportTranslationSnap`, `ViewportRotationSnap`,
`ViewportScaleSnap`, `ViewportGridShown`).

### Keys

| Key | Does |
|---|---|
| Q, T, R, E | Select, translate, rotate, scale tool (`ViewportViewModel.UseToolKey`; ignored with Alt, so Alt+Shift+L stays the tree's Locate) |
| L | Toggle the transform space (local or world) |
| F | Frame the selection |
| Delete, Ctrl+D, Ctrl+A | Delete, duplicate, select all, by the current edit mode |
| Escape | Give up the drag, the rubber band or the triangle being drawn; otherwise deselect (U too) |

## Cameras

- **Chunk viewports fly** (`FlyCamera`): W/A/S/D, Space/C along the world's up, Shift faster; right drag turns around the world's up
  and the camera's side, at most to looking straight up or down and never rolled.
- **Viewers of single models orbit** (`OrbitCamera`) around a `FloorGrid` sized to the model: the camera starts a little above the
  model, right drag turns it without going over the top, the wheel and W/S zoom, A/D pan, Space/C move it up and down.
- The editor's lens is 60 degrees. Picking goes through `FrameCamera.ScreenRay` because the frame is shown mirrored.

## The create menu

A right click that doesn't turn into looking around opens a menu of things to make at the cursor (`ViewportViewModel.GetCreateMenu`),
the cursor first put where the click hit the collision:

- an object instance of the game's wumpa fruit (`DefaultObjectFor`: an object named WUMPA, else one containing it, preferring the
  global package's `REDWUMPA`, else the first object);
- a position, trigger, camera or AI position;
- an AI path between the two selected AI positions (`CreateAiPath`, in the first one's layout), and reversing the selected AI paths
  (`ReverseAiPaths`, one step);
- a chunk link (`CreateChunkLink`: to the first chunk its path may take, the chunk's own package's first, until another is picked, its
  chunk matrix at the cursor, its
  object matrix the inverse, its load wall standing on it);
- a particle emitter (`CreateParticleEmitter`, playing the first system the chunk can use);
- a light of each kind (`CreateLight`), in scenery mode placeholders and collision (below).

Links and emitters are elements put at the end of their resource's list (`CreateElement`, `FindResourceData`), shown and selected like a
placed prefab (`ShowPlacedElement`). New resources go to the scene's cursor, or in front of the camera without one
(`NewResourcePosition`).

## Scenery mode

The toolbar's Instances | Scenery switch (`ViewportEditMode`, `ViewportViewModel.SceneryMode.cs`) picks what the viewport edits. Every
viewport object has the mode it's picked in (`ViewportObject.Mode`); picking, the rubber band, Ctrl+A, Delete and Ctrl+D go by the mode
(`IsPickable`). In scenery mode a Meshes | Collision switch picks what clicks select.

### Meshes

- Every placed mesh or LOD is an object of its own (`SceneryDataObjects.GetPlacementObjects`): a LOD drawn with its closest mesh, a warm
  tint while selected. Its `Transform` is its placement's `Matrix` node and its `DuplicatedElement` its placement. The inspector shows
  only the placement (`InspectorRoot`).
- Placements are picked by their triangles (`PickPlacement`, `PlacementTriangles` in world space), not their boxes, which for big meshes
  covered the ones in front of them.
- `SceneryData.Placements` is in the property graph but hidden in the inspector, so moving, deleting and duplicating placements (copies
  at the end of the list sharing the mesh, `InsertPlacements`) are history steps.
- The menu makes **placeholders** at the cursor (`PlaceholderShapes`: cube, pyramid, cylinder, cone, sphere, plane, ramp, standing on the
  ground, faces counter-clockwise from outside, UVs in units). `SceneryData.CreatePlaceholder` reads them in through a model file like
  the new chunk's ground, so they're meshes of the scenery owned by it, on one checker material per version (`SceneryPlaceholders`,
  made the first time like a Blender material, Blender ID `TTLab_PlaceholderChecker_<platform>`: the ground's two greys, a unit per
  square).
- It also makes copies of the selection around the cursor (`PlaceCopiesOfSelection`) and collision of the selected meshes
  (`GenerateCollisionFromSelection`, below).

### Collision editing

- The collision's vertexes and triangles are **one value** of the graph (`SceneryData.CollisionShape`): a `CollisionGeometry` snapshot
  that's never changed once made. `CollisionEdits` make a new one and the history keeps the old, so tens of thousands of triangles never
  become nodes.
- Its viewport object refreshes by rebuilding the mesh's buffer in place (`MeshFactory.RebuildCollisionMesh`, `ModelBuffer.ReplaceBuild`,
  which frees the old buffers; every copy of the mesh shares the buffer).
- Triangles are picked by a ray from either side (`CollisionEdits.Pick`) and by the rubber band by their middles; Shift adds and takes
  away.
- A selection of triangles is an object of no data (`_trianglePivot`) whose `TransformTarget` moves the selected triangles' corners,
  the triangles sharing them stretching along. The drag is previewed as outlines (`DrawSceneryEditing`) and set once it ends.
- The toolbar's surface picker shows the selection's surface (none when they differ) and puts them on the one picked; new collision goes
  on it.
- The menu adds the placeholder shapes as collision (`AddCollisionPrimitive`), a unit triangle lying at the cursor (`AddFlatTriangle`),
  and a tool draws triangles by three clicks (on the collision or a mesh, snapping to a collision corner within 10 pixels on screen, on
  the last point's level when nothing's hit), each wound away from the camera.
- `EditCollision` makes every edit one step; collision changed by undo deselects the triangles (`FollowCollisionShape`).
- Placeholders as collision, the flat triangle and drawn triangles go through `CollisionEdits.Add`: every triangle as it is.

## Collision generation

Generated collision has to be as coarse as the game's: the player only collides with 32 triangles at a time, and on collision as fine as
a mesh Crash crawls and gets stuck ([../game-reference/collision.md](../game-reference/collision.md#why-collision-must-be-coarse)).
`CollisionBuilder.AddMeshes` (from `CollisionEdits.AddMeshes`) is the C# twin of the add-on's Blender-free `collision_builder.add_meshes`,
step by step: they give the same triangles for small inputs, and only ties of the hulls' faces can go another way in big ones. It:

1. welds corners within `CollisionBuilder.DefaultWeld` (1e-3) into one vertex (the collision's own vertexes stay, new corners join
   them), drops flat triangles and skips ones the collision already has;
2. leaves out parts (triangles joined by corners) lying on other parts or on the collision's own triangles within max(tolerance, half
   the hull distance) and facing the same way (`DropCovered`: grass and water layers a little over the ground, a mesh made again);
3. makes a mesh whose convex hull (quickhull, `CollisionHulls.Build`) stays within the hull distance (`DefaultHullDistance`, 0.5) of it
   into that hull, else its parts' hulls that fit, nearby ones joined nearest first while the joined hull still fits (a raft's planks one
   box, a table's top and legs apart). Gaps narrower than about twice the hull distance get filled; Crash is 1.2 units wide, so passages
   he fits through stay;
4. simplifies hulls by leaving out planes while the shape grows by no more than max(tolerance, half the hull distance) past them, floors
   by the tolerance (`CollisionHulls.Simplify`, through the dual points' hull: an outer shape that never gets thinner);
5. simplifies the rest together, so meshes that meet stay joined, by edge collapses in quadric order while every corner stays within the
   tolerance (`DefaultTolerance`, 0.1) of every plane it took the place of (`CollisionSimplifier`: boundary edges held by planes standing
   on them, no flips or pinches, the collision's own vertexes fixed, floors' planes, normal Y ≥ 0.7, within the tolerance at every step);
6. turns the triangles to the game's winding (normal into the solid);
7. measures the result: where Crash's box (`ReachSide`, `ReachBelow`, `ReachAbove`: his hull's box grown by 0.3 and a frame of
   running) on any floor would still touch more than 24 triangles (`Crowded`, a margin below the game's 32), the mesh is made again with
   twice and four times the tolerance (floors too at the last), never a wider hull distance (`CollisionBuilder.Crowd`, by separating
   axes).

Intricate meshes (a timber frame of 57 beams, terrain of grass shells) can stay crowded; the viewport warns about them with the worst
place, as retail's own collision is crowded in places. A collision made anew has no tree of the game's: the build makes it with
`BvhBuilder` ([../game-reference/collision.md](../game-reference/collision.md#the-tree-and-its-queries)).

## The cursor

The scene's cursor (`EditorCursor`) is where clicking the collision or dropping a prefab put it, and where new things go. It's drawn by
`EditingContext.DrawPrimitives` like Blender's 3D cursor: red and white dashed rings on the three planes with the axes sticking out, a
fixed size on screen, in the overlay layer.

## Other viewport objects worth knowing

- **Lights** (the Lights layer, `SceneryLightVisual`): moved and turned by the gizmo; see
  [drawing-the-game.md](drawing-the-game.md#lights).
- **Link hulls** (`LinkHullVisual`, the "Link hulls" layer): a chunk link's loading zones as `ChunkLinkHull`s, a `Placement` the gizmo
  moves (a box's half extents are its scale) with the corners relative to it; new ones are 2 unit boxes.
- **Load walls** (`LoadWall`): a link's 4 corners through `LoadWallCorners`. A zero wall has no object.
- **Dynamic scenery bounds** (`DynamicSceneryBounds`, the "Dynamic scenery bounds" layer): a dynamic model's box is in its own space, so
  it's drawn through the model's current transform (`DynamicSceneryMesh.ModelTransform`).
- **Scenery bounds** (`SceneryBoundsVisual`): the root cell as a box with a handle on the middle of its top.
- **Cameras' handles** (`Rendering/Providers/CameraHandles`): points, samples, zone boxes and the boss camera's arena
  ([../game-reference/cameras.md](../game-reference/cameras.md)).
- **Paths** are uniform cubic B-splines (`PathGeometry`). Their parameters (`ArcLengths`, `InverseSteps`) aren't shown in the
  inspector; `PathData` makes them again when it's saved or built after the points changed.

## Rules and pitfalls

- New viewport objects go into a provider; never into a data class of the core.
- Picking and anything screen-related goes through `FrameCamera`, because the frame is mirrored.
- A drag must end its history group whatever ends it; anything that rebuilds objects during a drag defers to `SelectionDrag`.
- Large geometry (collision) is one immutable value of the graph, edited by making a new value, never thousands of nodes.
- Handles of a part (position converter) aren't moved with their object to the cursor.
- Keep `collision_builder.py` and `CollisionBuilder` in step: they must make the same collision.

## Tests

In [`TT Lab.Tests/Editor/`](../../TT%20Lab.Tests/Editor/): `ViewportDragTests`, `SceneryModeTests`, `ViewportCreateMenuTests`,
`ViewportSnappingTests`, `SceneryLightEditingTests`, `PrefabPreviewTests`. In [`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/):
`TransformGizmoTests`, `GroupTransformTests`, `ObjectPickingTests`, `AiPathPickingTests`, `AiPositionRadiusTests`, `LoadWallTests`,
`ViewportMathTests`, `FlyCameraTests`, `OrbitCameraTests`, `CameraHandlesTests`, `ViewportCoverageTests`. In
[`TT Lab.Core.Tests/Assets/`](../../TT%20Lab.Core.Tests/Assets/): `CollisionEditsTests`, `CollisionBuilderTests`, `PlaceholderShapesTests`,
`BvhBuilderTests`. The add-on's `tests/test_collision_builder.py`.

## See also

- [README.md](README.md), [renderer.md](renderer.md), [drawing-the-game.md](drawing-the-game.md)
- [../editor/documents-and-property-graph.md](../editor/documents-and-property-graph.md), [../editor/undo-copy-and-paste.md](../editor/undo-copy-and-paste.md)
- [../core/prefabs.md](../core/prefabs.md): prefabs and their previews
- [../game-reference/collision.md](../game-reference/collision.md)

# Model files in TT Lab

TT Lab keeps every kind of 3D data as a TT Lab model file (`.tlm`): a JSON tree of nodes with their arrays in binary data next to it,
which the Blender add-on imports and exports. This page explains how TT Lab reads and writes those files, how the asset data classes
use them, which game values are kept next to what Blender shows so unedited models round-trip byte for byte, how parts find their
materials, and what TT Lab checks when it reads a file. Read it before you change a model data class, add a key to a model file, or
touch how materials reach parts.

The file format itself is specified in [`TT Lab/BlenderTools/TLM.md`](../../TT%20Lab/BlenderTools/TLM.md). Skeletons, joint IDs, exit
points and animations are in [skeletons-and-animations.md](skeletons-and-animations.md). What the game does with models is in
[../game-reference/models-and-animation.md](../game-reference/models-and-animation.md).

## Where in the code

| File or type | What it does |
|---|---|
| [`AssetData/Graphics/TlModel/TlmFile.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmFile.cs) | The file: JSON plus binary data, `Write<T>`/`Read<T>` of arrays through views, `CopyNode`, `Save`, `Load`, `ReadJson` (the JSON alone) |
| [`TlmNodes.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmNodes.cs) | Nodes: kind, name, data, transform; `KeepStored` (the game's matrix while the transform is still the one written) |
| [`TlmTreeNode.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmTreeNode.cs) | A node with its parents, for trees where the hierarchy means something |
| [`TlmJson.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmJson.cs) | Values in JSON the way Blender's custom properties can hold them |
| [`TlmMeshes.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmMeshes.cs) | Rigid and skinned parts, their kept game values and strips |
| [`TlmMaterials.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmMaterials.cs) | A file's materials: the project's material assets parts refer to, what Blender brings of them |
| [`TlmHulls.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmHulls.cs) | Collision hulls (`hull` nodes) |
| [`TlmAnimations.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmAnimations.cs), [`TlmAnimationFrames.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmAnimationFrames.cs) | An OGI's animations, see [skeletons-and-animations.md](skeletons-and-animations.md) |
| [`AssetData/Code/OGIData.cs`](../../TT%20Lab.Core/AssetData/Code/OGIData.cs) | OGIs: skeleton, rigid models, skin, blend skin, exit points, hulls, animations, material slots |
| [`AssetData/Instance/SceneryData.cs`](../../TT%20Lab.Core/AssetData/Instance/SceneryData.cs) | A chunk's scenery: placements, LODs, lights, the root cell, collision and dynamic scenery |
| [`AssetData/Graphics/`](../../TT%20Lab.Core/AssetData/Graphics/) | `ModelData`, `RigidModelData`, `MeshData`, `SkinData`, `BlendSkinData`, `SkydomeData`, `LodModelData` |
| [`AssetData/Instance/CollisionData.cs`](../../TT%20Lab.Core/AssetData/Instance/CollisionData.cs), [`DynamicSceneryData.cs`](../../TT%20Lab.Core/AssetData/Instance/DynamicSceneryData.cs) | Collision and dynamic scenery |
| [`AssetData/Global/SaveIconData.cs`](../../TT%20Lab.Core/AssetData/Global/SaveIconData.cs), [`SaveIconTlm.cs`](../../TT%20Lab.Core/AssetData/Global/SaveIconTlm.cs) | The PS2 memory card icon |
| [`AssetData/Graphics/SubModels/`](../../TT%20Lab.Core/AssetData/Graphics/SubModels/) | `ModelPart`, `Vertex`, `StripParts` |
| [`MeshProcessor/`](../../TT%20Lab.Core/MeshProcessor/) | `Stripifier`, `StripLayout` |
| [`Tools/Blender/BlenderAssets.cs`](../../TT%20Lab.Core/Tools/Blender/BlenderAssets.cs) | Materials and pictures made in Blender: found, changed, made, deleted |
| [`Tools/Blender/ModelUsers.cs`](../../TT%20Lab.Core/Tools/Blender/ModelUsers.cs) | What the game objects drawing a model need of it |
| [`TT Lab/BlenderTools/twin_tech_tools/schema.json`](../../TT%20Lab/BlenderTools/twin_tech_tools/schema.json) | Every key TT Lab writes and every enum the add-on edits |

## Which assets are model files

The asset's data file *is* the model file (`DataExt => ".tlm"`). These assets store their data that way, each with its own top level
type (`TlmAssetType`):

| Asset | Data class | `TlmAssetType` |
|---|---|---|
| OGI (game model) | `OGIData` | `Ogi` |
| Model | `ModelData` | `Model` |
| Rigid model | `RigidModelData` | `RigidModel` |
| Mesh | `MeshData` | `Mesh` |
| Skin | `SkinData` | `Skin` |
| Blend skin | `BlendSkinData` | `BlendSkin` |
| Scenery | `SceneryData` | `Scenery` |
| Dynamic scenery | `DynamicSceneryData` | `DynamicScenery` |
| Collision | `CollisionData` | `Collision` |
| Skydome | `SkydomeData` | `Skydome` |
| Save icon | `SaveIconData` | `SaveIcon` (`SaveIconTlm.AssetType`) |

Rigid models, skins and blend skins are usually parts of an OGI, and meshes and LODs parts of a scenery: those are internal assets made
again whenever their owner's file is read ([../core/assets.md](../core/assets.md#internal-assets)).

Each data class writes its file with a `WriteTlm` (or the class's own writer) that builds a `TlmFile` and nodes, and reads it in its
`LoadInternal` through a `ReadTlm`. A file is written from content made before it's opened (`TlmFile.Save`): opening it first emptied
it when making the content threw. JSON can't hold NaN or infinities, and `TlmFile` names the JSON path of a value that is one.

## Nodes and what the hierarchy means

A node has a `kind`, a `name`, its Twin Tech values in `data` (the same keys the add-on's panels edit) and a transform relative to its
parent. **Names are cosmetic**, and the hierarchy is only read where it means something:

- an OGI's bodies (rigid models), exit points and collision hulls name the joint they follow;
- a scenery LOD's levels are the meshes under it;
- a scenery's placed meshes and LODs are whatever has a mesh anywhere under the scenery root, except the collision and the dynamic
  scenery (`SceneryData.ReadPlacements`). Each keeps the tree node it was in (`Node`) and its place among them (`Order`). A LOD's level
  moved out of its LOD is a placed mesh too.

TT Lab writes a scenery's placements under the root's `Meshes` (kind `scenery_meshes`) and `LODs` (`scenery_lods`) groups, numbered in
their group (`SceneryData.AddPlacementNodes`), so Blender shows two short lists instead of one long one. The add-on gives what's made in
Blender under them their kind by the group they're in (`tlm_blender.role_of`).

Skins and shapes have no transform: the add-on bakes where their object is under the root into the vertexes. An exit point's game
matrix is the node's `matrix`, carried by the add-on without showing it, like the bones' binds. A blend skin has as many shapes as its
mesh has shape keys (`BlendsAmount` is derived from them).

```mermaid
flowchart LR
    Disc[Game item] -->|Import| Data[XData]
    Data -->|WriteTlm| File[.tlm file<br/>JSON + binary]
    File -->|add-on import| Blender
    Blender -->|add-on export<br/>exported_by| File2[.tlm from Blender]
    File2 -->|ReadTlm: keep game values<br/>that still match| Data2[XData]
    Data2 -->|Export| Item[Game item, byte-identical<br/>when nothing changed]
```

## Game values kept next to Blender's

Blender changes values on the way through it (it splits vertexes, renormalizes normals and weights, rebuilds matrices from translation,
rotation and scale). So TT Lab writes the game's values next to what Blender shows and uses them while Blender's still match:

- **Per vertex**: `twin_normal`, `twin_uv` and `twin_shapes` next to the mesh's own; a skin's raw `joints`/`weights` next to the vertex
  groups' `group_joints`/`group_weights`. Blender's weights add up to anything (it scales them to 1 when deforming); TT Lab keeps the 3
  strongest and normalizes them (`TlmMeshes.ToJointInfo`), and the game's stay while the shares match. Normals of zero length always
  stay. The add-on keeps the vertex order and writes a vertex once more for every other value its corners need.
- **In node data**: bounds, joint world transforms, inverse bind matrices, the matrices of exit points and placed scenery, the collision's
  order. They're reused while they still match (`TlmNodes.KeepStored`, `OGIData.IsSamePose`). A node's transform is set as
  translation, rotation and scale; Blender can't hold the slightly sheared matrices the game has, so the stored matrix is used while the
  transform is still the one written for it.
- **Hulls**: the game's planes, axes and edges are kept while the `hull` node's `twin_vertices`/`twin_faces` match its mesh and the node
  has no transform; otherwise the transform is baked and they're worked out like the game's builder
  (`TwinCollisionHull.ComputeFromFaces`).
- **Lights** (in sceneries): a light's node points its Z axis along its direction (the add-on's arrow). The stored `Direction` is kept
  while the node still points along it, and a stored direction of no length (the add-on writes lights made in Blender with one) while the
  node isn't turned. A spot light's cone cosines are made again from its angles when the file's angles changed
  (`SpotLight.ConeCosines`), since the game lights by the cosines.
- **Strips** (`StripLayout`): parts keep the game's strips while they still draw the part's triangles. Everything else, including every
  part made in Blender, gets new strips from `MeshProcessor/Stripifier`. Rigid models flip the triangles ending on an even position of
  their batch, skins the ones ending on an odd position of their strip (a strip starts two vertexes before one that draws after two that
  don't).
- **Xbox parts** (`StripLayout.IgnoresFacing`) have one batch per strip, and skins keep every strip's joint palette (`StripBatch`).
  Their faces are turned by the vertexes' normals (`StripParts.FaceByNormals`); a triangle drawn from both sides keeps one of them turned
  around, and the layout only has to draw the same triangles. `XboxItemFactory.ToStrips` turns PS2-style layouts into strips that draw
  every triangle, with a repeated vertex where the facing would flip.

With all of that, unedited assets round-trip byte-identical: a project round-tripped through Blender builds the same files. Xbox models,
skins and blend skins come back byte-identical but for the unused joint slots' leftovers.

## Materials of parts

Parts refer to the project's `Material` assets by URI (`TlmMaterials`): every chunk's materials and textures are assets of the project,
never internal ones. A scenery's materials are under its chunk's folder, a skydome's in a folder of its own (skies use the same texture
IDs for other pictures, and materials find their texture in their own folder first, see [../core/ids.md](../core/ids.md)).

`TlmMaterials.Use(uri)` gives a material's index in the file; `Get(index, use)` the material of an index; `GetRequired(index, use)` one
for a part that has to be drawn with something: a missing material, or none on a part that needs one, becomes an internal placeholder
of the part's kind.

### What Blender brings

A file the add-on wrote has `exported_by` at its top and may bring materials and pictures made or changed in Blender (TLM.md describes
the entries). Reading it, TT Lab:

1. finds a material or texture made of Blender's by its Blender ID among the ones made for that model (`BlenderAssets.FindMaterial` by
   the `BlenderMaterial` parameter and the part's kind, `BlenderMaterialUse`; `FindTexture` by `BlenderImage`). Each is made for the
   model whose URI its `BlenderOwner` parameter holds (`BlenderAssets.OwnerParameter`); one an earlier add-on made without an owner is
   adopted. TT Lab's own shared materials (Blender IDs starting `TTLab_` or `tt-lab-`, like the placeholders' checker) have no owner;
2. changes it in place (`BlenderAssets.ApplySettings`: the entry's `changed` paths of `data` over what TT Lab has by then, its shaders
   first put in Blender's order by `shader_sources`; `ReplacePicture` for pictures);
3. makes the ones it doesn't have (`BlenderAssets.CreateMaterial`/`CreateTexture`, named `UniqueName`: unique in the package ignoring
   case, ASCII, a picture without its file's extension). A material Blender made for one of the game's models goes into the project's
   package under the game's package's name (`AssetPlacement.ForReadOnlyOwner`, see
   [../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md));
4. deletes the model's materials and pictures the file doesn't use any more once nothing else uses them (`BlenderAssets.DeleteUnused`,
   after builds; a step of an open document's history keeping a link to one, or an open tab showing it, keeps it);
5. writes the file again naming them (`blender_id`, `images: [{blender_id, uri}]`) without `exported_by`, which tells the add-on TT Lab
   took it (`TlmMaterials.Finish`), and makes the editors showing what changed again (`EditorsViewModel.ShowChangedAssets`).

Hot reload's check read takes nothing and writes nothing (`AssetDataScope.IsDryRead`).

### The shader and bucket of a new material

A material made of Blender's gets:

- the shader the game draws the part with (`TlmMaterialUse`): skins and blend skins `LitSkinnedModel` (the only program that takes a
  skin's packets), everything else `StandardUnlit`;
- the render bucket the game's own materials of the kind are in: 2 for opaque ones in a level, 3 in a global package, 16 (unlit) or 14
  when blended;
- pictures at the game's sizes (`TextureData.ResizedForTheGame`: powers of two from 16 to 256, a palette with mips only for the sizes the
  game's tools laid out, `PS2AnyTexture.HasPaletteLayout`).

An earlier add-on's material of a picture without settings brings only the picture; its cut-out (`"alpha": "CLIP"`) tests `GEQUAL`
against the cut-off times 128.

### Skins need the skinned shader

A skin drawn with a StandardUnlit material hangs the game, so a skin or blend skin drawn with a project material whose first
shader isn't LitSkinnedModel (`TlmMaterials.DrawsSkins`) is warned about when the file is read and when it's built
(`TlmMaterials.CheckDrawsSkins`, from `SkinData` and `BlendSkinData.Export`). Not while a project is created
(`AssetManager.IsCreating`): skins two models share are read back while their materials are being written. The add-on refuses one
material drawing a skin and rigid parts. `SkinData` also warns about parts of more than 8000 vertexes.

## Emit colours

A rigid part's vertex has two colours on PS2: its colour (`Colors`) and its emit colour (`EmitColor`), which the lit shaders light (see
[../game-reference/lights-and-shadows.md](../game-reference/lights-and-shadows.md#emit-colours)). A part without emit colours drawn
with StandardLit, LitEnvironmentMap or LitReflectionSurface lights garbage in the game.

- The build writes what the parts have.
- TT Lab warns about a PS2 OGI's rigid part drawn with such a shader without emit colours, saying how to fix it in Blender: when the
  model's file is read (`OGIData.ReadTlm`, not while a project is created or built) and once per build
  (`OGIData.PartsLitWithoutEmitColors`, `ITwinItemFactory.Warned`: the warnings a build gave, shared by its chunks' factories;
  `AssetManager.IsBuilding`).
- The add-on keeps emit colours as a colour attribute of their own, warns about them in its material panel, has an Add Emit Colors
  button and refuses to export such a PS2 model ([../blender-addon/materials.md](../blender-addon/materials.md#emit-colours)). Xbox
  models are never refused.

## OGI material slots

The OGI's inspector lists every material its rigid models, skin and blend skin draw with, one slot each with the parts drawing with it
(`OGIData.MaterialSlots`, `OgiMaterialSlot`, captioned `Slot n · <material>`), like Blender's material slots. Picking another material
for a slot puts it into every one of its parts, in the models' data the OGI's file is written from, as a step of the history; the viewer
draws it at once (the slots are the `RenderDependencies` of the object `Rendering/Providers/OGIDataObjects` makes, whose `Refresh`
forgets the models' meshes in the `MeshService`).

The slots aren't stored: they're made of the parts whenever something reads them and again when the file is read. Reflection walks over
data (`ExtractReferences`, which importing runs while a project is created, `DeletedReferenceFixer`, `PrefabLibrary.StripChunkLinks`)
skip `[JsonIgnore]` properties, because reading the slots reads the models' data.

## New models

- A new OGI (the project tree's Game Model, `AssetDataFactory.CreateOgiData` → `OGIData.MakePlaceholder`) is a cube a unit across
  standing on the ground, the rigid body of its one joint (at the origin with no ID, like the game's roots), on the version's checker
  material (`SceneryPlaceholders.UseCheckerMaterial`, made the first time; squares half a unit so each face shows four), read in through
  a model file like the scenery's placeholders.
- A new chunk's scenery gets a 20 unit checkered ground, its collision, default lights and scenery bounds of the game's size.
- The viewport's scenery mode makes placeholder shapes the same way (`SceneryData.CreatePlaceholder`,
  [../rendering/viewport-editing.md](../rendering/viewport-editing.md#scenery-mode)).

## The save icon

The PS2 memory card icon (`SaveIcon`; `SaveIconData` keeps TwinTech's `PS2SaveIcon`, `SaveIconTlm` reads and writes its file):

- a `save_icon` root with one part: corners that are the same in everything merged into a vertex, the faces in the icon's order, the
  icon turned half a turn about X to stand up;
- its shapes after the first as `shapes` offsets, its texture as the file's one material embedded with its image (128×128, another size
  resized), its animation's keys under `animation.frames`;
- the icon's bytes in `exact`, used while the file still has everything of them (the corners' unread words, a run length encoded
  texture's encoding).

Building writes `Crash.ico` from it (`SaveIcon.ExportToFile`). The retail icon comes back byte-identical through Blender even without
`exact`.

Its editor has a viewport like a model's (`Rendering/Providers/SaveIconDataObjects`, `Rendering/Objects/SaveIconPreview`): the icon
upright on the floor grid, its texture (no asset: `TextureService.SetTexture` keeps it under the icon's URI) times the corners' colours
as fractions of 255. The Animation panel (`SaveIconAnimationViewModel`) plays it the way PS2IODB's player does, whose timing was compared
with the PS2 BIOS: 60 frames a second times `AnimationSpeed`, looping over `FrameLength` (`PlayOffset` unused), whole frames, keys joined
by straight lines with the first and last weight held, every shape times its weight over the weights' sum (the first shape alone while
they add up to nothing). The morphed positions go into a dynamic vertex buffer on the render thread (`SaveIconPreview.ShowFrame`,
`MeshBuilder.BuildRigidVaoFromVertexes(dynamic: true)`).

Blender shows shape keys over the first shape instead, so the add-on writes the first shape's weight as one minus the others' at every
time any of them has a key once the animation changed in Blender (`save_icon.basis_keys`); unchanged, the keys stay as read. An icon
animated in Blender while its `FrameLength` is still 1 (the retail icon has one shape and nothing to play) gets its last key's frame as
its length, with a warning.

## Rules and pitfalls

- **Every key TT Lab writes must be in `schema.json`.** It lists every type's keys (list items' types under `Items`) and the game enums
  the add-on edits. `TlmSceneryTests.EverythingWrittenIsKnownToTheBlenderAddOn` and `SchemaTests` fail when TT Lab writes a key or has an
  enum value it doesn't list. Add new keys there and to the fields in the add-on's `schema.py`; add new node kinds to
  `tlm_blender.KIND_TYPES` and the test's list.
- A field the add-on writes as nothing is left out of the schema's keys; a scenery tree node's lights are left out when they're the
  root's.
- Never store a game value only in Blender's representation if Blender can change it on the way through; keep it next to it and reuse
  it while Blender's still matches.
- Write files from content made in memory first; never open a file for writing before the content is complete.
- Materials of model files are project assets. Don't make them internal.

## Extending it

**A new key in a model file**: write and read it in the data class (through `TlmJson`), add it to `schema.json` and `schema.py`, teach
the add-on's panels about it if it's edited, run `TlmSceneryTests`/`SchemaTests`, and regenerate the fixtures (`TTL_UPDATE_FIXTURES=1`)
and run `tests/blender_roundtrip.py` in Blender if the add-on carries it.

**A new kind of node**: add it to `tlm_blender.KIND_TYPES` and the test's list, give it a role in the add-on (`parts.py` for OGIs,
`tlm_blender.role_of` for sceneries) and document it in TLM.md.

**A new model asset type**: give its data class `DataExt => ".tlm"` and a `TlmAssetType`, write and read the file through `TlmFile`,
let parts refer to materials through `TlmMaterials`, add an importer and exporter in the add-on and a provider for its viewport
([../rendering/viewport-editing.md](../rendering/viewport-editing.md#providers)). The general steps of a new asset type are in
[../core/assets.md](../core/assets.md#adding-a-new-asset-type).

## Tests

- [`TT Lab.Tests/Assets/`](../../TT%20Lab.Tests/Assets/): `TlmFixtureTests` (writes the fixtures `ogi.tlm`, `scenery.tlm`, `save_icon.tlm`
  with `TTL_UPDATE_FIXTURES=1`, and reads back what the add-on exported of them and of its templates), `TlmSceneryTests`,
  `TlmAssetTests`, `SaveIconTlmTests`, `ShaderAnimationTracksTests`.
- [`TT Lab.Core.Tests/Assets/`](../../TT%20Lab.Core.Tests/Assets/): `TlmMeshesTests`, `TlmJsonTests`, `StripTests`, `SchemaTests`,
  `LitPartsTests`, `ModelUsersTests`, `MaterialKeyTests`.
- [`TT Lab.Tests/Editor/`](../../TT%20Lab.Tests/Editor/): `OgiMaterialsTests`, `SaveIconAnimationEditorTests`.
- [`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/): `SaveIconPreviewTests`.
- The add-on's side runs in Blender, see [../blender-addon/README.md](../blender-addon/README.md#tests).

## See also

- [`TLM.md`](../../TT%20Lab/BlenderTools/TLM.md): the file format
- [skeletons-and-animations.md](skeletons-and-animations.md): joints, exit points, animations and their IDs
- [../blender-addon/README.md](../blender-addon/README.md): the add-on's importer and exporter
- [../game-reference/models-and-animation.md](../game-reference/models-and-animation.md): what the game does with models
- [../game-reference/scenery.md](../game-reference/scenery.md): scenery trees and LODs

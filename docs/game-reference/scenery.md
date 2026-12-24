# Scenery

What the retail game does with a chunk's scenery file: the scenery item's tree of placed meshes and LODs, the root cell that holds
the chunk's objects, the fog table it picks, dynamic scenery and LODs. You need it when you change how sceneries are read, edited or
built, or why a chunk's objects behave oddly near its edges. Facts were verified in the PAL executable (`ReadSceneryBase` 0x1e9c78,
the node search `FUN_001ebbf8`, the octant math `FUN_001ebe00`, the instance placement `FUN_001eb250`/`FUN_001fa4b0`,
`DoDynamicSceneryAnimation` 0x1fe640) and checked on every scenery tree of the PS2 and Xbox discs, which TT Lab builds back
byte-identical. The scenery's lights are in [lights-and-shadows.md](lights-and-shadows.md), its collision in
[collision.md](collision.md), its sky in [materials-and-rendering.md](materials-and-rendering.md).

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| The SM2/SMX file | [`PS2AnyTwinsanitySM2`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2AnyTwinsanitySM2.cs), `XboxAnyTwinsanitySMX` | |
| The scenery item | [`ITwinScenery`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/SM/ITwinScenery.cs), `PS2AnyScenery`, `XboxAnyScenery` | [`SceneryData`](../../TT%20Lab.Core/AssetData/Instance/SceneryData.cs) (`Placements`, `TreeNodes`, `BoundsMin`/`BoundsMax`, `TreeDepth`, `Fog`) |
| Tree nodes | [`Common/ScenerySubtypes/`](../../TwinTech/TwinsanityInterchange/Common/ScenerySubtypes/): `TwinSceneryRoot`, `TwinSceneryNode`, `TwinSceneryLeaf`, `TwinSceneryBaseType` | [`SceneryTree`](../../TT%20Lab.Core/AssetData/Instance/Scenery/SceneryTree.cs) (build and flatten) |
| The root cell | `TwinSceneryRoot`'s bounds | [`SceneryBounds`](../../TT%20Lab.Core/AssetData/Instance/Scenery/SceneryBounds.cs) |
| Fog | `ITwinScenery.Fog` | [`SceneryFog`](../../TT%20Lab.Core/AssetData/Instance/Scenery/SceneryFog.cs) |
| Dynamic scenery | [`ITwinDynamicScenery`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/SM/ITwinDynamicScenery.cs), [`Common/DynamicScenery/`](../../TwinTech/TwinsanityInterchange/Common/DynamicScenery/) | [`DynamicSceneryData`](../../TT%20Lab.Core/AssetData/Instance/DynamicSceneryData.cs) |
| LODs | [`ITwinLOD`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/Graphics/ITwinLOD.cs), `PS2AnyLOD` | parts of the scenery's model file, see [../models/README.md](../models/README.md) |

TT Lab keeps a scenery as a `.tlm` model file (see [`TLM.md`](../../TT%20Lab/BlenderTools/TLM.md) and
[../models/README.md](../models/README.md)).

## The scenery file

An SM2 is a section ([files-and-chunks.md](files-and-chunks.md)) of: 0 the scenery item, 1-3 items the game never reads, 4 the
dynamic scenery, 5 the chunk links ([triggers-links-and-navigation.md](triggers-links-and-navigation.md#chunk-links)), 6 a graphics
section with the scenery's textures, materials, models, meshes, LODs and the sky.

The scenery item holds:

| Field | Meaning |
|---|---|
| `HasLights` | The first word's bit 17 (`ChunkFlags::hasLights`): whether the lights follow. The scenery reader takes the first word as the chunk's flags; every SM2 has 0x20000 or 0x30000. |
| `Name` | The scenery's name. |
| `Fog` | Which of the executable's fog tables the chunk uses (below). |
| `UnusedByte` | Never read. |
| `SkydomeID` | The sky to draw. |
| Lights | Ambient, directional, point and spot lights, and `LightOrder` (the Xbox lists them in its own order; the PS2 kind by kind). |
| `Sceneries` | The tree, in the order the game stores it. |

## The scenery tree

The tree is an octree of the root's cell. Each node (`TwinSceneryBaseType`) holds the meshes and LODs placed in it (`MeshIDs`,
`LodIDs`, their `MeshModelMatrices`/`LodModelMatrices` and `BoundingBoxes`), its box and its light bits:

- `BoundsMin`/`BoundsMax`: the node's octree cell grown to hold everything placed under it. The draw culls the node's subtree by
  it, and the search for the node holding a box (`FUN_001ebbf8`) goes by it. The root's box never grows (4 retail meshes of each
  version stick out of it).
- `BoundsCenter` (its W the box's radius) and `BoundsHalfSize`: the tools' values worked out of the corners, never read. The W of
  the corners and the half size is the radius of the parent's cell.
- `LightsEnabler`: only the root's bits are read (which lights light objects, see
  [lights-and-shadows.md](lights-and-shadows.md)).
- The root (`TwinSceneryRoot`) has a `TreeDepth`, handed to the node search that never tests it.
- A node's children are its slots' octants: bit 0 X, bit 1 Y, bit 2 Z, a set bit the lower half, in the game's float math
  (`FUN_001ebe00`). Nodes at the depth are leaves, every node is on the way to something placed, and each is followed by its
  children in slot order.

**How TT Lab keeps and builds it.** `SceneryData.Placements` is a list: each placement's model, matrix, box and the node it's in,
as its octants from the root (`Node`). The root's cell is `BoundsMin`/`BoundsMax`, the depth `TreeDepth` (2 to 5 in retail, 5 for
new sceneries, `SceneryTree.DefaultDepth`). The build makes the tree (`SceneryTree.Build`):

1. A placement stays in its node while the node's cell, grown twice around its middle, holds its box (every retail one does).
2. Other and new placements go down the octants their middle is in while that holds; that's where the tools put 91% of them.
3. A node's box is its cell grown by the world boxes of what's under it; its light bits are the root's.
4. A node's meshes come first, then its LODs, in list order.

The tools rounded the boxes in other ways (x87 or another order of operations; no float or double formula reproduces them), so
importing keeps the game's values of the nodes the build doesn't work out to the bit (`SceneryData.TreeNodes`,
`SceneryTree.Flatten`: 22616 of the 25977 retail nodes, their own light bits only for the 196 whose differ from the root's). They're
used while they're within 1e-5 of the node's size of what's worked out, which keeps every retail tree byte-identical.

### The root cell holds the chunk's objects

The game keeps every instance in the deepest tree node whose cell holds its box (`FUN_001eb250`, `FUN_001fa4b0` with 5e-05 of
play), and an instance in no node is left out of the level's collision checks. So the root's cell has to hold every place objects
go: every retail root is a box around the origin well past its level (the beach's ±210 × ±136 × ±251). A root that only covers a
small flat ground makes the player crawl, unable to jump, and stop at its edge. The collision tree's own root box is never read
(rays and box queries start at its children).

TT Lab edits the root as `SceneryData.Bounds` (a `SceneryBounds`: the middle and half size over the corners). New chunks get
±200 × ±100 × ±200 (`SceneryBounds.DefaultHalfSize`). Reading a file whose root has no cell of its own (made in Blender) or no room
gives it that, grown to 1.5 times the reach of the collision and what's placed (`SceneryData.WidenRoot`, `SceneryBounds.Widen`);
building warns when collision is outside it.

## Fog

`Fog` picks one of the executable's 8 tables of 256 colors (0x2f6ff8 in the PAL one, set up by `FUN_001aeab8`, the same in every
PS2 release). The game draws it over the chunk and switches to the player's chunk's table when the player enters it
(`FUN_0013be10`). `SceneryFog` names them: 0 violet, 1 black, 2 light blue, 3 green, 4 white, 5 light orange, 6 none (alpha 128
everywhere, changes nothing), 7 blue to red. Retail uses 0 to 5. How the PS2 and Xbox draw it is in
[materials-and-rendering.md](materials-and-rendering.md).

## Dynamic scenery

The dynamic scenery item holds models that move on their own (`TwinDynamicSceneryModel`): a mesh (or, with `UsesLod`, a LOD; no
retail model uses one), a bounding box in the model's own space, collision hulls, and an animation. Its version word (0x10009) is
read and never checked.

- `LeftoverInt`: the tools' first word (8 on every retail model); the game sets it to -1 before reading it and never reads it again.
- The animation's settings (`DynamicModelSettings`): seven channels, the position's X, Y and Z, the turns about X, Y and Z, and
  `Shown`, whether the instance is shown (the game shows it once the value goes above a half and hides it once it goes below; a
  static 1 on every retail model). `ChannelCount` (7) becomes a mask nothing tests. `LeftoverByte` (`animated << 4 | static`, 22,
  37, 52, 67 or 82 on retail models) is never read.
- The bounding box is in the model's own space: retail boxes are a few units around the origin while the animation moves the model
  far away. TT Lab's viewport draws them through the model's current transform.

Dynamic scenery is always carried along with what stands on it (instance flag 14, see
[objects-and-instances.md](objects-and-instances.md#state-flags)).

## LODs

A LOD (`ITwinLOD`) is up to several meshes drawn by the camera's distance: `MinDrawDistance` (the nearest it's drawn), `MaxDrawDistance`
(the farthest, -1 no limit), three `SwitchDistances` (where each mesh gives way to the next) and `Meshes`. Every retail LOD's `Type`
is `SquaredDistances` (0x1002): the distances are squared. How TT Lab picks the level to draw is in
[../rendering/drawing-the-game.md](../rendering/drawing-the-game.md).

## Rules and pitfalls

- Keep the root cell large: objects outside every node lose their collision with the level.
- Don't recompute retail node values: `TreeNodes` exists because no formula gives the tools' rounding back.
- A scenery's tree is built, not stored: placements are a flat list in TT Lab and the build makes the nodes.

## Tests

`SceneryTreeTests` (`TT Lab.Core.Tests/Assets`), `SceneryBoundsTests`, `TlmSceneryTests` (`TT Lab.Tests/Assets`), `SceneryFogTests`
(`TT Lab.Tests/Editor`), `DynamicSceneryBoundsTests`, `LodVisualTests`, `GameFogTests` (`TT Lab.Tests/Rendering`), `LightTests`
and `XboxFormatTests.SceneryKeepsItsLightOrder` (`TT Lab.Core.Tests/TwinTech`).

## See also

- [lights-and-shadows.md](lights-and-shadows.md), [collision.md](collision.md), [materials-and-rendering.md](materials-and-rendering.md)
- [../models/README.md](../models/README.md): the scenery's model file
- [../rendering/viewport-editing.md](../rendering/viewport-editing.md): scenery mode

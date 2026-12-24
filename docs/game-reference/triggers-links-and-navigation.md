# Triggers, chunk links and navigation

What the retail game does with a chunk's trigger boxes (and the sound boxes that share their format), its links to other chunks
(drawing, loading, load walls, loading hulls), positions and paths, and the AI navigation (AI positions and AI paths). You need it
when you edit or build these layout elements, or the viewport's handles for them. Facts were verified in the PAL executable
(`ReadBaseTrigger` 0x26eb88, `InitTriggerNode` 0x2081c0, `OfferCamera`, `LoadLinkedChunks` 0x2aa118, the chunk renderer
0x1ea3a8, the nearest point search `FUN_0023c288`) and the decompilation (`MessageTriggerNode`, `instancesection.cpp`). Every
trigger and camera of the PAL, NTSC and Xbox discs is drawn by TT Lab within 1e-5 degrees of the game and built bit-exact.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| Trigger | [`ITwinTrigger`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinTrigger.cs) (`Trigger`, `TriggerMessages`), `PS2AnyTrigger` | [`TriggerData`](../../TT%20Lab.Core/AssetData/Instance/TriggerData.cs) |
| The box (triggers and cameras) | [`TwinTrigger`](../../TwinTech/TwinsanityInterchange/Common/TwinTrigger.cs) | `TriggerData` |
| Trigger flags, activators | [`Enums.TriggerFlags`, `Enums.TriggerActivatorObjects`](../../TwinTech/TwinsanityInterchange/Enumerations/Enums.cs) | |
| Chunk link | [`TwinChunkLink`](../../TwinTech/TwinsanityInterchange/Common/TwinChunkLink.cs), [`TwinChunkLinkHull`](../../TwinTech/TwinsanityInterchange/Common/TwinChunkLinkHull.cs), `PS2AnyLink` (the SM2's links item) | [`ChunkLinksData`](../../TT%20Lab.Core/AssetData/Instance/ChunkLinksData.cs), [`ChunkLink`](../../TT%20Lab.Core/AssetData/Instance/ChunkLink.cs), [`ChunkLinkHull`](../../TT%20Lab.Core/AssetData/Instance/ChunkLinkHull.cs), [`InverseMatrices`](../../TT%20Lab.Core/AssetData/Instance/InverseMatrices.cs) |
| Position | `ITwinPosition`, `PS2AnyPosition` | [`PositionData`](../../TT%20Lab.Core/AssetData/Instance/PositionData.cs) |
| Path | [`ITwinPath`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinPath.cs), [`TwinPathParameters`](../../TwinTech/TwinsanityInterchange/Common/TwinPathParameters.cs) | [`PathData`](../../TT%20Lab.Core/AssetData/Instance/PathData.cs), [`PathParameters`](../../TT%20Lab.Core/AssetData/Instance/PathParameters.cs) |
| AI position | [`ITwinAIPosition`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinAIPosition.cs), `Enums.AiPositionFlags` | [`AiPositionData`](../../TT%20Lab.Core/AssetData/Instance/AiPositionData.cs) |
| AI path | [`ITwinAIPath`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinAIPath.cs), `Enums.AiPathFlags` | [`AiPathData`](../../TT%20Lab.Core/AssetData/Instance/AiPathData.cs) |

## Triggers

A trigger is a box (`TwinTrigger`) and four message numbers (`TriggerMessages`).

### The header

| Bits | Meaning |
|---|---|
| 0-7 | The tools' kind: 50 on most triggers (60, 65, 5 and 100 on a few). The game only tells 0 apart, see sound boxes. In a camera, the camera's priority. |
| 8 | `OnEnter`: the second message to what enters, when the first isn't sent. |
| 9 | `OnStay`: the third message to what stays at every check, and to what enters when neither of the first two is sent. |
| 10 | `OnExit`: the fourth message to what leaves. |
| 11 | `OnEnterOnce`: the first message to what enters, until anything was inside at a check (until the trigger is reset). |
| 12 | `NotPolled`: the trigger's node never checks its box. No retail trigger has it. |
| rest | Never read. Cameras' triggers have bits 18 and 20 set in the levels. |

The trigger's instances (`Instances`, by their index in the trigger's layout) are told the messages along. The node keeps 35
instances and doesn't check (`TriggerData.MaxInstances`).

### What sets it off

`ObjectActivatorMask` is a bit per object type (`TriggerActivatorObjects`: `PlayableCharacter`, `Pickups`, `Crates`, `Creatures`,
`GenericObjects`, `Grabbables`, `PayGates`, `Graples`, `Projectiles`):

- A trigger of the character's bit alone is checked by the player itself every frame, unless it messages what leaves; a trigger of
  no bits by every playable character.
- With other bits the trigger looks for instances of those types every `CheckInterval` seconds (0.3 on nearly every retail trigger,
  stored in ticks by the node, `FUN_001f5428`).
- Cameras need the character's bit. Every camera and 643 of the 678 triggers of a PS2 disc's levels have it, none has no bits.
  New triggers and cameras get the character's bit alone (`TriggerData.NewActivators`); new triggers are kind 50 checked every
  0.3 s, new cameras' triggers `0x140000` with no interval.

### The box and its rotation

The box reaches from `-Scale` to `Scale` around `Position`, turned by `Rotation`, a quaternion stored as x, y, z, then w
(`MatrixFromRotation`'s rows are the columns of its usual matrix, glm's `quat(x, y, z, w)`). `InstancesGrowth` is the tools' list
growth (10), never read.

TT Lab keeps the rotation as degrees about X, then Y, then Z, like an object instance's (`TriggerData.Rotation`, what the inspector,
the gizmo and the viewport use), next to the game's quaternion (`GameRotation`), which the build writes while the angles are still
the ones worked out of it: no float angles give the quaternion's bits back. `GlmExtensions.ToEulerAngles`/`ToEulerDegrees` work the
angles out of the matrix in doubles, because the arc sine of the middle angle in floats makes a quarter turn 89.98°, and at gimbal
lock the turn goes into the first angle.

### Sound boxes

A trigger of kind 0 isn't a trigger node: it becomes one of its chunk's sound boxes (up to 7 a chunk). While the listener is in one,
the sounds take the chunk's box reverb, which scripts set with `SetReverb`. A sound box only reads its box
(`LayoutInstances::RegisterTrigger`), so TT Lab grays out its activators, instances, interval, polling and messages
(`TriggerData.NotASoundBox`), but not a camera's.

## Chunk links

A chunk's scenery file has a links item: every link to another chunk (`TwinChunkLink`).

| Field | Meaning |
|---|---|
| `Path` | The linked chunk's path, written with backslashes on every system. |
| `Visibility` | The flags' low 7 bits as one number (`ChunkLinkVisibility`): 0 hidden, 1 always drawn, 2 (and any value above) drawn through the load wall as a portal. |
| `Keep` | Bits 7-13 as one number (`ChunkLinkFlags::keep`). Nonzero makes a keep link: the linked chunk's objects (its RM) load with this chunk's; a plain link's chunk only gets its scenery. The tools wrote 1, 2 or 3; new links get 2. |
| `LoadsWithoutPlayer` | Type bit 1: a link with hulls loads its chunk while there's no player yet (3 retail links). |
| `ChunkMatrix` | How the linked chunk is drawn before crossing the load wall. |
| `ObjectMatrix` | How objects are moved when they cross the load wall; the inverse of the chunk matrix. TT Lab makes it follow the chunk matrix and the build writes it as the chunk matrix's inverse where it isn't one (`ChunkLink.WrittenObjectMatrix`). |
| `LoadingWall` | The load wall's four corners as a matrix; touching it moves you into the linked chunk. All zeros is no wall (59 of the PAL version's 337 links). |
| `Hulls` | Loading zones, below. |

**Instances moving between chunks.** An instance goes into the chunk of the link of the highest keep above 1 that takes it; else it
stays while its own chunk's scenery has a cell for it; else it goes through the first link that takes it, whatever its keep
(`ChunkUpdateInstanceChunk`). A link takes an instance through its load wall whatever its keep, and a keep link without a wall once
the linked chunk's objects are loaded, where the linked scenery has a cell for it (`LinkTakesInstance`).

**Loading hulls.** A link's hulls are convex hulls (the collision hull format, see [collision.md](collision.md)): the linked chunk
only loads while the player's position is inside one of them (`IsPointInsideHull` reads only the planes). A link without hulls
always loads its chunk. 55 of the PAL version's 337 links have them, all boxes. Each hull's first word has bit 0 set when another
hull follows; the rest is never read. TT Lab keeps a hull as a placement plus corners relative to it (`ChunkLinkHull`), and keeps the
game's own hull while the corners are still where it has them.

**TT Lab's handling of walls.** A zero wall is stored as none and written as none (`ShouldSerializeLoadingWall`); reading a link
puts the zero in first (`[OnDeserializing]`), so links stored without one keep none. New links get a 10 unit square wall standing
where they're made, facing +Z (`ChunkLink.WallAt`). A link's loading without the player is grayed out without hulls.

## Positions and paths

A position is a point (`Vector4`). A path is the control points of a uniform cubic B-spline (`PointList`), a segment per point past
the third, so the game needs at least 4 points (`PathData.MinPoints`). Next to them the game stores every segment's arc length from
the path's start (`ArcLengths`), then 1 over the steps each segment takes (`InverseSteps`), written one array after the other
(`TwinPathParameters`). A segment takes a step per step length of its arc, at least 5 (`PathParameters.GetSteps`); each path has a
step length of its own (0.03 to 4.5 units) that isn't stored anywhere else. TT Lab hides the parameters and works them out again when a
path's points change (`PathParameters`).

An instance lists the positions and paths it uses (its waypoints' keys and paths, by their place). How the game finds them across
layouts is in [objects-and-instances.md](objects-and-instances.md#layouts-and-how-elements-find-each-other).

## AI navigation

A chunk has one table of AI positions and AI paths, which every layout with any makes anew, so they're all in one layout (6 in
retail).

### AI positions

`Position`'s XYZ is where it is. The game's nearest point search (`FUN_0023c288`, used by `SetFocusPositionToNearestPoint`,
`LinkToNearestPoint` and `SetNearestPointFlags`) goes by the coordinates alone. The W is the position's radius, read only by the
`NearestPointEdgeDistanceSquared` condition (`FUN_00225be0`) and `GetShortRoute`'s distance limits (`startRange`/`endRange`: no route
when the start or end is farther than them from the nearest positions' edges), which take it off the distance.

`Flags` (`AiPositionFlags`, bits 1, 2 and 4 in the levels):

| Bit | Name | Meaning |
|---|---|---|
| 0 | `Blocked` | No route goes through it. |
| 1 | `Airborne` | Tested by the scripts' `NodeIsAirborne`. |
| 2 | `AlwaysTaken` | `SetFocusPositionToNearestPoint` takes it however far it is (others within 30 units). |
| 3 | `ScriptFlag3` | Only scripts give it a meaning. |
| 4 | `NeverTaken` | `SetFocusPositionToNearestPoint` never takes it. |
| 5 | `Attached` | Set by the game while an instance is attached to the position (`AttachToAiPosition`). No retail position has it. |
| 6 | `ScriptFlag6` | Only scripts give it a meaning. |

`SetNearestPointFlags` switches bits 0-2; searches with flags ask for some and rule some out.

### AI paths

A path joins two AI positions of the layout (`PositionA`, `PositionB`, by their index). `ChunkA`/`ChunkB` are the tools' chunk
indexes, which the game replaces with its own when it links the navigation. `Flags` (`AiPathFlags`) say which routes may take it (a
route request's bits 17-24 each rule out paths with one) and what the conditions find on it:

| Bit | Name | Meaning |
|---|---|---|
| 0, 1 | `Unused0`, `Unused1` | Set together by the tools on a sixth of the paths, never read. |
| 2 | `NeedsJump` | Requests with bit 17 rule it out. |
| 3 | `NeedsLongJump` | Bit 19. |
| 4 | `NeedsHighJump` | Bit 18. |
| 5 | `NeedsFlying` | Bit 20; with bit 24 only paths with one of bits 5-8 are taken. |
| 6-8 | `ScriptFlag6`-`ScriptFlag8` | Bits 21-23; only scripts give them a meaning. |

## Rules and pitfalls

- A trigger's message bits are read in the order 11, 8, 9, 10 for the first to fourth message: don't renumber `TriggerMessages`.
- Never convert a trigger's quaternion through float Euler angles and back for unedited data; keep `GameRotation`.
- A camera's trigger "kind" is its priority; a sound box (kind 0) only has its box.
- The fields TT Lab shows of a trigger's header (`Kind`, `NotPolled`, the message bits) aren't stored:
  `TriggerData.DeriveFromHeader` works them out from the header in every constructor and on deserialization.
- AI positions and paths must stay in one layout per chunk (`AiPositionData.CheckAiLayouts`).

## Tests

`TriggerRotationTests`, `ChunkLinkMatrixTests` (`TT Lab.Core.Tests/Assets`), `ChunkLinkHullTests`, `ChunkLinkWallTests`,
`PathDataTests`, `CameraDataTests` (`TT Lab.Tests/Assets`), `LoadWallTests`, `AiPathPickingTests`, `AiPositionRadiusTests`
(`TT Lab.Tests/Rendering`), `LayoutItemTests`, `CollisionHullTests` (`TT Lab.Core.Tests/TwinTech`).

## See also

- [cameras.md](cameras.md): camera triggers and subtypes
- [objects-and-instances.md](objects-and-instances.md): layouts, how elements refer to each other
- [scenery.md](scenery.md): scenery cells that take instances
- [collision.md](collision.md): the hull format
- [files-and-chunks.md](files-and-chunks.md): where links live and how chunks load

# Cameras

What the retail game does with a chunk's cameras: the trigger box that offers a camera, its two subtypes (where the camera looks
and where it stands), the flags telling the camera controller what to take, and how cameras blend. You need it when you change
camera data, its inspector, or the viewport's camera handles. Facts were verified in the PAL executable (`FollowCameraTarget`,
`FollowCameraPositioner`, the camera controller `FUN_00274e08`, the subtypes' methods) and the decompilation.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| Camera | [`ITwinCamera`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinCamera.cs), `PS2AnyCamera`, `XboxAnyCamera` | [`CameraData`](../../TT%20Lab.Core/AssetData/Instance/CameraData.cs) |
| Its trigger | [`TwinTrigger`](../../TwinTech/TwinsanityInterchange/Common/TwinTrigger.cs) (`CamTrigger`) | `CameraData`'s trigger, see [triggers-links-and-navigation.md](triggers-links-and-navigation.md) |
| Subtypes | [`Common/CameraSubtypes/`](../../TwinTech/TwinsanityInterchange/Common/CameraSubtypes/): `CameraSubBase`, `CameraPoint`, `CameraPoint2`, `CameraLine`, `CameraLine2`, `CameraPath`, `CameraSpline`, `CameraZone`, `BossCamera`, `SplineArmCamera`, `OrbitCamera` | foreign types in the inspector |
| What the game stores next to the geometry | | [`CameraGeometry`](../../TT%20Lab.Core/AssetData/Instance/CameraGeometry.cs), [`SplineSampleWord`](../../TT%20Lab.Core/AssetData/Instance/SplineSampleWord.cs) |
| Viewport handles | | [`Rendering/Providers/CameraHandles`](../../TT%20Lab/Rendering/Providers/CameraHandles.cs), `CameraArenaVisual` |

## A camera

A camera is a trigger box, two subtypes and a block of settings. When the player is inside several camera triggers, the game takes
the one of the highest priority, keeping the one in use on a tie (`OfferCamera`); a camera's trigger "kind" byte is its priority.
Cameras need the playable character's bit in the trigger's activator mask, or they are never taken. The camera's trigger has bits 18
and 20 set in the levels, never read; new cameras' triggers are `0x140000` with no check interval.

Each subtype is worked out from the player's position:

| Slot | Property | Gives | Without one |
|---|---|---|---|
| First | `CameraLookAt` (`CameraLookAtType`) | The point the camera looks at (`FollowCameraTarget::TakeCamera`) | Looks at the player |
| Second | `CameraPositioning` (`CameraPositioningType`) | Where the camera stands (`FollowCameraPositioner::TakeCamera`) | Follows the player from behind |

Most of the game's cameras with a subtype only have the second, and all six boss cameras are second ones (a boss camera in the
first slot turns the camera behind the player to look past them).

### Subtypes

`ITwinCamera.CameraType` gives each its ID:

| ID | Class | What it does |
|---|---|---|
| 0x1C02 | `CameraPoint` | A fixed `Point`. |
| 0x1C0B | `CameraPoint2` | Between the target and `Point`: `Mode` 0 (`ShareOfTheWay`) the `Distance`'s share of the way from the target to the point, 1 (`FromTheTarget`) that many units from the target towards it, 2 (`NoFurtherThanThePoint`) the same but no further than the point. Other values leave the camera where it was. Retail uses 0 and 1. |
| 0x1C03 | `CameraLine` | Slides along `LineStart`-`LineEnd` to the player's nearest point, plus the base `Offset`. |
| 0x1C0D | `CameraLine2` | Slides along the line by the player's flat distance between `NearDistance` and `FarDistance`. Between them the game adds `NearDistance` to the share, a retail bug every camera of the kind avoids by having 0 there. |
| 0x1C04 | `CameraPath` | Along `PathPoints`, the same uniform cubic B-spline as AI paths, with the same `ArcLengths` and `InverseSteps` (see [triggers-links-and-navigation.md](triggers-links-and-navigation.md#positions-and-paths)). |
| 0x1C06 | `CameraSpline` | Sampled: `Samples` a `StepLength` apart with unit `Tangents`, `ArcLengths`/`InverseSteps` like a path's, and `SplineFlags`. |
| 0x1C0F | `CameraZone` | Where the player is within the flat `TargetBox`, across and along it, is where the camera goes within `CameraBox`. |
| 0xA19 | `BossCamera` | An arena camera (below). |
| 0x1C09 | `SplineArmCamera` | A camera at the end of an arm along a spline. No retail camera has one; its read takes only the base's follow values and offset. |
| 0x1C0C | `OrbitCamera` | Around a centre at the target's height, the scripts' top-down mode's. No retail camera has one; its read takes only the four bytes of its follow flags. |

**The base** (`CameraSubBase`): every subtype's `Follow` (`FollowMode`, the low two bits of its word; the others are never read)
tells the camera rig's point followers how to move to its points: 0 and 3 `Straight` there, 1 `OwnWay` at their default rate
(every retail camera but the zones, which have 0), 2 `AtRate` at `FollowRate` (a share of the way a second). Only lines, paths,
splines (with `TakesOffset`) and spline arms read the `Offset`. Zones don't have the follow values in their files at all, nor orbit
cameras their rate and offset, and TT Lab's inspector leaves them out (`ForeignPropertyAttributes` keyed on the subclass).

**Spline samples.** A sample's W is a word (the decomp's `SampleWord`, `SplineSampleWord` in TT Lab):

| Bits | Meaning |
|---|---|
| 24 | The sample passes: it has no values of its own. |
| 8-23 | An offset along the curve: n × 50/32768 − 50 units. `SplineFlags` bit 0 (`TakesOffset`, the only bit the game reads) replaces it with the subtype's `Offset`. |
| 0-7 | A share of the way toward the target: n × 5/128 − 5. |
| 25-31 | Never read. |

Values are taken between the samples that have them; every retail spline's ends have them. A W of 0 reads as −50 and −5, so new
samples get the passing word and new end samples the neutral key 0x7FFF80 (`SplineSampleWord.NeutralKey`).

**Zones.** A box (`CameraBox`, `TargetBox`) is five vectors: the plane it lies in (its normal, across × along, and a leftover W,
never read), its across and along axes, its corner and its sizes (X across, Y along). The game maps points through them
(`CameraZone::At`'s `BoxFractionsOf` and `BoxPointAtFractions`); TwinTech's `CameraBoxTransform`/`TargetBoxTransform` are the
boxes as matrices (across × size X, a thin thickness, along × size Y) for the viewport.

**Boss cameras.** The target goes into the arena's space through `WorldToArena`; while its height is between 0 and `Orbit.X` the
camera stands `Orbit.Y` from the arena's axis in the target's direction, at its height plus `Orbit.Z`, and goes back to the world
through `ArenaToWorld`. With `UsesDistanceCurves` the radius and height offset follow the target's distance from the axis instead
(`RadiusBlend`, `NearHeightOffset`, `FarHeightOffset`, `DistanceIncludesHeight`); `TurnLimit` caps how far the camera goes around a
frame (`BossCamera::LimitTurn`). The game reads both matrices and uses each as the other's inverse; retail pairs agree to 6e-6.
TT Lab makes `WorldToArena` read-only, following `ArenaToWorld` (`InverseMatrixChange`), and the build writes it as the inverse
where it isn't one.

## The camera's flags

`Flags` (`ITwinCamera.CameraFlags`) tell the camera controller what to take from the camera (`FUN_00274e08`):

| Flags | Effect |
|---|---|
| `SetsPitch`, `SetsYaw`, `SetsFov`, `SetsDistance` | Hand the three angle blenders and the distance `PitchStart`/`PitchEnd`, `YawStart`/`YawEnd`, `FovStart`/`FovEnd` (65536ths of a turn; the blenders' names come from the levels' usual values: 20°, half a turn, 32°) and `DistanceStart`/`DistanceEnd` (5, 10, 4.5 units), as the two targets of a blend over `BlendTime` seconds. |
| `ValuesAlongGeometry` | The start and end values are those at the start and end of the camera's line, path or spline, by how far along it the target is. |
| `BlendsInFromYaw`, `BlendsInFromPitch`, `BlendsInFromDistance` | Replace the yaw's, pitch's and distance's ranges with `BlendInYaw`/`BlendInPitch`/`BlendInDistance` whenever the yaw is at least as near `BlendInYaw` as `YawStart` (`MainCamera::NearerBlendIn`, every frame the camera is taken): a camera entered from that side keeps looking that way. |
| `NoBlendIn` | Cuts in instead of blending. |
| `CutsFromSameKind` | Cuts between two cameras that both have it. |
| `SetsTargetFollowRate`, `SetsPositionFollowRate` | The rig's point followers move the look-at point and the camera's place at `TargetFollowRate`/`PositionFollowRate` (shares of the way a second). |
| `SetsYawSpeed` | The yaw blender turns at `YawSpeed`. |
| `NeedsRunningCamera` | Taken only after another camera the frame before. |
| `IgnoresPlayerState` | Without it, a new camera is only taken on foot while the character is on the ground (`FUN_001434a0`). |
| `SecondCameraAtParameter` | The second subtype gives its position at the controller's parameter instead of for the target's position. |
| `Steers`, `NoProbes` | The follow camera's probes on (it steers around walls) or off. |
| `GivesTargetBox`, `TargetBoxUnturned` | `TargetBoxMin`/`TargetBoxMax` is the box the look-at point sits in, its middle from the followed object, turned with it unless `TargetBoxUnturned`. |
| `FramesInstances` | The look-at point moves toward the trigger's instances by `FramingShare`, up to `FramingDistance`. |
| `HoldsStill`, `KeepsHeight`, `OnlyLooksAtTarget`, `Tilts`, `BlendsWhenNear`, `BlendsAlongLine`, `SkipsViewCheck`, `AlwaysTakesValues`, `AddsExtraYaw` | The follow camera's behaviours (each member's `[Description]` says what). |
| `Unused1` (bit 1), `Unused14` (bit 14) | Bit 14 is never read; bit 1 only by a switch back nothing starts. |

Without their flags, the target box and the framing values are the tools' memory. TT Lab grays out every value whose flag is off
(`ReadWhen`, `CameraData.ReadWith*`).

`Switches` (`CameraSwitches`, 0 on nearly every camera): `SecondSlot` (a camera for the character's death: taken only once the
character died, shown while it's dead), `KeepsProbesWhileIgnoring`, `ResetsController`. `Group`: cameras of different nonzero
groups don't replace each other.

## Rules and pitfalls

- A camera's trigger kind is its priority, not the trigger kind ordinary triggers have; TT Lab captions it Priority in cameras
  (`EditorCaptionIn`).
- Keep what the game stores next to geometry consistent: `CameraGeometry` works out a path's and spline's parameters, a spline's
  tangents and step, and the boss camera's other matrix when the geometry changes, and keeps the game's values otherwise, so unedited
  cameras stay byte-identical.
- Rotations of camera triggers are like other triggers' (see [triggers-links-and-navigation.md](triggers-links-and-navigation.md#the-box-and-its-rotation)).

## Tests

`CameraSubtypeTests` (`TT Lab.Core.Tests/TwinTech`), `BossCameraMatrixTests`, `TriggerRotationTests` (`TT Lab.Core.Tests/Assets`),
`CameraDataTests` (`TT Lab.Tests/Assets`), `CameraHandlesTests` (`TT Lab.Tests/Rendering`).

## See also

- [triggers-links-and-navigation.md](triggers-links-and-navigation.md): trigger boxes, paths
- [../rendering/viewport-editing.md](../rendering/viewport-editing.md): camera handles in the viewport

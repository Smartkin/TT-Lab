# Objects and instances

What the retail game makes of a game object and of its instances placed in a chunk's layouts: object types and what each needs,
instance property lists, state flags, behaviour slots and the events that start them, how layout elements find each other, and
instance templates. You need it when you edit objects or instances, change what the build checks, or add an object type's rule.
Facts were verified in the PAL executable and the decompilation (`instancefactory.cpp`'s `MakeTypeNode`, `MakeAgentObjectNode`
and `GameFactoryStandIn`, `properties.cpp`'s `CopyFrom` and `PropertyExtras`, `instancesection.cpp`, the callers of
`RunAgentEvent`); every object and instance of the NTSC, PAL and Xbox discs passes TT Lab's checks.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| Game object | [`ITwinObject`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Code/ITwinObject.cs), `PS2AnyObject`, `XboxAnyObject` | [`GameObjectData`](../../TT%20Lab.Core/AssetData/Code/GameObjectData.cs), the type rules [`ObjectTypes`](../../TT%20Lab.Core/AssetData/Code/Object/ObjectTypes.cs), slot events [`BehaviourSlotEvents`](../../TT%20Lab.Core/AssetData/Code/Object/BehaviourSlotEvents.cs) |
| Trigger message (object's) | [`TwinObjectTriggerBehaviour`](../../TwinTech/TwinsanityInterchange/Common/TwinObjectTriggerBehaviour.cs) | [`ObjectTriggerBehaviourData`](../../TT%20Lab.Core/AssetData/Code/Object/ObjectTriggerBehaviourData.cs) |
| Object instance | [`ITwinInstance`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinInstance.cs), `PS2AnyInstance` | [`ObjectInstanceData`](../../TT%20Lab.Core/AssetData/Instance/ObjectInstanceData.cs) |
| Instance template | [`ITwinTemplate`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Layout/ITwinTemplate.cs), `PS2AnyTemplate` | [`InstanceTemplateData`](../../TT%20Lab.Core/AssetData/Instance/InstanceTemplateData.cs) |
| Instance state flags | [`Enums.InstanceState`](../../TwinTech/TwinsanityInterchange/Enumerations/Enums.cs) | flags editors, their hints from `EnumMembers` |
| Tagged values | [`TaggedValue`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TaggedValue.cs) | `TaggedProperty`, `TaggedPropertyFieldViewModel` |
| Layout numbering | | [`LayoutIndexes`](../../TT%20Lab.Core/Assets/Factory/LayoutIndexes.cs), [`ChunkLayouts`](../../TT%20Lab.Core/Assets/Instance/ChunkLayouts.cs) |

The inspector's reactions to type changes are in TT Lab's
[`GameObjectDataFields`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/GameObjectDataFields.cs) and
[`ObjectInstanceDataFields`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/ObjectInstanceDataFields.cs).

## Objects

An object is its type and sub type, its name (the game only goes by IDs), header counts, slots, resource lists, trigger messages,
default instance values and a command pack:

| Part | Meaning |
|---|---|
| `Type` | What the game makes of its instances (below). |
| `SubType` | Header bits 12-19. Only pickups read it. |
| `ExitPointCount` | Header bits 0-5: how many exit points the game makes for each instance, indexed with no check. |
| `JointIdCount` | Header bits 6-11 (`reactJoints`): how many joint IDs the instances' animators bind, see [models-and-animation.md](models-and-animation.md). |
| `OGISlots` + `AnimationSlots` | Model slots: a model and an animation each. Every instance reads its object's first model slot (one of none, 65535, is fine). |
| `BehaviourSlots`, `ObjectSlots`, `SoundSlots` | Slots scripts and the engine refer to by index. |
| `TriggerBehaviours` | Trigger messages: a message, a starter and which behaviour runner it starts on (bit 24 of the word). |
| `InstanceStateFlags`, tagged/float/int properties | What instances made from the object get (`HasInstanceProperties`: the template block is present). |
| `RefObjects`, `RefOGIs`, `RefAnimations`, `RefCodeModels`, `RefBehaviours`, `RefUnused`, `RefSounds` | Resources the object lists. Every agent reads its object's resource references with no check. `ReferencesResources` says the object lists any. |
| `BehaviourPack` | Commands run when an instance of the object is created. |

Each slot list, the trigger messages and each instance property list hold 255 at most: the header counts them in bytes.

### Object types

The game makes every instance's property holder, part, agent and nodes by its object's type. Each type's class keeps a fixed share
of each of the instance's three property lists (tagged values, floats, ints) and puts what's past them aside in 7 words
(`PropertyExtras`, `ObjectTypes.MaxExtraProperties`) with no check, counting each kind's difference from its share in a byte:

| Type | Tagged | Floats | Ints | Waypoints | Notes |
|---|---|---|---|---|---|
| `Character` | 9 | 56 | 3 | yes | A playable character, see below. |
| `Pickup` | 0 | 1 | 2 | no | Reads the sub type. |
| `Crate` | 0 | 3 | 2 | no | Falls with a gravity of its own. |
| `Creature` | 1 | 6 | 3 | yes | Enemies and characters walking routes; third integer the hit points. |
| `GenericObject` | 0 | 1 | 2 | yes | A scripted prop. |
| `Grabbable` | 1 | 4 | 2 | yes | What Nina's claw locks onto: first integer 1 a hook, else a count of positions to land on. |
| `PayGate` | 0 | 1 | 3 | no | A wumpa toll gate, third integer the fruit; no retail object is one. |
| `Graple` | 0 | 18 | 2 | no | Nina's claw rope; moves its model's joints 0 and 1 (needs 2 joint IDs). |
| `Projectile` | 0 | 1 | 2 | no | Driven by the projectile code model its first integer picks. |

Rules that follow from the game's code:

- **Property lists**: the share is never cleared, so what an instance lacks is whatever the heap had. A kind past its share while
  another is short wraps the byte round to hundreds of values copied over memory (`ObjectTypes.PropertyProblem`).
- **Every instance's second integer** is its near distance (0: thinned while unseen, 255: never), read from its own list with no
  check (`NearDistanceProperty`). Float 0 is the mass of scripts' physics bodies; int 0 the actor subtype scripts test (a
  character's playable character, a grabbable's kind, a custom pickup's or projectile's slot).
- **Waypoints**: only characters, creatures, generic objects and grabbables get them (`HasWaypoints`); the game appends any other
  instance's positions and paths to nothing.
- **Characters**: the instance's first integer is the playable character (`ObjectTypes.PlayableCharacters`): 0 Crash, 1 Cortex,
  2 Crash without probes (a Crash 2 units high), 3 Nina, 4 none (no controls drive it), 5 the Mecha-Bandicoot. It goes into the
  progress's table of characters with no check, and a second instance of a kind stands in for the first. The character code reads
  exit points 0-10 (the Mecha-Bandicoot's up to 16), joint IDs up to 28 and the model's animator, none checked
  (`CharacterNeeds`); every retail character has 11 exit points and 29 joint IDs, the Mecha-Bandicoot 18 and 33.
- **Sub types**: only pickups read them. 16 and 17 make a custom pickup that a pickup code model drives through the slot in int 0
  (`PickupObjectNode`; 16 without its instance's properties). Any other object with 16 or 17 gets its collision pinned and a
  pickup's timer written into its node. The tools wrote the code model's kind (17, `KindPickup` 0x11, on the red wumpa; 18,
  `KindProjectile` 0x12, on projectiles) and 1 on everything else; nothing reads those.
- **Types past the projectile** get no agent, and the game reads nothing past them (`MakeTypeNode`).

TT Lab builds refuse what the game can't take: a sub type 16 or 17 on another type, template or instance lists that wrap or
overflow, a graple of fewer than 2 joint IDs, positions or paths on a type without waypoints, a character that isn't a playable one
or whose object lacks the exit points, joint IDs or an animated first model. It writes an object without model slots one of none,
and an instance without a second integer its object's values, with a warning. When an object's type changes in the inspector, the
object gets what the new type needs (`ObjectTypes.Fit`: lists filled to the type's share with the type's most common retail
values, Crash's for a character).

## Instances

An instance belongs to one of its chunk's 8 layouts (see below) and holds:

| Field | Meaning |
|---|---|
| `Position` | Where it is in the chunk. |
| `RotationX/Y/Z` | 65536ths of a turn; the game reads each whole signed word (`GetRotationXYZ`). TT Lab edits degrees. |
| `Instances` | Instances of its layout it links to (the scripts' linked objects); its attachments node keeps 16 and leaves out the rest (`LinkToAgent`). |
| `Positions`, `Paths` | Positions and paths of its layout: its waypoints' keys and paths, each list counted in a byte. |
| `InstancesGrowth`, `PositionsGrowth`, `PathsGrowth` | The tools' list growth (10), never read. |
| `ObjectId` | Its object. |
| `RefListIndex` | The starters' receiver it is (the low byte, `SetReceiverInstance`), -1 none. |
| `SpawnScriptId` | The starter its agent runs whenever it starts (its graph's ID minus 1), 0xFFFF none: the object's behaviour slot 0 then. |
| `StateFlags` | See below. |
| `TaggedProperties`, `FloatProperties`, `IntProperties` | Its property lists (see object types). |

**Tagged values** in the property lists are an int, an angle or a float, or another property's index (bits 1-2 the type, bit 0
the index flag, see [behaviour-scripts.md](behaviour-scripts.md#commands)); the tools left a few raw words of no valid type. TT Lab
keeps the word and edits it as text the way scripts write tagged arguments (`Float(x)`, `Angle(x)` in degrees, `Prop(n)`,
`Raw(0x...)`, a plain number keeping the value's type).

### State flags

`Enums.InstanceState`. The engine reads bits 0-18; every member's `[Description]` says what it does (they're the inspector's
tooltips).

| Bit | Name | What the game does |
|---|---|---|
| 0 | `Deactivated` | Its agent puts the instance to sleep: not drawn, left out of hit searches. |
| 1 | `CollisionActive` | Ray casts and the characters' collision find it. |
| 2 | `Visible` | Drawn while awake. |
| 3 | `ShadowActive` | Casts its shadow (see [lights-and-shadows.md](lights-and-shadows.md)). |
| 4 | `CarriesRiders` | Sets the instance's flag 14: characters on its collision hulls move with it while its matrix isn't scaled, rigid bodies landing on it ride its movement (with `TracksMovement`). Dynamic scenery always has it. |
| 5 | `TracksMovement` | Keeps its previous frame's transform. |
| 6 | `PersistentFlag` | A persistent flag slot of its chunk (scripts' `IsLoadZoneStateSet`). |
| 7 | `FlagInChunkStore` | That flag kept in the chunk's own store. |
| 8 | `ReceivesTriggerSignals` | Hits reach it: its agent hears attacks. |
| 9 | `CanDamageCharacter` | Hits back the characters attacking it. |
| 10-14 | `SolidToBodySlam`, `SolidToSlide`, `SolidToSpin`, `SolidToTwinSlam`, `SolidToThrownCortex` | Stops those attacks (a crate with `SolidToSlide` is unbreakable). |
| 15 | `Targettable` | The target lock can pick it. |
| 16 | `CanAlwaysDamageCharacter` | Always hits back; its script never hears of attacks or contacts. |
| 17 | `BulletsBounceBack` | Projectiles bounce off it. |
| 18 | `SnapsToGround` | Placed on the ground when created (a ray from 1 above to 7 below, plus its float property 5). |
| 19-31 | `SoftFlag19`-`SoftFlag31` | No engine code reads them. Scripts test any bit with `SoftFlagSet(n)` (condition 67), and the retail creatures', drones', bats' and penguins' scripts read 19-31 as options of their instances. |

## Behaviour slots

The game starts an object's behaviour slot by its number (none past the object's count). Slots 0-10 are every agent's events
(`AgentBehaviourSlot`, the AgentLab names in brackets):

| Slot | Started when |
|---|---|
| 0 `OnSpawn` | The instance starts without a spawn script of its own: made, reset, spawned by a script, `RestartDefaultBehaviour`. |
| 1 `OnTrigger` | Another instance's script runs `TriggerLinkedObjects` on the instances linked to it (generic objects also `OpenAllLinkedFurniture`/`CloseAllLinkedFurniture`; pickups that don't fly to the player also while the player is within 1.5 units). |
| 2 `OnDamage` | A contact message (surfaces and water touched as a physics body, `CreateDamage`, `DamageOriginator`, `HitInstancesInBoxes`): with damage only, but pickups and creatures take any, playable characters lose hit points instead, projectiles drop them. Also hard physics hits of crates (over 5, which break unless `SolidToSlide`), creatures and characters (over about 14). |
| 3 `OnTouch` | Walked into by a playable character; some physics hits (crates by the impulse's direction, creatures and characters over about 3.2, generic objects while walked into). |
| 4 `OnHeadbutt` | Hit from below. |
| 5 `OnLand` | Landed on; a falling crate onto another crate with `SolidToBodySlam`. |
| 6 `OnGettingSpinAttacked` | Spun into. |
| 7 `OnGettingBodyslamAttacked` | Body slammed, or touched by the second of two tied characters; a falling crate onto a crate without `SolidToBodySlam`. |
| 8 `OnGettingSlideAttacked` | Slid into. |
| 9 `Slot_9` | Nothing starts it (the tools filled it with copies of hit handlers). |
| 10 `OnGettingThrownAttacked` | Touched by a playable character the other one threw. |

Slots 3-8 and 10 are the playable characters' attacks: they reach an instance with `ReceivesTriggerSignals` and without
`CanAlwaysDamageCharacter`, scripts switch the kinds with `SetAttacksTaken`, and nothing attacks a graple.

Past slot 10 only some types have events: playable characters 11-110 (`CharacterEvent`, the claw's, the gun's, the vehicles';
Crash's own scripts start 20, 21, 30, 44, 45, 79, 84, 85, 102 and 104), crates 11 (falling), 12 (landed), 13
(`TriggerAllNitroCrates`) and 15 (checkpoint released), and the graple 11-17 (told by Nina's claw). Every other slot only runs when
a script starts it (`RunScriptSlot`, `RunSlotBehaviourOnLinked`, a state's `[UseObjectSlot]`). `BehaviourSlotEvents.Of(type, slot)`
holds all of these, and the inspector captions each slot with it (`Behaviour Slot 3 · Touched`).

## Layouts and how elements find each other

A chunk has 8 layouts. The game doesn't name them; `ChunkLayouts` names them after what retail keeps in each: 0 main, 1 and 4
cameras, 2 and 5 crates (and wumpa fruit, gems), 3 extra actors, 6 AI navigation, 7 only the default chunk's collision surfaces.

The game numbers a layout's elements of a kind in the order it reads them, and the build writes them by ID, so references are
places, not IDs (`LayoutIndexes`):

- Building a chunk gives each layout element its place among the chunk's elements of its kind and layout (`ExportTwinID` while
  `LayoutIndexes.Current` is in use). A gap in the IDs would otherwise make every reference past it point at the next element.
- **Positions and paths** are one list per chunk, the layouts' one after another. The chunk's own layouts (0-2 and 7) find
  positions from the list's start, the others past the positions of the last own layout before them that has any
  (`PositionReference`, `ChunkEntry::OtherLayoutPosition`); paths are found from the start (`PathReference`), and only those of
  layouts read before.
- **Instances, triggers and cameras** find instances among their own layout's (`InstanceReference`). AI paths find their positions
  in the chunk's one AI table (`AiPositionData.CheckAiLayouts`). Retail never crosses a layout, and the build refuses what the
  game can't find.
- **Collision surfaces**: every chunk's collision finds the default chunk's surfaces by ID, so they must be numbered without gaps
  (`CollisionSurfaceData.CheckPlace`; a new surface fills the lowest gap). See [collision.md](collision.md).

New elements get the lowest free ID among their kind of their layout of their version's chunk (`TwinIdGeneratorServiceInstance`).
More on IDs in [../core/ids.md](../core/ids.md).

## Instance templates

Templates (the startup chunk's crates, pickups and grass) hold an object, the starters they list, state flags and property values.
The game reads them into a table nothing looks up again (`LoadInstanceTemplate` 0x26ddb8), so every value is the tools'. Their
copies of the object's header bytes (type, sub type, exit point and joint ID counts) and list headers are written again from the
object when TT Lab builds (`InstanceTemplateData.Export`).

## List limits

| List | Limit | Why |
|---|---|---|
| An object's slot lists, trigger messages, instance property lists | 255 | Counted in bytes. |
| An instance's linked instances | 16 | `LinkToAgent` leaves out the rest. |
| An instance's positions, paths | 255 | Counted in a byte. |
| Extra properties past the type's share | 7 | `PropertyExtras` allocates 7 words, no check. |

TT Lab's inspector stops adding at these limits (`[EditorParam(DocumentCollectionViewModel.MaxCount, n)]`) and the build refuses
longer lists (`AbstractAssetData.CheckCount`).

## Tests

`ObjectTypeBuildTests` (`TT Lab.Tests/Build`), `ObjectTypeTests`, `BehaviourSlotTests`, `TaggedPropertyEditorTests`,
`TriggerMessageRunnerTests` (`TT Lab.Tests/Editor`), `LayoutIndexesTests` (`TT Lab.Core.Tests/Build`),
`ObjectTemplateBlockTests`, `LayoutItemTests` (`TT Lab.Core.Tests/TwinTech`).

## See also

- [behaviour-scripts.md](behaviour-scripts.md): starters, spawn scripts, runners
- [triggers-links-and-navigation.md](triggers-links-and-navigation.md): triggers, AI positions and paths
- [models-and-animation.md](models-and-animation.md): model slots, exit points, joint IDs
- [../core/chunks.md](../core/chunks.md), [../core/ids.md](../core/ids.md)

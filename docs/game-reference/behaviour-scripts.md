# Behaviour scripts

What the retail game does with its behaviour bytecode: graphs and their states and bodies, how a body is picked, starters,
control packets, commands and their arguments, and what the game never reads. You need it to understand what a script compiles
to, why the AgentLab language looks the way it does, and which leftovers in the game's files can be dropped. The language is in
[../twintech/agentlab.md](../twintech/agentlab.md), the compiler in
[../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md). Facts here were verified in the PAL executable and the
decompilation (`twinsanity-reversed`'s `include/game/commands.h`, `conditions.h`), and every script of the PAL archive, the NTSC
disc and the Xbox disc round-trips through TT Lab's decompiler and compiler.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| Behaviour graph | [`PS2BehaviourGraph`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Items/RM2/Code/AgentLab/PS2BehaviourGraph.cs), `XboxBehaviourGraph` (`ITwinBehaviourGraph`) | `BehaviourGraph` asset, [`BehaviourGraphData`](../../TT%20Lab.Core/AssetData/Code/Behaviour/BehaviourGraphData.cs) (the script text) |
| State | `PS2BehaviourState` (`ITwinBehaviourState`) | in the script |
| Body | `PS2BehaviourStateBody` (`ITwinBehaviourStateBody`) | in the script |
| Condition | [`TwinBehaviourCondition`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TwinBehaviourCondition.cs) | in the script |
| Command | `PS2BehaviourCommand`, `XboxBehaviourCommand` | in the script |
| Control packet | [`TwinBehaviourControlPacket`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TwinBehaviourControlPacket.cs) | in the script |
| Starter and assigners | [`TwinBehaviourStarter`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TwinBehaviourStarter.cs), [`TwinBehaviourAssigner`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TwinBehaviourAssigner.cs) | the graph's script (`starter { }`), `BehaviourGraph.StarterId` |
| Command pack (an object's) | `PS2BehaviourCommandPack` | an object's command pack script |
| Command sequence | `PS2BehaviourCommandsSequence` (`ITwinBehaviourCommandsSequence`) | `BehaviourCommandsSequence` asset |
| Tagged value | [`TaggedValue`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/TaggedValue.cs) | scripts, instance properties |
| Command and condition tables | [`AgentLabDefs`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/AgentLabDefs.cs), the `.lab` files | |

## Where the bytecode lives

A chunk's code section has a behaviours section ([files-and-chunks.md](files-and-chunks.md)) whose items alternate: an even ID
is a starter, the odd ID after it its graph. A graph runs only when something starts it: a starter, an object's behaviour slot, a
state's child, a trigger message, a script command. The behaviour commands sequences section holds command sequences, and every
object keeps a command pack of its own.

## Graphs, states and bodies

A graph is its name, its states and the index of its start state. Each state has a header halfword and each body a header word:

| State bit | Meaning |
|---|---|
| 0-4 | Number of bodies (31 at most) |
| 5-9 | Small leftover numbers of the tools; never read |
| 10 | The first body is the completion body |
| 11 | Interrupting: the conditions are evaluated while the child behaviour runs |
| 12 | The child is one of the object's behaviour slots |
| 13 | Never read |
| 14 | The state has a control packet |
| 15 | Another state follows |

After the header comes the child, a signed halfword: a graph's ID, a slot's index with bit 12, or -1 for none.

| Body bit | Meaning |
|---|---|
| 0-7 | Number of commands (255 at most) |
| 8 | Restart: a jump to the body's own state enters it again |
| 9 | The body has a condition |
| 10 | The body jumps to a state (an index follows) |
| 11 | Another body follows |

A condition is a word (bits 0-15 the condition's index, bit 16 inverted, bits 17-31 a 15 bit parameter) and three floats: the
time window, the threshold and the weight.

### How the game picks a body

Every update the game evaluates the conditions of the current state's bodies:

1. A body passes when its condition's result is **above** its threshold, or below it when the condition is inverted. There is no
   greater-or-equal.
2. Among the passing bodies, the one with the largest `(result - threshold) * weight` runs. Retail scripts have `1 / threshold` as
   the weight.
3. The body runs its commands in order, then jumps to its state if it has a jump. With bit 8 a jump to its own state enters the
   state again (its child behaviour and timer restart); without it a jump to its own state doesn't re-enter it.

Special conditions:

- **Condition 2** ("else") is the fallback: its body runs when no other body passes.
- **The completion body**: with state bit 10 the first body runs when the state's control packet or child behaviour finishes.
  Its condition is never evaluated: `BestBody` starts past it and `RunBody` reads none of it. Retail stores condition 0 there (the
  always-passing condition). A state with bit 10 and no bodies would have the game read a first body through an empty list.
- **The window** (the condition's first float) is read only by the event conditions: they pass when the event happened within that
  many seconds. It is never a check interval.
- **Interrupting** (state bit 11) keeps the conditions evaluated while the child behaviour runs; a passing body ends the child.
- A condition reads its parameter only where its check does (38 of the 294 conditions). The others have 0 there.

### Starters

A starter lets a graph start on its own when its object gets an event. It's a list of assigners: who takes part when the behaviour
starts. The first assigner is the object running the graph, and holds the graph's index (the first assigner's `Behaviour`, the
graph's ID plus one: two past the starter's own ID in every retail starter). Further assigners name agents that commands address by
their index (see designators).

| Assigner field | Read? |
|---|---|
| `AssignType`: `ME`, `LINKED_OBJECT`, `GLOBAL_AGENT`, `HUMAN_PLAYER`, `ORIGINATOR` | Yes |
| `RefListIndex` | For `GLOBAL_AGENT`: the low byte of the instance's `RefListIndex` it is (65535 when unused) |
| `AssignLocality`, `AssignStatus`, `AssignPreference` | Never; retail has `ANYWHERE`, `ANYSTATE`, `ANYHOW` |

A starter is only in the chunks whose objects list its graph (TT Lab's build puts it into those chunks, `BehaviourGraphData.AddStarter`).
Instance templates and instances' spawn scripts refer to starters (the ID before their graph's, but for two retail starters: AltEarth's
0xBFE of graph 0xBED and labext's 0xF6C of 0xF65). An instance's spawn script is the starter of the graph its agent runs whenever
it starts; without one the agent runs the object's first behaviour slot. The graph's header byte after its ID is its priority; with a
starter, the starter has a priority of its own (retail graphs' own are 0, 1 or 3).

### Behaviour runners

An instance has two behaviour runners updated every frame; its spawn script runs on the first. A trigger message's bit 24 says which
runner the message's behaviour starts on (the decomp's `ObjectNodeBase::OnTriggerMessage`). A starter isn't forced onto a runner: it
takes over while its priority is higher than what runs there, or the same with another starter (`BehaviourRunner::QueueStarter`).
TT Lab shows this as the message's Behaviour Runner, Replace Current Behaviour or Run in parallel (`ObjectTriggerBehaviourData`).

## Control packets

A control packet moves the object while its state lasts. Its layout: a count of data bytes, a count of floats, a version halfword
(6), a settings word, the floats, then the data bytes.

| Settings bits | Setting |
|---|---|
| 0-2 | `Space` (`WORLD_SPACE`, `INITIAL_SPACE`, `CURRENT_SPACE`, `TARGET_SPACE`, `PARENT_SPACE`/`CHASE_SPACE`, `INITIAL_POS`, `CURRENT_POS`, `STORED_SPACE`) |
| 3-6 | `Motion` (`NO_MOTION`, `CONSTANT_VEL`, `ACCELERATED`, `SPRING`, `PROJECTILE`, `LINEAR_INTERP`, `SMOOTH_PATH`, `FACE_DEST_ONLY`, `DRIVE`, `GROUND_CHASE`, `AIR_CHASE`, ...) |
| 7-10 | `ContinuousRotate` |
| 11-12 | `AccelerationFunction` |
| 13-20 | `Translates`, `Rotates`, `TranslationContinues`, `TracksDestination`, `InterpolatesAngles`, `YawFaces`, `PitchFaces`, `OrientsPredicts` |
| 21 | Always set |
| 22-26 | `KeyIsLocal`, `UsesRotator`, `UsesInterpolator`, `UsesPhysics`, `ContinuouslyRotatesInWorldSpace` |
| 27-29 | `Axes` |
| 31 | `Stalls` |

The data bytes are 23 entries (`ControlPacketData`: `Selector`, `KeyIndex`, `MoveSpeed`, `TurnSpeed`, `RawPosX/Y/Z`, `Pitch`,
`Yaw`, `Roll`, `Delay`, `Duration`, `TumbleData`, `SpinData`, `TwistData`, `RandRange`, `Power`, `Damping`, `AcDist`,
`DecDist`, `Bounce`, `SyncUnit`, `JointIndex`), each the index of the float slot holding its value, 0xFF for none, or 0x80 plus n
for the instance's float property n. `Selector`, `KeyIndex`, `SyncUnit` and `JointIndex` are integers, the rest floats.

## Commands

A command is a word (bits 0-15 its index, bit 24 another command follows, other bits kept as read) and as many argument words as
the command table's size for its index says (the size less 12, over 4). The PS2's and the Xbox's tables differ for 9 commands, see
[../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md#the-xbox-commands).

Arguments are dwords of four kinds:

- **floats**, **ints** and **hex words** (ints whose bits mean something: flags, packed fields);
- **tagged values**: bits 1-2 the type (0 int, 2 angle, 4 float), bit 0 set when bits 3-31 are an index into the instance's
  property list instead of a value. A literal float keeps its bits with the low three cleared, a literal int is shifted up by three,
  an angle is a float in radians;
- **packed words**: flags, bytes and halfwords the game reads with masks and shifts (the definitions' fields).

### What the game never reads

The decompilation shows which words and fields each command's class never reads (its `unusedN` members, and pointers the game sets
itself). Retail scripts have leftovers there: the NTSC tools' uninitialized memory (0xCD bytes) or other values. On the NTSC disc
alone there are 34348 unread words, 79454 packed words with unread bits that aren't the filler, and 116 unread condition parameters
that aren't 0. None of them changes what the game does, so TT Lab writes the NTSC filler (0xCDCDCDCD) and 0 there. A motion block's
first 15 words are only unread where none of its layouts reads them, since the script picks the layout by its kind.

### References in arguments

Where a command or condition reads an object's ID, a collision surface's ID, a particle system's index or a cutscene's word, the
definitions say so:

- The game finds an object by its ID's low 15 bits (most places mask with 0x7FFF); some places compare the whole ID.
- Some places make an instance of the object: SpawnResidentAgent (8) and SpawnResidentAgent2 (112), AttachSpring's end (80),
  CreateCrateContents (512) and Shoot (548), the decomp's `CreateInstance` callers. The object has to be loaded wherever the script runs, so TT Lab's build brings it into
  the chunks the script is built into.
- Places have values of their own meaning: none (often 0xFF or 0xFFFF) and any.
- Some lists are read only below a count another field gives (`countedBy`), and RequestFocus has a hanging list read below its own
  count while the list's count isn't 0.
- Collision surfaces are found in the default chunk's table, particle systems in the default chunk's list by index (see
  [particles.md](particles.md)), cutscenes by `QueueObjectVideo`'s word (see [cutscenes.md](cutscenes.md)).

### Designators

Many commands take a byte that picks an agent:

| Value | Agent |
|---|---|
| below 0xDE | The starter's receiver of that index |
| 0xF2 | The player |
| 0xF4 | The originator |
| 0xF6, 0xFC | The focus position |
| 0xF8 | AgentRef1 |
| 0xF7 | AgentRef2 |
| 0xFB | The focus object |
| 0xFD | The next key |
| 0xFE | The current key |
| 0xFF | None |

## Command packs and sequences

- An object's **command pack** is a plain list of commands the game runs for the object (TT Lab compiles it with
  `AgentLabCompiler.CompileCommands`, the `AgentLabCommandsOnly` editor parameter).
- A **command sequence** drives a code model: its key is the kind (`Pickup` 0x11, `Projectile` 0x12), its index in global storage,
  a command pack per game state (`GameReservedIds`: `PUP_STATE_INACTIVE` 562, `PUP_STATE_IDLE` 570, ..., `PRO_STATE_TRAVEL` 596,
  ...) and creation commands. See [objects-and-instances.md](objects-and-instances.md#object-types) for which objects use them.

## Rules and pitfalls

- Scripts never compare with `>=` or `<=`: the game only compares greater than (and inverts).
- Don't rely on `window` as a check interval: only the event conditions read it.
- A completion body has to be the first body; its condition is never read.
- Graph IDs are odd, starter IDs even and (almost always) one less. See
  [../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md#starters-and-ids).
- Commands differ between versions: game objects, their instances and behaviours are bound to their version
  ([../core/projects.md](../core/projects.md)).

## Tests

`AgentLabTests` (`EveryCommandKeepsWhatTheGameReads`, `EveryConditionKeepsWhatTheGameReads`, `ElseAndCompletionBlocksCompileToTheGamesConditions`,
`FirstBodiesRunOnCompletionAreCompletionBlocksWhateverTheirCondition`, `UnreadValuesAreTheFiller`, `MotionBlocksKeepWhatEveryKindReads`),
`BehaviourGraphTests`, `AgentLabReferenceCompileTests` in `TT Lab.Core.Tests/TwinTech/`; `BehaviourStarterTests` and
`TriggerMessageRunnerTests` in `TT Lab.Tests`.

## See also

- [../twintech/agentlab.md](../twintech/agentlab.md), [../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md)
- [objects-and-instances.md](objects-and-instances.md): behaviour slots, instance properties and flags scripts test
- [files-and-chunks.md](files-and-chunks.md): which chunks hold which behaviours

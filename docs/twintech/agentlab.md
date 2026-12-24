# The AgentLab language

AgentLab is the text form TT Lab gives Crash Twinsanity's behaviour bytecode: AI graphs (behaviours with states), their
starters, objects' command packs and the command sequences of pickups and projectiles. Projects store behaviours as script text,
the build compiles them, and unpacking a disc decompiles the game's bytecode into scripts that compile back to the same bytes.
This page is the language as a script writer sees it. The implementation is in [agentlab-compiler.md](agentlab-compiler.md), and
what the game does with each part of the bytecode in [../game-reference/behaviour-scripts.md](../game-reference/behaviour-scripts.md).

The commands and conditions a script can use, with their parameters, are in the definition files
[`ActionDefinitionsPs2.lab`](../../TwinTech/AgentLab/ActionDefinitionsPs2.lab),
[`ActionDefinitionsXbox.lab`](../../TwinTech/AgentLab/ActionDefinitionsXbox.lab) and
[`ConditionDefinitions.lab`](../../TwinTech/AgentLab/ConditionDefinitions.lab). The editor's completion (Ctrl+Space) and hover
hints show the same information.

## A behaviour graph

```agentlab
[StartFrom(Idle)]
[Priority(20)]
behaviour COM_EXAMPLE {
    const LIVES = 1;

    starter {
        assigner = {
            AssignType = ME;
        }
    }

    state Idle() {
        if IsCollidable() > 0.5 {
            window = 0.2;
            AddLives(LIVES);
            execute Done;
        }
        else {
            execute Done;
        }
    }

    state Done() {
    }
}
```

This is the shape of the template a new behaviour graph starts with (`BehaviourGraphData.Template` in
[`BehaviourGraphData.cs`](../../TT%20Lab.Core/AssetData/Code/Behaviour/BehaviourGraphData.cs), which has comments explaining
every part). The pieces:

| Part | Syntax | Meaning |
|---|---|---|
| Attributes | `[StartFrom(State)]`, `[Priority(n)]`, `[GraphPriority(n)]` | The state the behaviour starts in (the first state without it); the priority (the starter's when the behaviour has one, 0 without the attribute); the graph's own priority next to a starter's (0, 1 or 3 in retail). |
| Header | `behaviour NAME { ... }` | The graph. Its body holds consts, a starter, control packets and states, in any order. |
| Const | `const NAME = value;` | A named value, usable wherever a value goes. Consts may name other consts in any order, but not themselves. |
| Starter | `starter { assigner = { ... } ... }` | Lets the behaviour start on its own when the object gets an event. Without it the behaviour only runs when another script runs it. |
| Control packet | `packet NAME { settings { ... } data { ... } }` | How a state moves the object while it lasts. |
| State | `state Name(child) { bodies }` | A state, optionally running a child behaviour. A state without bodies ends the behaviour. |
| Body | `if Condition(param) > threshold { ... }`, `else { ... }`, `completion { ... }` | What runs when its condition passes. |

### Starters and assigners

A starter's first assigner is the object itself, the one running the behaviour (`AssignType = ME;`). More assigners name other
agents that commands address by their index (see designators below).

| Field | Values |
|---|---|
| `AssignType` | `ME`, `LINKED_OBJECT`, `GLOBAL_AGENT`, `HUMAN_PLAYER`, `ORIGINATOR` |
| `RefListIndex` | For `GLOBAL_AGENT`: the instance's `RefListIndex` it is (the low byte), not an object |
| `AssignLocality`, `AssignStatus`, `AssignPreference` | Never read by the game; the decompiler only writes them when they aren't `ANYWHERE`, `ANYSTATE`, `ANYHOW` |

A starter needs at least one assigner: the game reads its first.

### States

```agentlab
[ControlPacket(Hover)]
[Interrupting]
state Patrol(COM_GENERIC_CREATURE_WALK) {
    completion {
        execute Idle;
    }
    if GotUserMessageEquals(3) > 0.5 {
        execute Hit;
    }
}
```

- The child behaviour in the parentheses runs while the state lasts. It's a behaviour's name, a string (a URI, or a name that
  isn't a plain identifier, `"COM-ODD NAME"`) or a number. Empty parentheses mean none.
- `[UseObjectSlot(SLOT)]`: the child is the behaviour the object has in that slot (`OnSpawn`, `OnTrigger`, `OnDamage`, `OnTouch`,
  `OnHeadbutt`, `OnLand`, `OnGettingSpinAttacked`, `OnGettingBodyslamAttacked`, `OnGettingSlideAttacked`, `Slot_9`,
  `OnGettingThrownAttacked`, then `Slot_11` up). A child behaviour written next to it is left out, with a warning. Hovering a
  slot's name says what starts it; see [../game-reference/objects-and-instances.md](../game-reference/objects-and-instances.md#behaviour-slots).
- `[ControlPacket(NAME)]`: the packet moving the object while the state lasts.
- `[Interrupting]`: the state's conditions keep being evaluated while its child behaviour runs, and a passing body ends it.

### Bodies

Every update the game evaluates the conditions of the state's bodies. A body passes when its condition's result is above the
threshold (`>`), or below it (`<`, the condition inverted). Among the passing bodies, the one with the largest
`(result - threshold) * weight` runs its commands top to bottom, then goes to the state its `execute` names.

```agentlab
if SoftFlagSet(19) > 0.5 {
    weight = 4.0;
    restart = true;
    TriggerLinkedObjects({on = true});
    execute Patrol;
}
```

Inside a body, in this order:

1. Values, a statement each: `window = x;` (only the event conditions read it: they pass when the event happened within that many
   seconds; it's never a check interval), `weight = x;` (1 / threshold without it), `restart = true;` (a jump to the body's own
   state enters it again, restarting its child behaviour and timer). `else` and `completion` bodies also take `threshold = x;`
   (0.5 without it); an `if` body's threshold is after its comparison.
2. Commands.
3. `execute State;`, optional.

`else { ... }` runs when no other body of the state passes. `completion { ... }` runs when the state's control packet or child
behaviour finishes; it has to be the state's first body.

The conditions are in `ConditionDefinitions.lab` (`condition IsCollidable() : 1;`). A condition only takes a parameter where the
game's check reads one (`SoftFlagSet(int bit)`, `GotUserMessageEquals(int message)`, `FocusActorEquals(int<object> objectId)`);
the parameter is an integer of 15 bits.

### Control packets

```agentlab
packet Hover {
    settings {
        Space = WORLD_SPACE;
        Motion = CONSTANT_VEL;
        Translates = true;
        Rotates = false;
    }
    data {
        MoveSpeed = 2.5;
        KeyIndex = 1;
        Delay = InstanceFloat[3];
    }
}
```

Settings are the packet's switches: `Space`, `Motion`, `ContinuousRotate`, `AccelerationFunction` and `Axes` take their enum's
values, the rest (`Translates`, `Rotates`, `TranslationContinues`, `TracksDestination`, `InterpolatesAngles`, `YawFaces`,
`PitchFaces`, `OrientsPredicts`, `KeyIsLocal`, `UsesRotator`, `UsesInterpolator`, `UsesPhysics`,
`ContinuouslyRotatesInWorldSpace`, `Stalls`) are `true` or `false`. Data are values by name (`Selector`, `KeyIndex`, `MoveSpeed`,
`TurnSpeed`, `RawPosX/Y/Z`, `Pitch`, `Yaw`, `Roll`, `Delay`, `Duration`, `TumbleData`, `SpinData`, `TwistData`, `RandRange`,
`Power`, `Damping`, `AcDist`, `DecDist`, `Bounce`, `SyncUnit`, `JointIndex`): integers for `Selector`, `KeyIndex`, `SyncUnit` and
`JointIndex`, floats for the rest, or `InstanceFloat[n]`, the instance's float property `n` (0 to 125). The data and settings
names are only for packets: elsewhere they aren't values ("Delay isn't a value").

## Commands and arguments

A command is `Name(arguments);`. Its parameters are in the definitions, for example:

```
action AddLives(int lives) : 92;
action RunScriptSlot(request { int slot : 16, bool runner, ~int unused17 : 15 }) "..." : 124;
action QueueObjectVideo(int<cutscene> cutscene, ~float unused2) : 180;
```

| Parameter type | Written as |
|---|---|
| `float` | A float literal (`1.0`, `-0.0`, `1E+30`), or a hex literal for its raw bits. |
| `int` | An integer, decimal or hex. |
| `tfloat`, `tint`, `tangle` (tagged) | A literal of the parameter's type (an angle in degrees), or `Prop(n)`, the instance's property `n` read when the command runs. `Float(x)`, `Int(n)` and `Angle(deg)` give a literal of another type, `Raw(0x...)` the bits as they are. The low 3 bits hold the tag, so a float literal keeps 21 bits of precision. |
| Packed, `name { fields }` | `{field = value, ...}`: any order, a field left out is 0 (a reference field's none, else its any), `{}` for none. A plain number isn't accepted for a packed parameter. |
| `~` (unread) | Not written at all: the game never reads it. |

```agentlab
DoAnimation({slotCount = 1, blendTimeGiven = true}, Prop(2), 1.0, 0.0, 0.0, {slots0 = 0, slots1 = 255, slots2 = 255, slots3 = 255});
RunScriptSlot({slot = 12});
```

Fields are `int` (unsigned), `sint` (signed) or `bool`, from bit 0 up; the symbol pass checks each value fits its field. Inside
the braces, completion suggests the fields.

### Values

- Literals: integers (`12`, `0x1F`), floats (`0.5`, `2.0`, `-0.0`; a number with `.` or an exponent), `true`, `false`, strings in
  single or double quotes (no escapes; a string runs over lines to its closing quote).
- Consts of the script, and enum values where an enum goes (`AssignType`, packet settings). A const may hold an enum value; it's
  then accepted where that enum goes and nowhere else.
- Operations: `+ - * /` with the usual precedence, grouping from the left. Integer arithmetic stays 32 bits (dividing by zero and
  integers past 32 bits are errors); a float makes the result a float. Consts' values, fields' values and packet data take
  operations as they are; an argument, a condition's parameter, a threshold and a body's values take one in parentheses:
  `AddLives((LIVES + 1));`.
- Values nest at most 256 deep.

### References

Some arguments, fields and condition parameters refer to something: the definitions write it after the `int`, for example
`int<object, none = 0xFF> object : 16`. The kinds are `object` (a game object by ID), `surface` (a collision surface of the
default chunk), `particle` (a particle system of the default chunk, by index) and `cutscene` (a recorded cutscene). There, a
script writes:

- the name of what it refers to (`QueueObjectVideo(BEACH_INTRO);`), or a string when the name isn't a plain identifier or for a
  URI (`"res://..."`) when the name finds something else;
- a number;
- `none` or `any`, where the place has those meanings (the definitions' `none = ...`, `any = ...`).

Names are looked up in the script's scope: its package and the packages it depends on, its own version of the game. Hovering a
reference says what it is, completion lists what can be named there, and Ctrl+click or F12 opens it. A state's child behaviour is
looked up the same way. `none` and `any` are reserved: name something spelled like them in quotes.

### Designators

Many commands take a "designator" byte (fields named `designator`, `recipient` and similar) that picks an agent:

| Value | Agent |
|---|---|
| below 0xDE | The starter's receiver of that index (its assigners) |
| 0xF2 | The player |
| 0xF4 | The originator |
| 0xF6, 0xFC | The focus position |
| 0xF7, 0xF8 | AgentRef2, AgentRef1 |
| 0xFB | The focus object |
| 0xFD, 0xFE | The next key, the current key |
| 0xFF | None |

## Command lists and libraries

An object's command pack is a plain list of commands, nothing else:

```agentlab
AddLives(1);
TriggerLinkedObjects({on = true});
```

A command sequence (the code models that drive pickups and projectiles) is a library of linear behaviours, one per game state,
then exactly one command, its creation command:

```agentlab
[GlobalIndex(0)]
[InstanceType(Pickup)]
library BehaviourLibrary_5 {
    behaviour PUP_STATE_IDLE {
        RestartDefaultBehaviour();
    }

    RestartDefaultBehaviour();
}
```

`InstanceType` is `Pickup` or `Projectile`; the behaviours are named by the game's reserved IDs (`PUP_STATE_IDLE`,
`PRO_STATE_TRAVEL`, ...).

## Comments and words

- `//` starts a comment to the end of the line.
- Names are letters, digits and underscores, not starting with a digit.
- A word spelled like a keyword is that keyword. Besides the obvious ones (`behaviour`, `state`, `if`, `execute`, `const`,
  `starter`, `assigner`, `packet`, `settings`, `data`, `true`, `false`, `none`, `any`, `action`, `condition`, `library`, and the
  types `int`, `float`, `bool`, `sint`, `tfloat`, `tint`, `tangle`), the lexer also takes, in any case, words naming one of its token
  types (`String`, `Integer`, `Comment`, `Packet`, `STATE`...). Such a word can't be a name; the decompiler quotes names spelled
  like them (`AgentLabLexer.IsReservedKeyword`). `else`, `completion`, `window`, `weight`, `threshold` and `restart` are only
  keywords where they're expected.
- A `-` right after a digit goes into the number: `5-3` is an invalid number, write `5 - 3`.
- A character no token is made of (`@`, `#`, `.` outside a number) stops the parse with "Unknown character".

## What isn't accepted any more

Scripts don't have what the game never reads: unread parameters and fields (`~` in the definitions) aren't written, the compiler
fills them in. TT Lab 1.x's spellings are refused with an error naming what to write now:

| Old | Now |
|---|---|
| Old command and condition names, `AUnknown_N`, `Unknown_N`, `_DELETED` names | The error names the command or condition the index is now (or that the game has none). |
| A whole number for a packed parameter | Its fields; the error writes the value as fields. |
| Old field layouts, unread fields | The field of the same bits now (`WhyNoField`). |
| A denormal float for a tagged parameter (1.x's way of writing a property) | `Prop(n)` |
| `[NonBlocking]` | `[Interrupting]` |
| `[SkipFirstBody]` | The state's first body written as `completion { ... }` |
| `[Unknown(n)]` | Remove it: it held state bits the game never reads. |
| `interval = x;` | `window = x;` |
| `unknown = ...;` | `restart = ...;` |
| `>=`, `<=` | `>`, `<` (the game only compares greater than) |
| `GlobalObjectId = ...` | `RefListIndex` |
| `OnPhysicsCollision`, `OnUnknownCollision` | `Slot_9`, `OnGettingThrownAttacked` |

Where a name stayed but its meaning changed, text can't tell: a field renamed onto another's name compiles as the new one
(`SetObject`'s 1.x `visible`, bits 0-1, is now `busy`; its `visible` is bits 2-3), and a parameter whose type changed between int,
float and tagged takes what's written as the new type where it can.

## Rules and pitfalls

- **Version.** Each asset compiles against its own version's commands: the Xbox has the same conditions, but 9 commands with
  other words (see [agentlab-compiler.md](agentlab-compiler.md#the-xbox-commands)).
- **Byte-exact decompiling.** Floats print so they lex back as floats with the same bits (`-0.0`, `2.0`). Bits no literal gives
  back (NaN, infinities, denormal leftovers, `int.MinValue`) print in hex or as `Raw(0x...)`. Don't hand-edit those into decimal.
- **Slot names past 92.** `ITwinBehaviourState.ObjectBehaviourSlots` has no `Slot_93`, so from `Slot_94` on a name stands for the
  slot one below its number (`Slot_94` is slot 93, `Slot_110` slot 109) and slot 110 has no name. Check the slot's index in the hover
  hint when you use one of them.
- **Warnings** (shown, not errors): an attribute in a place that doesn't take it, a second `[Priority]`, `[GraphPriority]` or
  `[StartFrom]` (the first counts), an earlier `[ControlPacket]` or `[UseObjectSlot]` of a state (the last counts), a child
  behaviour next to `[UseObjectSlot]`, a reference that compiles but may not be what's meant (a URI outside the scope, a number
  nothing has).

## See also

- [agentlab-compiler.md](agentlab-compiler.md): lexer, parser, compiler, decompiler, definitions
- [../game-reference/behaviour-scripts.md](../game-reference/behaviour-scripts.md): what the game does with the bytecode
- [../game-reference/objects-and-instances.md](../game-reference/objects-and-instances.md): objects' slots, instance properties
- [../editor/blueprints.md](../editor/blueprints.md): editing behaviours as node graphs

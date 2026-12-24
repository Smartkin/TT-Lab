# Blueprints: the behaviour editor

A behaviour graph's script (AgentLab, [../twintech/agentlab.md](../twintech/agentlab.md)) is edited in code, as a **blueprint** (a node
graph of the script), or both side by side. The script text is always the one truth: the blueprint is made from it, every gesture on
the canvas is an edit of the script's text plus, separately, of where the nodes are drawn (the **layout**, kept in a `.blab` file next
to the script). This page explains the editor's two halves and the session they share, the blueprint's model in the core (graph,
keys, edits, layout, placement, continuity), and the Nodify canvas with the work it takes to keep large graphs fast.

## Where in the code

**The model, in the core** ([`TT Lab.Core/Blueprints/`](../../TT%20Lab.Core/Blueprints/), UI-free):

| File | What it does |
|---|---|
| [`BlueprintGraph.cs`](../../TT%20Lab.Core/Blueprints/BlueprintGraph.cs), [`BlueprintGraph.Builder.cs`](../../TT%20Lab.Core/Blueprints/BlueprintGraph.Builder.cs) | The graph of a script: nodes, pins, wires, `CanWire` |
| [`BlueprintNodes.cs`](../../TT%20Lab.Core/Blueprints/BlueprintNodes.cs) | `BlueprintNode`, `BlueprintPin`, `BlueprintSection`, `BlueprintWire`, `BlueprintGap`, the kinds and pin types |
| [`BlueprintKeys.cs`](../../TT%20Lab.Core/Blueprints/BlueprintKeys.cs) | `BlueprintNodeKey`, `BlueprintPinKey`: names of nodes and pins that stay the same across models |
| [`BlueprintGraphEdits.cs`](../../TT%20Lab.Core/Blueprints/BlueprintGraphEdits.cs) | Every gesture as a `BlueprintEdit` |
| [`BlueprintKeyMaps.cs`](../../TT%20Lab.Core/Blueprints/BlueprintKeyMaps.cs) | What an edit makes of the keys it renumbers |
| [`BlueprintLayout.cs`](../../TT%20Lab.Core/Blueprints/BlueprintLayout.cs), [`BlueprintLayoutFile.cs`](../../TT%20Lab.Core/Blueprints/BlueprintLayoutFile.cs) | The layout and its `.blab` file |
| [`BlueprintMetrics.cs`](../../TT%20Lab.Core/Blueprints/BlueprintMetrics.cs) | Node sizes, pin rows, the grid |
| [`BlueprintAutoLayout.cs`](../../TT%20Lab.Core/Blueprints/BlueprintAutoLayout.cs), [`BlueprintPlacement.cs`](../../TT%20Lab.Core/Blueprints/BlueprintPlacement.cs) | Laying a graph out from nothing (MSAGL), placing what the layout has no place for |
| [`BlueprintContinuity.cs`](../../TT%20Lab.Core/Blueprints/BlueprintContinuity.cs), [`BlueprintAlignment.cs`](../../TT%20Lab.Core/Blueprints/BlueprintAlignment.cs) | What a change of the text makes of the layout |
| [`TaggedLiterals.cs`](../../TT%20Lab.Core/Blueprints/TaggedLiterals.cs) | Consts holding `Float(x)`, `Int(x)`, `Angle(x)` |

The script's syntax model and edits are TwinTech's ([`TwinTech/AgentLab/Syntax/`](../../TwinTech/AgentLab/Syntax/): `AgentLabScript`,
`AgentLabDefinitions`, `BehaviourEdits`, `ScriptChange`, `ValueSites`, `AgentLabEditException`), see
[../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md).

**The editor** (TT Lab):

| File | What it does |
|---|---|
| [`ViewModels/Editors/Behaviour/BehaviourEditorDesc.cs`](../../TT%20Lab/ViewModels/Editors/Behaviour/BehaviourEditorDesc.cs), [`BehaviourEditorViewModel.cs`](../../TT%20Lab/ViewModels/Editors/Behaviour/BehaviourEditorViewModel.cs), [`Views/Editors/Behaviour/BehaviourEditorView.axaml`](../../TT%20Lab/Views/Editors/Behaviour/BehaviourEditorView.axaml) | The editor: Code, Blueprint or Both |
| [`ViewModels/Editors/Behaviour/BehaviourScriptSession.cs`](../../TT%20Lab/ViewModels/Editors/Behaviour/BehaviourScriptSession.cs) | What both halves share: the text, its model, diagnostics, the layout, applying edits |
| [`ViewModels/Editors/Behaviour/Blueprint/`](../../TT%20Lab/ViewModels/Editors/Behaviour/Blueprint/) | `BlueprintViewModel` (and its `.Editing`, `.Wiring`, `.Menus`, `.References` parts), node, pin, row, wire, frame and note view models, `BlueprintLook`, the searchable lists |
| [`Views/Editors/Behaviour/Blueprint/`](../../TT%20Lab/Views/Editors/Behaviour/Blueprint/) | `BlueprintView`, `BlueprintCanvas`, `BlueprintNodeView`, `LazyNode`, `PinEditor`, `BlueprintGrid`, `BlueprintMinimap`, `BlueprintSearchList`, frame and note views |
| [`ViewModels/Editors/CodeEditorViewModel.cs`](../../TT%20Lab/ViewModels/Editors/CodeEditorViewModel.cs), [`TT Lab/AgentLab/`](../../TT%20Lab/AgentLab/) | The code half: completion, hover hints, navigation, rename |

## The behaviour editor

A behaviour graph's data ([`BehaviourGraphData`](../../TT%20Lab.Core/AssetData/Code/Behaviour/BehaviourGraphData.cs)) has two
properties: `Graph`, the script text, edited with `EditorKeys.Behaviour`, and `Blueprint`, its layout, `[EditorHidden]` but a node of
the graph like any value, so layout changes are steps of the document's history too.

`BehaviourEditorDesc` puts the editor in the document's **side pane**, where it shows **Code**, **Blueprint** or **Both**
(`UiPreferences.BehaviourEditorMode`, and `BehaviourEditorSplit` for the blueprint's share of the height in Both). Shown inline (in the
Inspector panel, for a chunk's view of a graph) it's the code alone. The view lays itself out for its mode before its first layout pass
(`BehaviourEditorView.OnDataContextChanged`): Code mode lays no node out until the blueprint shows, and the code's view is made in every
mode (of no height until it's loaded where it isn't shown).

```mermaid
flowchart TD
    Node["PropertyNode: BehaviourGraphData.Graph<br/>(and .Blueprint)"]
    Session["BehaviourScriptSession<br/>Text, Current, LastGood, Diagnostics, Layout"]
    Code["CodeEditorViewModel / CodeEditorView<br/>AvaloniaEdit + completion, hints"]
    BP["BlueprintViewModel / BlueprintView<br/>Nodify canvas"]
    Edits["BlueprintGraphEdits → BlueprintEdit<br/>(ScriptChange + layout)"]

    Code -- "typing (SetValue)" --> Node
    Node -- "Changed" --> Session
    Session -- "ModelChanged (parsed after 200 ms, task pool)" --> BP
    Session -- "DiagnosticsChanged" --> Code
    Session -- "DiagnosticsChanged" --> BP
    BP -- "gesture" --> Edits
    Edits -- "session.Apply(edit): one step" --> Node
```

### The script session

[`BehaviourScriptSession`](../../TT%20Lab/ViewModels/Editors/Behaviour/BehaviourScriptSession.cs) is what the code editor and the
blueprint share of the document's script:

- `Text` (the node's value), `Current` (its parsed model, once parsed), `LastGood` (the last model that parsed, which a blueprint locked
  on a syntax error shows), `Diagnostics` (the live check's errors and warnings), `Layout` (the `Blueprint` node's value).
- **Typing is parsed on the task pool** once it pauses for 200 ms, then checked once for both halves (`AgentLabCompiler.Diagnose` with a
  `LabReferenceResolver` for the asset, against the definitions of its version of the game, which follow the project's
  `engine/agentlab.json`). **Undo, redo and the session's own edits are parsed right away.**
- `Apply(Func<AgentLabScript, ScriptChange>)` and `Apply(BlueprintEdit)` make an edit of the script, its change and layout together
  (or its layout alone, `ApplyLayout`), as **one step** of the document's history after closing the step typing was changing
  (`History.CloseStep`). An edit made of an older text than the session's is refused ("The script changed while the edit was made").
- **Typing carries the layout along**: when a typed change parses, `BlueprintContinuity.Carry` works out what it did to the nodes' keys
  (a state renamed, a command moved down by one typed above) and the layout's places follow them, written as a consequence of the
  typing's step, so undoing the typing undoes that too.
- `RenameState(state, newName)` renames a state everywhere the script names it, its node and its conditions' and commands' nodes keeping
  their places. F2 in the code editor on a state's name (`AgentLab/AgentLabRename`) and on the canvas use it.
- It's disposed with its editor (`DocumentViewModel.Close` closes the side editors).

### The code half

The code half is a [`CodeEditorViewModel`](../../TT%20Lab/ViewModels/Editors/CodeEditorViewModel.cs) over AvaloniaEdit with TextMate
(the grammar is [`AgentLab/agentlab.tmLanguage.json`](../../TT%20Lab/AgentLab/agentlab.tmLanguage.json), served by
`AgentLabRegistryOptions`). Its status is the session's (`AgentLabCompiler.CompilerStatus.Of`): the first error, the warnings under it
(`WarningText`), which don't keep the editor from closing.

- **Completion and parameter hints** come from TwinTech's `AgentLabCompletion`, which scans the text before the caret instead of parsing
  (scripts being typed rarely parse). [`AgentLabCodeCompletion`](../../TT%20Lab/AgentLab/AgentLabCodeCompletion.cs) shows them: the
  parameter hint follows the caret into a call, fields are suggested inside a packed argument's braces, references of a place's kind
  are asked of the editor (`CodeEditorViewModel.GetReferenceSuggestions`, `ScriptReferences.GetCompletionItems`). `AgentLabCompletion.Warm`
  parses the definitions off the UI thread when an editor activates.
- **Hover hints** ([`AgentLabHoverHints`](../../TT%20Lab/AgentLab/AgentLabHoverHints.cs)): a command's or condition's signature with
  its description, a field's type, a keyword's meaning, what a reference finds.
- **Navigation** ([`AgentLabNavigation`](../../TT%20Lab/AgentLab/AgentLabNavigation.cs)): Ctrl+click or F12 opens what a reference
  finds (the behaviour a state runs, the object, surface or particle system), or selects a state's or control packet's declaration.
- **No undo of its own**: the document's history undoes typing ([undo-copy-and-paste.md](undo-copy-and-paste.md#the-code-editor)).

Objects' command packs use the same editor with `EditorParams.AgentLabCommandsOnly` (a list of commands only). The completion internals
and the reference rules are in [../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md) and
[../core/links-and-references.md](../core/links-and-references.md).

## The model in the core

### The graph

`BlueprintGraph.Of(script, layout, gaps, place, kept)` makes the blueprint of a parsed script. It's made **again for every model** of
the script (every parse, every edit); what stays the same between models are the keys.

| Node (`BlueprintNodeKind`) | What it stands for | Pins |
|---|---|---|
| `Behaviour` | The behaviour itself | Start (flow to the start state), its priorities, "Starts on its own" (the starter) and, with a starter, its assigners' numbered pins with one empty at the end |
| `Assigner` | An assigner of the starter | Its fields as values (`AssignType`, `RefListIndex`, ...) |
| `Const` | A `const` of the script | Its value, and an output wiring into values that take a const |
| `Packet` | A control packet | Its settings as values, an output wiring into states' Control packet pins |
| `State` | A state | In (flow), its packet, child behaviour, object slot, Interrupting, and a **section per body**: its Condition pin (not on a completion body), the first body's "Runs on completion" switch, an `if`'s comparison, threshold, window, weight, restart, numbered command pins with one empty at the end, and Next (flow) |
| `Condition` | A body's condition | Its parameters as values, an output wiring into a body's Condition |
| `Command` | A body's command | Its arguments as values (a packed argument's name over its fields' pins), an output wiring into a body's command pin |

**Loose nodes** are commands, conditions and assigners wired nowhere. They're not part of the script (the game doesn't run them) and
are kept in the layout (`BlueprintLooseNode`: ID, kind, text, place, unfolded) until wired in or deleted. Every node has a place of its
own.

**Pins are typed** by what the definitions say of their place (`BlueprintPinType`: a `BlueprintPinKind` and, for an enum or a
reference, which one): the structure's flow, command, condition, packet and assigner pins, and value pins of float, int, bool, angle,
hex word, each enum and each reference kind. A pin (`BlueprintPin`) has its `Editor` (what edits its value while nothing is wired to
it), its value as written, `NewValue` (what a new node has), `IsFolded` (pins at a new node's value are folded away), `WhyGrayed` (a
completion body's threshold, window and weight, which the game never reads; an assigner's `RefListIndex` of another type than
`GLOBAL_AGENT`; a weight not written), `IsTagged`, its `Site` and `Slot` in the script, and a numbered list's `ListIndex`, `Element`,
`InsertAt` and `Gap`.

**Wires** are the script's: the start, the executes, the states' packets, the bodies' conditions and commands, the starter's
assigners, and every value naming a const. `BlueprintWire.Mismatch` marks a const the code put into a pin of another type, which no
gesture makes. `CanWire(from, to)` says why a wire can't go: a pin takes its own type only; a value takes only a const's output of its
kind where the compiler takes a const; an enum's const only goes into a pin of its enum; a const of `Float(x)`/`Int(x)`/`Angle(x)` only
into tagged pins (`WhyNotConstInto`). Such a tagged const's value pin shows and takes the literal's number alone (`BlueprintPin.Tag`,
`TaggedLiterals`: an angle in degrees, an integer within 29 bits), and the script keeps the literal.

**Enum consts**: every enum a place takes is a const type of its own (`BlueprintGraph.ConstEnums`: a packet's enum settings and an
assigner's `AssignType`). A new one is named after its enum, holds what a new packet or assigner has there (`NewEnumValue`), offers the
enum's values as its value pin's choices (`BlueprintNode.ConstEnum`), and is as wide as its header needs (`BlueprintMetrics.Width(node)`,
`EnumConstWidth`).

### Keys

[`BlueprintNodeKey`](../../TT%20Lab.Core/Blueprints/BlueprintKeys.cs) and `BlueprintPinKey` name nodes and pins the same way across
models: a state by its name, a command by its state, body and index, a condition by its state and body, a packet or const by its name, an
assigner by its index, a loose node by its ID. The layout keeps places by the keys' text.

### Edits

[`BlueprintGraphEdits`](../../TT%20Lab.Core/Blueprints/BlueprintGraphEdits.cs) turns every gesture into a **`BlueprintEdit`**: the
`ScriptChange` (made by TwinTech's `BehaviourEdits`; none for an edit of the layout alone), the layout and the gaps after it, and a
description, which names the history's step. A gesture that can't be done throws an `AgentLabEditException` saying why, `CanWire`'s
reasons first. Every edit is of the graph as it's shown.

| Edit | What it does |
|---|---|
| `Wire(graph, from, to)` | Either end first: the start state, an execute, a state's packet, a condition into a body (keeping its comparison and threshold), a command or assigner into a list's pin before the element there, a const into a value. An input taking one wire lets go of the one it had. |
| `Unwire(graph, pin)` / `Unwire(graph, wire)` | A command, condition or assigner goes loose with its text, comments and place; a const's value is written where it was wired. |
| `Rewire(graph, wire, moved)` | Moves a wire's end. |
| `SetValue(graph, pin, value)` | A value's place, the starter, Interrupting and completion switches, the child as a name, URI or number, the object slot. |
| `MakeConstant(graph, pin)` | A const named after the pin, holding its value, wired into it. |
| `Delete(graph, keys)` | A state with its conditions and commands (its packet stays); a const's value written at every use; never the starter's only assigner. |
| `AddState`, `AddCommand`, `AddCondition`, `AddAssigner`, `AddConst`, `AddPacket` | A node, loose at a place or wired into a given pin. |
| `Duplicate(graph, keys)` | Loose copies; a state with its bodies, a packet or const under a new name. |
| `Rename`, `Replace` | A state, const or packet renamed; a command or condition replaced with another, keeping its pins of the same name and type. |
| `AddBody`, `MoveBody`, `RemoveBody`, `SetCompletion`, `InsertPin`, `RemovePin` | Bodies and the lists' empty pins. |
| `SetUnfolded`, `Move`, `AutoArrange` | Layout only. |

- A gesture that places a node of the script writes **every** node's place as it's shown (`BlueprintGraph.PlacedLayout()`): a place of
  its own among places worked out would move the others.
- [`BlueprintKeyMaps`](../../TT%20Lab.Core/Blueprints/BlueprintKeyMaps.cs) carries places, unfolding and gaps across what an edit
  renumbers (a command put in moves the ones after it a place later), so nodes keep their places.
- `BlueprintEdit.GraphAfter(graph)` is the graph the edit makes.

### Gaps and kept pins

Two pieces of canvas state are never in the layout:

- **Gaps** (`BlueprintGap`): empty pins put into a list (Insert an empty pin before), so a command can be wired there.
- **Kept pins** (`BlueprintGraph.Kept`, `BlueprintPin.IsKept`, `BlueprintNode.KeptCount`): every pin the canvas showed of its own
  value stays shown when it becomes a new node's value (folding it would take its row from under the pointer), until its node is folded
  again or the canvas is opened again. Pins shown because their node was unfolded aren't kept, so undoing the unfolding folds them.

### The layout and its file

[`BlueprintLayout`](../../TT%20Lab.Core/Blueprints/BlueprintLayout.cs) is immutable: the states' places (`States`), the other nodes' places
by their keys' text (`Nodes`), the loose nodes (`Loose`), the nodes shown unfolded (`Unfolded`), frames (`Groups`, `BlueprintGroup`) and
notes (`Comments`, `BlueprintComment`). Frames, notes and loose nodes are `[OverrideList(ByKey, Key = "Id")]` lists, so a project's
override of a game's graph keeps only what it changed.

[`BlueprintLayoutFile`](../../TT%20Lab.Core/Blueprints/BlueprintLayoutFile.cs) writes it as the graph's `.blab` file next to its `.lab`
(`BehaviourGraphData`'s sidecar), `Format` 2, written like the override files (indented, sorted in the natural order of the names,
UTF-8 without a BOM, through a temporary file) so a layout is always the same bytes. Unknown keys are passed over; a newer format is
refused. A format 1 file (an earlier card-based blueprint) is read for its frames and notes alone; its states' places are dropped and the
graph is arranged like a new unpack's.

- The `.blab` is written **pruned** (`BlueprintContinuity.Prune`): without the places and unfolding of nodes the script no longer has.
  The value in memory keeps them, so a rename or removal undone after a save still has its node where it was.
- Unpacked graphs and new ones (from the template) are laid out as they're made (`BehaviourGraphData.LayoutOf(script, definitions)`);
  others have none until edited, and the blueprint places their nodes itself without writing anything.
- A game's graph's layout changes go into the project's override like any other change of a game's asset; the canvas's Reset layout to
  retail puts the game's back (`OverrideStore.SidecarBaseline`).

### Metrics, auto layout and placement

- [`BlueprintMetrics`](../../TT%20Lab.Core/Blueprints/BlueprintMetrics.cs) has every size the canvas draws and the layout uses: a node's
  width by kind (`Width`), its height from the pins it shows (`Height`), where a pin's row is (`PinOffset`), which pins are in the header
  (`InHeader`), the 16-unit grid (`GridSize`, `Snap`), the gaps between nodes and columns (`ColumnGap` 64). The view and the core use the
  same numbers, so placing a node in the core puts it where the canvas will draw it.
- [`BlueprintAutoLayout`](../../TT%20Lab.Core/Blueprints/BlueprintAutoLayout.cs) (`Arrange`, `Layout(graph)`) lays a graph out from
  nothing with MSAGL's layered layout, left to right: the behaviour's cluster (its node at (0, 0), its assigners left of it, the packets
  no state uses above them) and each state's cluster (the node, its bodies' conditions and commands in a column on its left, the packets
  it's first to use above that column so their wires run straight into its Control packet pin, the consts first used in it left of the
  column), every place on the grid, the loose nodes in a row under it all. Columns when MSAGL fails. It's **deterministic**: everything
  is given to MSAGL in the same order with one seed, its layout isn't rotated (trigonometry rounds differently on other systems), places
  are rounded to whole pixels, so unpacking a disc twice gives the same files.
- [`BlueprintPlacement.Place(graph)`](../../TT%20Lab.Core/Blueprints/BlueprintPlacement.cs) places what the layout has no place for:
  everything as Auto-arrange would when nothing is placed, else missing states next to their neighbours and the rest where the
  arrangement has them from their state's or the behaviour's node, each pushed down past what it would overlap. These places are never
  written until a gesture writes them.

### Continuity

[`BlueprintContinuity`](../../TT%20Lab.Core/Blueprints/BlueprintContinuity.cs) is what a change of the text (typed, not a gesture)
makes of the layout:

- `MapOf(old, new, layout)` maps every key to its key after the change: states renamed (`Renames`, but not to a name the layout has a
  place for); within each state its bodies aligned by their texts, and within each body its commands
  ([`BlueprintAlignment`](../../TT%20Lab.Core/Blueprints/BlueprintAlignment.cs): the same texts in the same order first, then moved ones,
  then what changed in place between kept ones); the starter's assigners alike; consts and packets renamed like states. A command key of
  index -1 stands for its body, so gaps follow too (`BlueprintKeyMaps.Remap(gaps, map)`).
- `Carry` remaps the layout with that map and keeps the places of what's gone but has a name, so a state cut and pasted back comes back
  where it was. `Prune` drops them when writing.
- A script that doesn't parse changes nothing.

## The canvas

### View models

[`BlueprintViewModel`](../../TT%20Lab/ViewModels/Editors/Behaviour/Blueprint/BlueprintViewModel.cs) follows the session. Each new model
makes a new `BlueprintGraph` (with the layout, the gaps and the kept pins), whose nodes and pins are shown by **view models kept and
shown anew in place** (`BlueprintNodeViewModel`, its `BlueprintPinViewModel`s by name). A new graph's node gets, in order: the view model
of the old node of its kind at its place (an edit keeps the places of what it renumbers and gives a new node a place of its own), else
the one its key maps to (`BlueprintContinuity.MapOf` of the old graph's script and layout), else a new one. So what's picked, focused,
being typed and the views made stay through edits, typing, undo and redo.

- `Items` are the frames, nodes and notes in that order. A picked node (layer 2) or one showing pins at a new node's value (layer 1) is
  drawn over the others (`BlueprintItemViewModel.Layer`, the container's `ZIndex`), so a node growing ("Show N more") doesn't cover
  the one under it with its new pins.
- `Connections` are the graph's wires (`BlueprintWireViewModel`, coloured by the output's type; the flow's end in an arrow; a mismatched
  const's wire dashed with the reason in its tooltip).
- A node shown anew tells its view (`Shown`, so its connectors work their anchors out again) only when its size, rows or pins changed,
  and a pin only what it shows otherwise. Telling everything would take most of an edit's time on a large graph.
- The layout of a model still to come waits for it while the session's text isn't the graph's (typing carries the layout before the
  model is told), but for a text known not to parse.
- **A script that doesn't parse locks the canvas read-only** on the last model that did, with a banner and Show in code. What's wrong
  with one that parses marks the node and pin it's in (`ValueSites.SpanOf`) or the body: errors red, warnings amber, the rest in the
  Problems bar over the canvas. What an edit can't do goes to the notice bar; why a dragged wire was let go of goes to the status line (`Hint`, cleared
  by the next edit).
- **Picking a node reveals its place in the code** without moving the caret; the caret highlights the node and the body it's in
  (`HighlightAt`).
- Fit (Ctrl+0), Home (the behaviour's node and the state it starts in where both fit, else the behaviour's node; the canvas opens on it,
  `ShowHomeFirst`), the minimap (`UiPreferences.BlueprintMinimap`).

### Nodes and pins

A node's view ([`BlueprintNodeView`](../../TT%20Lab/Views/Editors/Behaviour/Blueprint/BlueprintNodeView.axaml)) is its header over its rows:

- **The header**, tinted by kind (`BlueprintLook.HeaderOf`): the title (a double click anywhere in its column renames), with a command's
  or condition's description and what's wrong in its tooltip; the kind (`· not run` on a loose node, drawn at 0.6 opacity with its
  `Problem`); a const of an enum names it on a teal header (`Const · Space`, `BlueprintLook.EnumConstHeader`); the fold button while it
  shows pins at a new node's value; the header's own pins (`BlueprintMetrics.InHeader`).
- **Rows** (`BlueprintRowViewModel`): pins, a packed argument's name over its fields' pins, and a state's bodies as sections
  (`BlueprintSectionViewModel`, its Condition and Next pins in its head, with a handle to drag the body among the state's), "Show N
  more" and Add body. Every height is `BlueprintMetrics`'.
- **Pins**: inputs left, outputs right, the connector shaped and coloured by type (`BlueprintLook`: flow pins arrows, structural pins
  squares, values circles; the colours are told apart on the dark look by OKLab distance, `ThePinsColoursAreToldApart`). The tooltip
  gives the type's name, description, why it's grayed (rows at 0.45 opacity) and whether it takes a const. The pins' theme and the
  rows' templates are the canvas's resources, made once for every node.

**Values are typed without code** ([`PinEditor`](../../TT%20Lab/Views/Editors/Behaviour/Blueprint/PinEditor.cs), the control of the
pin's `Editor` alone, shown while nothing is wired to it):

- number, hex and text boxes checked as they're typed (`ValueSlot.Format`), with an `ErrorSign` once there's an error, never committed
  while the text doesn't read; Enter, Tab or leaving commits, Escape puts the value back;
- check boxes (left-aligned and only as wide as their box: stretched over the row, a click right of the Simple theme's box would be
  taken by the node and drag it);
- combo boxes of the pin's `Choices` that keep their press and the pointer until let go of (`PinEditor.KeepPress`): they open their list
  on release, and Nodify's container would otherwise take the press to pick and drag the node;
- a reference as a button showing its value ("any (left out)" where the game reads its default), opening the canvas's searchable list
  of the place's `none`, `any` and the references of its kind (`ScriptReferences.GetCompletionItems`), with a button opening what it
  finds (`OpenReference`, through `ScriptReferences.Find` and `ScriptTargets.Open`);
- a tagged value's or packet data's switch to an instance's own property (`Prop(n)`, `InstanceFloat[n]`).

Each commit is one step (`SetValue`). **Only names are typed as text**: F2 or a double click on a state's, const's or packet's title,
checked as typed (`WhyNotStateName`, `WhyNotConstName`, `WhyNotPacketName`). The searchable lists
([`BlueprintChoicesViewModel`](../../TT%20Lab/ViewModels/Editors/Behaviour/Blueprint/BlueprintChoicesViewModel.cs),
`BlueprintSearchList` in the canvas's popup) keep the entries with every word typed in their name or description, names first; arrows
and Page Up/Down move, Enter or a click picks, Escape closes. No other pop-up edits anything.

### Gestures

**Every gesture is one step**: `BlueprintViewModel.Apply(gesture)` makes a `BlueprintGraphEdits` edit of the graph shown (refreshed
first when typing is pending), `BehaviourScriptSession.Apply(BlueprintEdit)` applies it, and refusals (`AgentLabEditException`) go to
the notice. A gesture adding nodes picks the view models its refresh made, and a new state's name is typed over at once.

**Wiring** ([`BlueprintViewModel.Wiring.cs`](../../TT%20Lab/ViewModels/Editors/Behaviour/Blueprint/BlueprintViewModel.Wiring.cs),
Nodify's connectors):

- A wire dragged out of a pin lights the pins it fits (`graph.CanWire`) and dims the others. Let go on a pin: `Wire`; on one it doesn't
  fit, the status says why.
- Let go over nothing: from an empty command pin, a body's Condition, an assigner pin or a state's Control packet it offers the
  command's or condition's list, a new assigner or a new packet, made wired there; from a Next or Start pin a new state wired to it
  (`AddState` and `Wire` joined with `ScriptChange.Then`); from a value pin that takes consts, Make a constant.
- Alt+click unwires a pin (`DisconnectConnectorCommand`) or a wire (`RemoveConnectionCommand`); Ctrl+drag picks up a pin's wires and
  moves their end (`Rewire`; `EditorGestures.Mappings.Connector.Connect` takes Ctrl too, set in `BlueprintView`'s static constructor).

**Menus** ([`BlueprintViewModel.Menus.cs`](../../TT%20Lab/ViewModels/Editors/Behaviour/Blueprint/BlueprintViewModel.Menus.cs),
`BlueprintMenuItem`, opened by a right click or the menu key):

- the canvas's: add a state, command or condition (their lists), a const of a type (Float, Int, Hex word, Bool, Angle, then each enum),
  a packet, an assigner (a behaviour without a starter gets one), a frame (around the picked nodes), a note; Auto-arrange (layout only);
  Reset layout to retail;
- a node's: Rename, Replace with..., Duplicate, Delete, Show every pin / Fold pins (`SetUnfolded`), Make it the start state, Add body,
  Open the child behaviour, Show in code;
- a pin's: Make a constant, Unwire, Insert an empty pin before, Remove this pin, Open;
- a body's: move it up or down, remove it, Runs on completion; a wire's: Unwire; a frame's and note's: rename/edit and remove.

**Keys** are a key handler, not key bindings (bindings would take keys from the text boxes): Delete (asking before deleting the start state,
`BlueprintViewModel.Ask`), F2, Ctrl+D, Home, Ctrl+0 and Escape (a pending wire, an open list), none while a text box, combo box or list
has the keys (`IsTyping`). `FocusKeeper` keeps the focus in the canvas.

### Pan, zoom, grid and snapping

- **The right and middle buttons are the canvas's**, the way Unreal's graphs take them (`BlueprintView.StartPan`): pressed alone
  anywhere on the canvas (empty space, a node, a pin, its editor, a wire, a frame, a note), the canvas takes the press before what's
  pressed gets it and holds the pointer. A drag past Nodify's `HandleRightClickAfterPanningThreshold` pans the view; a right click
  without it opens the menu of what it was pressed on, picking that node, frame or note first (`PickForMenu`); a box being typed in
  opens its own menu. Nodify itself pans only from the empty canvas, so where a drag starts would decide whether it pans.
- **A pan whose pointer the canvas loses** (a dialog opening, the system taking it: `PointerCaptureLost`) is given up: its button's
  release opens no menu, and the next press drops it.
- **A pan moves the view once a frame** (`ApplyPan`, from `TopLevel.RequestAnimationFrame`) by the moves since the last frame, and by
  what's left when the button is let go. A mouse reports up to 1000 moves a second, and every move of the view made Nodify compute its
  transforms and the canvas go over its nodes and wires.
- **While it pans, nodes and wires aren't hit-tested** (`HoldHitTests`: Nodify's `PART_ItemsPresenter` and `PART_ConnectionsHost`),
  because Avalonia hit-tests every pointer event, captured or not ([avalonia-notes.md](avalonia-notes.md#hit-testing)).
- **Zoom** goes down to 0.02 (`BlueprintCanvas.LeastZoom`; Nodify coerces `MinViewportZoom` to 0.1 or more, which showed a third of the
  largest graph after Fit, so the canvas overrides the property's metadata).
- **The grid** (`BlueprintGrid`) has lines every 16 units, darker every 128 (every 1024 when zoomed out too far for those), only those
  in view, in two geometries a frame and none closer than 6 pixels on screen.
- **Snapping**: dragged nodes, frames and notes snap to the grid through Nodify's `GridCellSize`, given on every press and whenever Ctrl
  is pressed or let go during a drag (`BlueprintCanvas.SnapTo` also sets a drag in progress; the strategy's field is internal, reached
  by reflection). The cell is 1 with Ctrl held or the toolbar's Snap off (`UiPreferences.BlueprintSnap`). The drag's end is one `Move`
  step with the frames and notes moved (`CommitMoves`).
- **The minimap** (`BlueprintMinimap`) is one control drawing every item as a rectangle, the view outlined; pressing or dragging moves
  the view, the wheel zooms. Its outline is a child of its own, and its items are drawn again only when they change or their mapping does.

### Large graphs

The game's largest graph has 59 states, 173 commands and 28 packets. Keeping it fast takes several things, each measured:

- **A node's view is made only when the canvas shows it** ([`LazyNode`](../../TT%20Lab/Views/Editors/Behaviour/Blueprint/LazyNode.cs),
  `BlueprintView.Track`/`MakeShownNodes` on Nodify's `ViewportUpdated`). The others are made nearest first, a few milliseconds at a
  time, while the UI thread is idle; zoomed out past 0.3 (text too small to read), even the nodes coming into view are left to that.
  Until made, a node draws as a box of its body and header (`LazyNode.Render`) and puts its pins' anchors where its connectors will
  (`LazyNode.PlaceAnchors`, from `BlueprintMetrics.PinOffset`). A node being renamed is made at once.
- **Made views far from the view leave the visual tree** (`BlueprintView.ShowNearNodes`, on every viewport update and layout pass):
  back within a quarter of the view around it, out past half of it, kept as their `LazyNode`'s logical child. Avalonia's compositor
  goes over every visual of the window each frame, hidden ones too, so with every view of a large graph in the tree pans stall
  ([avalonia-notes.md](avalonia-notes.md#the-compositors-frames)). A view that's held stays (`IsHeld`: the focus is in it, it's being
  renamed, it holds the pointer, its list or menu is open). While out, a node's anchors are the metrics' (`AnchorsByMetrics`).
- **Only wires that can reach the view are given to Nodify** (`BlueprintView.ShowWires` after every layout pass and move, `CanReach`:
  the box of the wire's ends widened by how far Nodify's curve leaves them, `Connection.GetBezierControlPoints`). Nodify makes a control
  per wire, which would take most of a large graph's opening.
- **The views made in idle time are collected while the canvas is left alone** (`Settle`: a full collection once there has been no
  pointer input for a second, no pan, nothing holds the pointer, and 32 or more views were made). Otherwise, with the Server GC, the first young
  collection after they're made promotes them all at once, mid-pan if a pan is going on, pausing every thread for 0.1 to 0.2 s, which
  looks like the input stopping.

`BlueprintViewTests.GraphsOfRetailSizesShowQuickly` checks that a graph of the largest size and a median one open and edit within
fixed times (twice that in Debug, three times on CI).

### Nodify pitfalls

The canvas is [Nodify](https://github.com/BAndysc/nodify-avalonia)'s editor (`NodifyAvalonia`, MIT, see `THIRD-PARTY-NOTICES.md`; its
theme is in `App.axaml` and the tests' `TestApplication`). Things the code works around:

- **The wires are drawn over the nodes** unless the connections host gets `ZIndex` -1, which `BlueprintView` sets once the editor's
  template is applied: the theme's style meant to do it doesn't reach the part, nor does a style of ours.
- **Nodify keeps a press's capture to itself while one of its parts holds the pointer** (`IsMouseCaptureWithin`), which only that part
  sets back as it lets go. A wire or connector an edit takes out of the canvas during its press never does, and the editor would take no press
  of its own again. A press of the first button resets it (`BlueprintView.ForgetStaleCapture`; the setter is internal, reached by
  reflection: **recheck after updating Nodify**).
- **A frame's resize thumb** is a "p" of the Marlett font in Nodify's template, which only Windows has; `GroupFrameView` sets a drawn
  grip on `PART_ResizeThumb` once the frame's template is applied.
- `MinViewportZoom` is coerced to 0.1 or more (see Zoom above).

## Extending it

**A new gesture**:

1. Add the operation to `BlueprintGraphEdits`, returning a `BlueprintEdit`. Make its change of the script with `BehaviourEdits` (in
   TwinTech, so the script stays the one truth), carry the layout with `BlueprintKeyMaps` for what it renumbers, and write
   `PlacedLayout()` when it places a node of the script. Refuse with an `AgentLabEditException` that says why.
2. Test it in `TT Lab.Core.Tests/Blueprints/BlueprintGraphEditsTests` without any UI.
3. Offer it on the canvas: a menu entry in `BlueprintViewModel.Menus.cs` or a gesture in `BlueprintViewModel.Editing.cs`/`.Wiring.cs`,
   applied through `Apply(...)` so it's one step and refusals reach the notice.
4. Test the canvas side with `Support/BlueprintEditors` in `BlueprintNodeEditTests` or `BlueprintStructureEditTests`.

**A new kind of pin value**: add its `BlueprintPinKind` and `BlueprintPinEditor`, build it in `BlueprintGraph.Builder`, edit it in
`PinEditor`, colour it in `BlueprintLook` (and keep `ThePinsColoursAreToldApart` passing).

**Changing sizes**: change `BlueprintMetrics` only; the canvas and the layout read the same numbers. Layouts already written keep their
places.

## Rules and pitfalls

- **The script is the one truth.** Never keep anything the game runs only in the layout; loose nodes are exactly the things the game
  doesn't run.
- **Every gesture is one step** through `BehaviourScriptSession.Apply`; never set the script and the layout in two steps.
- **Never write a layout in a way that differs between systems**: the auto layout must stay deterministic.
- **Keep view models across models**; the canvas depends on their identity for selection, focus and made views.
- **Don't make views of every node or wire**: large graphs depend on lazy views, far views leaving the tree and culled wires.
- **Nodify's internals are reached by reflection** in two places (`ForgetStaleCapture`, `SnapTo`); recheck them after updating Nodify.

## Tests

- TT Lab.Core.Tests/Blueprints: `BlueprintGraphTests`, `BlueprintGraphEditsTests`, `BlueprintLayoutTests`, `BlueprintContinuityTests`,
  `BlueprintDataTests`.
- TT Lab.Tests/Editor: `BehaviourEditorTests`, `BlueprintViewTests` (opening times, lazy and far views, wires, minimap, idle
  collection), `BlueprintNodeEditTests`, `BlueprintStructureEditTests`, `BlueprintPointerTests` (pans, menus, capture).
- `Support/BlueprintEditors`: shows a graph's editor (`Show(..., appLook)` in the app's look: the Simple theme's controls over the tests'
  Fluent ones, whose templates differ), finds pins' connectors and editors, drags and clicks wires where no node is over them
  (`WirePoint`), drives menus (`RightClick`, `ItemOf`, `Choose`), presses and types (`Press`, `TypeKeys`), finds a made view in or out of
  the canvas (`ViewOf`). `Support/BindingErrors` collects binding warnings.

## See also

- [../twintech/agentlab.md](../twintech/agentlab.md): the language.
- [../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md): the compiler, syntax model and completion.
- [../game-reference/behaviour-scripts.md](../game-reference/behaviour-scripts.md): what the game does with the bytecode.
- [documents-and-property-graph.md](documents-and-property-graph.md#side-pane-editors): side pane editors.
- [avalonia-notes.md](avalonia-notes.md): the compositor and hit testing.

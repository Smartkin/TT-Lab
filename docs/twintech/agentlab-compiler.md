# The AgentLab compiler

This page is the implementation of [AgentLab](agentlab.md): how a script becomes bytecode and back, how references are resolved,
how completion, hover and navigation work without a valid parse, the syntax model and edits the blueprint editor uses, and
where the command and condition definitions come from. Read it before you change anything in
[`TwinTech/AgentLab/`](../../TwinTech/AgentLab/), add a language feature, or regenerate the definitions.

## Where in the code

| File or folder | What it does |
|---|---|
| [`AgentLabLexer.cs`](../../TwinTech/AgentLab/AgentLabLexer.cs), [`AgentLabToken.cs`](../../TwinTech/AgentLab/AgentLabToken.cs), [`AgentLabTokenList.cs`](../../TwinTech/AgentLab/AgentLabTokenList.cs), [`AgentLabTrivia.cs`](../../TwinTech/AgentLab/AgentLabTrivia.cs) | Tokens with their places, trivia (whitespace, ends of lines, comments). |
| [`AgentLabParser.cs`](../../TwinTech/AgentLab/AgentLabParser.cs) | Recursive descent parser into the AST; parses scripts, command lists, definition files and fragments. |
| [`AbstractSyntaxTree/`](../../TwinTech/AgentLab/AbstractSyntaxTree/) | AST nodes (`BehaviourNode`, `StateNode`, `StateBodyNode`, `ActionNode`, `ReferenceNode`, `FieldGroupNode`, ...), attributes, control packets, and `NodeVisitor`. |
| [`SymbolTable/`](../../TwinTech/AgentLab/SymbolTable/) | `AgentLabSymbolTableBuilder` and `AgentLabSymbolTableNodeVisitor`: definitions read into symbols, the script checked against them. |
| [`AgentLabReferenceBinder.cs`](../../TwinTech/AgentLab/AgentLabReferenceBinder.cs), [`AgentLabReferenceSlot.cs`](../../TwinTech/AgentLab/AgentLabReferenceSlot.cs), [`AgentLabReferences.cs`](../../TwinTech/AgentLab/AgentLabReferences.cs) | References: binding values in reference places, checking and encoding them, finding every site. |
| [`AgentLabValues.cs`](../../TwinTech/AgentLab/AgentLabValues.cs) | Constant folding of `+ - * /`. |
| [`Analyzers/`](../../TwinTech/AgentLab/Analyzers/) | `ConstDeclarationOrderAnalyzer`: orders consts by what they name, refuses cycles. |
| [`AgentLabCompilerNodeVisitor.cs`](../../TwinTech/AgentLab/AgentLabCompilerNodeVisitor.cs) | Emits the bytecode objects (`ITwinAgentLab`). |
| [`AgentLabObjectDescs/`](../../TwinTech/AgentLab/AgentLabObjectDescs/) | Factories (`GraphDesc`, `StateDesc`, `CommandDesc`, ...) the compiler makes PS2 or Xbox objects with. |
| [`AgentLabCompiler.cs`](../../TwinTech/AgentLab/AgentLabCompiler.cs) | Entry points: `Compile`, `CompileCommands`, `Check`, `CheckCommands`, `Diagnose`, `DiagnoseCommands`. |
| [`AgentLabDecompiler.cs`](../../TwinTech/AgentLab/AgentLabDecompiler.cs) | `Decompile(item, resolver)`, calling the items' own `Decompile` methods. |
| [`Resolvers/`](../../TwinTech/AgentLab/Resolvers/) | Interfaces for what the compiler and decompiler look up, and defaults without a project. |
| [`AgentLabCompletion.cs`](../../TwinTech/AgentLab/AgentLabCompletion.cs) | Completion, signatures, hover, references and declarations at an offset. |
| [`Syntax/`](../../TwinTech/AgentLab/Syntax/) | The public syntax model (`AgentLabScript`), `AgentLabFormat` (what the decompiler writes), `BehaviourEdits` (text edits of scripts), value sites and slots. |
| [`AgentLabDefinitionFiles.cs`](../../TwinTech/AgentLab/AgentLabDefinitionFiles.cs), [`LabDefinitionsWriter.cs`](../../TwinTech/AgentLab/LabDefinitionsWriter.cs), [`AgentLabDefinitionTables.cs`](../../TwinTech/AgentLab/AgentLabDefinitionTables.cs) | Definitions by name: embedded files and ones registered at run time. |
| `*.lab`, [`AgentLabDefsPS2.json`](../../TwinTech/AgentLabDefsPS2.json), [`AgentLabDefsXbox.json`](../../TwinTech/AgentLabDefsXbox.json) | The definitions (generated). |
| [`Common/AgentLab/`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/) | The bytecode's parts: `TwinBehaviourStarter`, `TwinBehaviourAssigner`, `TwinBehaviourCondition`, `TwinBehaviourControlPacket`, `TaggedValue`, `AgentLabDefs`. |
| `Implementations/PS2/Items/RM2/Code/AgentLab/` | `PS2BehaviourGraph`, `PS2BehaviourState`, `PS2BehaviourStateBody`, `PS2BehaviourCommand`, `PS2BehaviourCommandPack`, `PS2BehaviourCommandsSequence` (and the Xbox subclasses). |

TT Lab's side: [`TT Lab.Core/Assets/Code/`](../../TT%20Lab.Core/Assets/Code/) (`ScriptReferences`, `BehaviourReferences`,
`ScriptDecompiler`, `BehaviourScriptLinks`, the resolvers in `Resolvers/`) and the editor's
[`TT Lab/AgentLab/`](../../TT%20Lab/AgentLab/) (`AgentLabCodeCompletion`, `AgentLabHoverHints`, `AgentLabNavigation`,
`AgentLabRename`, the TextMate grammar `agentlab.tmLanguage.json`).

## The pipeline

```mermaid
flowchart LR
    T[script text] --> L[AgentLabLexer]
    L --> P[AgentLabParser]
    P --> AST[AST nodes]
    AST --> B[AgentLabReferenceBinder]
    D[(definitions .lab)] --> S
    B --> S[Symbol pass<br/>AgentLabSymbolTableNodeVisitor<br/>+ ConstDeclarationOrderAnalyzer]
    S --> C[AgentLabCompilerNodeVisitor]
    C --> O[ITwinAgentLab objects<br/>graph, starter, pack, sequence]
    O --> W[Write: bytecode]
    W -.read.-> O2[items read from a chunk]
    O2 --> DC[Decompile + AgentLabFormat]
    DC --> T
```

`AgentLabCompiler.Compile(script, options)` runs it:

1. **Lex and parse.** `new AgentLabParser(new AgentLabLexer(script)).Parse()` gives a behaviour, a library, a command list or
   definitions, depending on what the text starts with. `ParseCommands()` takes only commands (an object's command pack).
2. **Symbols.** `new AgentLabSymbolTableBuilder().BuildBuiltInTypes().BuildActions(definitionsFile).BuildConditions()
   .CheckReferences(resolver).BuildFromAst(tree)`. Built-in types are the enums and consts every script has (object slots,
   `InstanceType`, the assigner's fields, the packet's settings and data, `InstanceFloat[126]`). `BuildActions` and
   `BuildConditions` read the definitions (parsed once per name and shared, `ParsedDefinitions`). `BuildFromAst` binds references,
   then checks the script and fills the symbol table, throwing its first error.
3. **Emit.** `AgentLabCompilerNodeVisitor` walks the tree and makes the bytecode objects through `CompilerOptions`' descs, so the
   same compiler makes PS2 or Xbox objects. The result (`CompilerResult`) holds them (`Get<T>()`) and a `CompilerStatus`.

Every entry point catches exceptions into its status: `Check` and `CheckCommands` stop at the first error, `Diagnose` and
`DiagnoseCommands` return an `AgentLabDiagnostics`: the syntax error the parse stopped at (nothing else is checked then), or
every error and warning of a script that parsed (`DiagnoseFromAst` checks every statement on its own and goes on past an error;
the first error is the one `Check` and `Compile` throw).

### The lexer

- The lexer reads the text by index. Every token knows its line and column (from 1) and its `Start`, `Length` and `End` (from 0,
  a string's quotes included).
- `AgentLabLexer.Tokenize(text)` (a lexer made with `collectTrivia`) gives an `AgentLabTokenList`: the tokens, the last one the end
  of the script, and `LeadingTrivia(i)`/`TrailingTrivia(i)` over one array of `AgentLabTrivia` (whitespace, ends of lines `\n` or
  `\r\n`, `//` comments without their end of line). Tokens and trivia give back the text exactly. A token's trailing trivia is
  what follows it on its line through the line's end; its leading trivia the rest before it (Roslyn's rule).
- Words: a word found in the keyword table takes its type; any other word is an identifier unless it names one of
  `AgentLabToken.TokenType`'s members in any case (the `AgentLabToken` constructor's `Enum.TryParse(..., ignoreCase: true)`),
  `Eof` excepted, so no word ends the script. `IsReservedKeyword(word)` tells which names the decompiler has to quote.
- A number that doesn't read (`99999999999`, `1.2.3`, `5-3`) is an `Undefined` token the parser reports as "Invalid number"; a
  character no token is made of (`@`, `#`) is an `Undefined` token of its own, which `UnknownCharacterError` names.

### The parser and the tree

- Every node is an `AgentLabTreeNode` with `Span` (a `Syntax/TextSpan` from its first token's start to its last token's end, trivia
  left out) and `FirstToken`/`LastToken`. The parser sets them with `Begin`/`Close`/`CloseList` from the tokens it ate: a behaviour,
  library or state covers its attributes, an attribute its brackets, a command and a statement its `;`, a value the parentheses
  around it. Nodes keep their names, braces, parentheses, an `if`'s comparison and the body statements (`StateBodyNode.*Statement`).
- `AgentLabSyntaxException` has the line, column, `Offset`, `Length` and `Span` of its token(s). An error a visitor throws without
  a place gets its node's (`NodeVisitor.Visit`: the node's `NameToken` or all of it).
- Operations group from the left. Values nest at most `AgentLabParser.MostNesting` (256) deep, an error at the token past it,
  so no script can run the parser's or the visitors' stack out.
- Fragments: `ParseFactor`, `ParseCondition`, `ParseActionList` and `ParseBehaviourReference` (internal) read one production over
  a whole text, which `Syntax/AgentLabFragment` exposes.
- The grammar comment at the top of `AgentLabParser.cs` is partly outdated (control packets are declared with `packet`); the code
  is the authority.

### Visitors

`NodeVisitor` dispatches by node type: a visitor registers handlers in its constructor with
`Visitors.Add(typeof(StateNode), VisitStateNode)`, and returns whatever the handler returns. Both the symbol pass and the compiler
are visitors over the same tree. To add a node type, add its class to `AbstractSyntaxTree/`, make the parser produce it, and
register a handler in **both** `AgentLabSymbolTableNodeVisitor` (checks, symbols) and `AgentLabCompilerNodeVisitor` (bytecode).

### The symbol pass

`AgentLabSymbolTableNodeVisitor` checks names, types, argument counts, packed fields and their ranges, references, attributes
and old spellings, and records symbols (states, packets, consts) for the compiler. Some of what it enforces:

- Consts are ordered by `ConstDeclarationOrderAnalyzer` (Kahn's algorithm, the first written first); consts depending on
  themselves are found with Tarjan's (no recursion) and reported as "Const X's value depends on itself".
- A const whose value has an error keeps the `Undefined` type, so its uses report nothing more. A const, state or packet named
  like something that exists (a built-in name, a command) gets a redefinition error.
- Values are literals, consts and enum values. Built-in consts (the packet's data and settings, `RefListIndex`) are only set, not
  read; `InstanceFloat[n]` is only a packet data value. Types compare by name.
- An enum's place takes a const of its enum (compiled to the value's bytes); an enum value where another kind goes is an error
  naming both ("PLACE is a value of Space, MoveSpeed takes a float"). `Described` words kinds the same way the edits
  (`BehaviourEdits.Described`) and the blueprint canvas do.
- Old command, condition and slot names, unread parameters, whole values for packed parameters and the 1.x attributes are refused
  with errors naming what to write now (`UnknownNameError`, `AgentLabParamSymbol.WhyNoField`).

### Emitting

`AgentLabCompilerNodeVisitor` builds the objects:

- **Arguments** by their parameter type: floats as their bits, ints, tagged values through `TaggedValue`, packed parameters
  through `PackFields` (starting from `FillerBits | LeftOutBits`, then each field shifted into place). Unread words get
  `AgentLabDefs.Filler` (0xCDCDCDCD, what the NTSC tools left there), unread fields its bits, an unread condition parameter
  `TwinBehaviourCondition.UnreadParameterFiller` (0). So the decompiler can leave unread values out and still compile back to
  bytes the game reads the same.
- **Bodies**: `else` compiles to condition 2, `completion` to condition 0 and sets the state's completion bit; the condition word
  of a first body run on completion is the completion block's (condition 0, parameter 0, not inverted).
- **A const of a tagged literal** compiles to that literal where a tagged argument takes it.

### Starters and IDs

The behaviours section keeps a starter at an even ID and its graph at the ID after it. `TwinBehaviourStarter.Compile()` writes
its ID into its header and gives its first assigner the graph after it plus one (the ID two past the starter's), the others 0;
`Compile(graph)` takes the graph's ID. Two retail starters don't sit right before their graph (AltEarth's 0xBFE of 0xBED and
labext's 0xF6C of 0xF65): TT Lab keeps those in `BehaviourGraph.StarterId`, and
[`BehaviourGraph.StarterIdOf(graph, graphId)`](../../TT%20Lab.Core/Assets/Code/BehaviourGraph.cs) gives the starter's ID a build
writes (instance templates and spawn scripts refer to starters). With a starter, `[Priority]` is the starter's and
`[GraphPriority(n)]` the graph's own.

## Decompiling

`AgentLabDecompiler.Decompile(item, resolver)` writes a graph, a command pack or a command sequence through the items' own
`Decompile` methods (`PS2BehaviourGraph`, `PS2BehaviourState`, `PS2BehaviourStateBody`, `TwinBehaviourCondition`,
`TwinBehaviourControlPacket`, `PS2BehaviourCommandsSequence`), which write every line through
[`Syntax/AgentLabFormat`](../../TwinTech/AgentLab/Syntax/AgentLabFormat.cs). `AgentLabFormat` is the one place that decides what
text looks like:

- Names: states `State_n`, packets `ControlPacket_n`; attributes in the order `[ControlPacket]`, `[UseObjectSlot]`,
  `[Interrupting]`; a body's values in the order threshold (only as an `else`'s or `completion`'s statement, and not 0.5), window
  (not 0), weight (not the threshold's default), restart (when set).
- Floats: a literal that lexes as a float and gives the same bits back (`TaggedValue.FloatLiteral`); a command's float argument
  without one is written as its bits in hex, a body's value (`Float`) as its round-trip text.
- References (`Reference`, `ReferenceValue`, `ChildReference`): bare when it lexes as an identifier and isn't reserved
  (`AgentLabLexer.IsReservedKeyword`), else quoted in the quote the text doesn't have (double first; a text with both is refused).
  A field holding what leaving it out compiles to is left out (whole words and condition parameters are always written), `none` and
  `any` are written as such, a value no name compiles back to (`IsNamed`) is its number, and a value the resolver has no name for
  is its number (`ReferenceNumber`: decimal, or the word's bits in hex where decimal doesn't lex). A child nothing names is its
  number (`state S(123)`).
- Packed arguments (`PackedArgument.Format`): the fields the game reads in declaration order, but those holding their left-out
  value; `unused*` fields of the Xbox's own layouts in hex.
- Unread values and the filler are never written, whatever the game's files have there. The NTSC disc's scripts have tens of
  thousands of unread words and packed words with leftover bits that aren't the filler; they don't come back, which is the one
  difference between a decompile-compile round trip and the disc's bytes.
- Every first body of a state with bit 10 decompiles as `completion` with its threshold, window and weight, whatever its stored
  condition (the game never evaluates it). A state with bit 10 and no bodies loses the bit.
- Control packet data are written in the order of their float slots.

Every script of the PAL archive, the NTSC disc and the Xbox disc decompiles and compiles back to its bytes but for what the game
never reads.

## Resolvers

Compiling and decompiling look things up through interfaces in
[`Resolvers/Interfaces/`](../../TwinTech/AgentLab/Resolvers/Interfaces/), which TT Lab implements against the project:

| Interface | Members | Used for |
|---|---|---|
| `ICompilerResolver` | `GetGraphResolver()`, `GetReferenceResolver()` | Everything a compile looks up. |
| `Compiler.IGraphResolver` | `ResolveGraphReference(name)` | The IDs of the graph and the linear behaviours the script declares. |
| `IReferenceResolver` | `Lookup(kind, text, isName)`, `Lookup(spec, text, isName)`, `CheckNumber(kind, value)` | What a name or string compiles to, and a warning for a number nothing has. |
| `Decompiler.IGraphResolver` | `GetStarterResolver()`, `GetReferenceNames()` | The graph's starter and the names its references are written by. |
| `IReferenceNameResolver` | `NameOf(kind, value)` | The name of what has a value, null for none (the number is written). |

Defaults without a project: `DefaultCompilerResolver(graphResolver, references)`, `Compiler.DefaultGraphResolver`
(`AddNewGraphRef`), `Decompiler.DefaultGraphResolver(starter, referenceNames)`, `NumbersOnlyReferences.Instance` (numbers as
they are, a name or URI an error), and `TableReferenceResolver`/`TableReferenceNames` for tests.

TT Lab's: `LabCompilerResolver` and `LabReferenceResolver` in
[`TT Lab.Core/Assets/Code/Resolvers/`](../../TT%20Lab.Core/Assets/Code/Resolvers/), backed by
[`ScriptReferences`](../../TT%20Lab.Core/Assets/Code/ScriptReferences.cs) and
[`BehaviourReferences`](../../TT%20Lab.Core/Assets/Code/BehaviourReferences.cs). A name finds what the requester's scope has
(its package and the packages it depends on, its own version, its chunk's variants, `AssetManager.FindByName`); a URI what it
names of the kind and version (outside the scope only a warning); collision surfaces and particle systems are the default
chunk's of the version; cutscenes compile to their `QueueObjectVideo` word. The build writes what it gives assets
(`IAsset.ExportTwinID`). See [../core/links-and-references.md](../core/links-and-references.md).

### How references compile

- `AgentLabReferenceBinder` (in `BuildFromAst`/`DiagnoseFromAst`) turns the values at reference places (whole words, packed
  fields and condition parameters the definitions mark, of known current commands with the right argument count) into
  `ReferenceNode`s. The parser knows no definitions, so a name there is a const until it's bound.
- `AgentLabReferenceSlot` checks and encodes a reference the same way in the symbol pass and the compiler: `none`/`any` the
  spec's values (or an error), a number as written within the place's range, a name or string through `Lookup`; an object's ID past
  0x7FFF is refused, IDs are masked, a value the place reads as none or any is refused; a const, an expression, a float, a bool or
  a tagged literal is an error; a field left out is its `LeftOut` value.
- A number in a reference place is asked of `CheckNumber` (a warning when nothing has it) unless it's the place's none or any, or
  a slot of a counted list past the count the script gives (`AgentLabActionSymbol.ReadsReference`).
- What a place refers to is its `AgentLabReferenceSpec` (`AgentLabReferenceDef.ToSpec`): `Kind`, `LeftOut` (none, else any,
  else 0), `Mask` (0x7FFF for object IDs the game masks, every bit otherwise), `Whole`, `Spawns`.
- `AgentLabReferences.Find(script, definitions, commandsOnly)` gives every reference site (`AgentLabReferenceSite`) of a script
  without the model, never throwing; the link index and move/rename rewrite scripts through it.

## Completion, hover and navigation

Scripts being typed rarely parse, so [`AgentLabCompletion`](../../TwinTech/AgentLab/AgentLabCompletion.cs) scans the text before
the caret instead of parsing:

| Method | Gives |
|---|---|
| `GetCompletions(script, offset, definitions, commandsOnly)` | Suggestions (`AgentLabCompletionKind`: keywords, commands, packed fields inside braces, tagged literal helpers inside calls, conditions, states, packets, object slots, references...). |
| `GetSignature(script, offset, definitions)` | The parameter hint of the call around the caret. |
| `GetHover(script, offset, definitions)` | A command's or condition's signature, a field's type and what it refers to, a keyword's or attribute's meaning. |
| `GetReference(script, offset, definitions)` | The reference whose span holds the offset (`AgentLabReference`: kind, form, spec, span, value, owner, parameter, field). |
| `GetDeclaration(script, offset)` | The declaration of a state or packet named at the offset (`execute`, `[StartFrom]`, `[ControlPacket]`). |
| `Warm(definitions)` | Parses the definitions ahead of time (TT Lab calls it off the UI thread when an editor activates). |

The editor's side (completion window, hover tooltip, Ctrl+click/F12) is in [`TT Lab/AgentLab/`](../../TT%20Lab/AgentLab/) and
[../editor/README.md](../editor/README.md).

## The syntax model and edits

The blueprint editor ([../editor/blueprints.md](../editor/blueprints.md)) reads and changes scripts as text through
[`Syntax/`](../../TwinTech/AgentLab/Syntax/), never through the AST:

- **`AgentLabScript.Parse(text, definitions)`** reads a script into a public, immutable model of what it's written as, never
  throwing: its `Error` (an `AgentLabSyntaxError`), its `Behaviour` (attributes, consts, starter, packets with their `UsedBy`,
  states with their attributes, child, bodies and commands, every part with a `TextSpan`), `Comments`, `NewLine`, `IndentUnit`,
  `ElementAt(offset)`, `OffsetOf`/`PositionOf`, and with definitions every reference site (`References`). The internal
  `SyntaxModelBuilder` makes it from the parser's tree, so the grammar is the parser's alone.
- **`AgentLabDefinitions.Of(...)`** says what the definitions say of every value: `CommandDefinition`, `ConditionDefinition`,
  `ParameterDefinition`, `FieldDefinition`, with descriptions and the text a new node writes.
- **`ValueSite`/`ValueSites`/`ValueSlot`** name a place a value goes (an argument, a field, a body value, a packet's setting, an
  assigner's field, a const's value) and what it takes (`AgentLabValueKind`, choices, range, `Format(text, out why)`).
- **`BehaviourEdits`** are text edits: each takes the `AgentLabScript` as it is and returns a `ScriptChange` (`OldText`,
  `NewText`, `NewScript`, non-overlapping `TextEdit`s, `Description`) or throws `AgentLabEditException` saying why. States, bodies,
  commands, packets, consts, the starter and assigners can be added, removed, moved, renamed and set (`SetValue`, `SetChild`,
  `SetStartState`, `ReplaceCommands`, `CopyState`, `MoveCommand`, ...). `WhyNotStateName`, `WhyNotPacketName` and
  `WhyNotConstName` check names.
- **Edits change only what they're about.** A name or value is its token alone; an element goes with its lines (the comment lines
  right above it, its trailing comment); a removal leaves its neighbours the longer of their gaps; new elements get their
  neighbours' gaps and indent and the script's line ends. Every result is parsed before it's returned, so an edit never leaves a
  script that doesn't read.

## The definitions

```mermaid
flowchart LR
    Decomp["twinsanity-reversed<br/>include/game/commands.h, conditions.h"] -->|AgentLabSync.py, clang record layouts| JSON["AgentLabDefsPS2.json<br/>AgentLabDefsXbox.json"]
    JSON -->|LabActionGenerator.py| LAB["ActionDefinitionsPs2.lab<br/>ActionDefinitionsXbox.lab<br/>ConditionDefinitions.lab"]
    JSON -->|embedded, read by PS2BehaviourGraph.GetAgentLabDefs| TT["TwinTech at run time"]
    LAB -->|embedded, parsed by the symbol pass| TT
    Engine["engine mods' commands"] -->|LabDefinitionsWriter + AgentLabDefinitionFiles.Register| TT
```

The commands and conditions are the decompilation's. Never edit the generated files by hand:

1. [`AgentLabSync.py`](../../TwinTech/AgentLabSync.py) (`python AgentLabSync.py <decomp folder> [--baseline <git revision>]`,
   run in `TwinTech/`, needs clang, git and the decomp's `build/compile_commands.json`) writes both JSON files from the classes'
   record layouts. The names the definitions had become `OldNames`, their packed layouts `OldFields`, taken from the committed
   definitions, so running it again on its own output changes nothing. After changing how it reads the layouts, pass
   `--baseline` the last TT Lab 1.x revision (the script's docstring names it), or this version's own changed layouts become old
   fields.
2. [`LabActionGenerator.py`](../../TwinTech/LabActionGenerator.py) (run in `TwinTech/`) writes the three `.lab` files from the JSON
   (the conditions from the PS2 JSON: both versions have the same).

`AgentLabDefs` (in [`Common/AgentLab/AgentLabDefs.cs`](../../TwinTech/TwinsanityInterchange/Common/AgentLab/AgentLabDefs.cs)) is the
JSON's model. A command (`AgentLabCommandDef`) has:

| Key | Meaning |
|---|---|
| `Arguments` | Each dword's type: `single`, `int32`, `hex`, or the tagged `tfloat`/`tint`/`tangle`. |
| `ArgumentNames` | The parameters' names, in the command's context. |
| `ArgumentFields` | By argument index, the packed fields: `Name`, `Bit`, `Width`, `Type` (`bool`, `int`, `sint`), together covering all 32 bits; a field's `Unread` and `Reference`. |
| `ArgumentReferences` | By argument index, what a whole word refers to. |
| `Unread` | The words the game never reads (the decomp's `unusedN` members, pointers the game sets itself). |
| `Description` | The class's comment, the hover hint. |
| `OldNames`, `OldFields` | TT Lab 1.x's names and layouts, kept only for the errors scripts get. |
| `Deleted` | A name 1.x had for an index the game has no class for (command 0 and 13 conditions). |

A condition (`AgentLabConditionDef`) has `Name`, `Parameter` (only where its check reads one), `ParameterReference`,
`Description`, `OldNames`, `Deleted`. A reference (`AgentLabReferenceDef`) has `Kind` (`object`, `surface`, `particle`,
`cutscene`), `None`, `Any`, `Whole` (the game compares the whole ID, not its low 15 bits), `Spawns` (the game makes an instance of
the object there, so a build brings the object into the chunks the script runs in), `CountedBy` (a list's slot and the count it's
read below) and `Hanging` (RequestFocus's hanging list).

In the `.lab` files the same reads:

```
action Name(float speed, ~int unused2, flags { int count : 4, ~int unused4 : 28 } [{ old fields }]) [OldName] "What it does" : 5;
condition Name(int parameter) [OldName] "What it does" : 46;
int<object, none = 0xFF, any = 0xFFFF, whole, spawns, countedBy = "target.objectCount", hanging = "choice.hangingCount"> name : 16
```

`~` marks what the game never reads (and a command or condition it has no class for). The parser refuses impossible references:
another kind, `whole` or `spawns` on what isn't an object, none equal to any, a hanging list without its count, values past the
range, a reference on anything but an int, a counted condition parameter, a count that isn't an int parameter or field of the
command.

Motion blocks are a special case: of a motion block's first 15 words, only what none of its layouts reads is unread, since its
kind (which picks the layout the game reads them by) is the script's. They're named after the layout the command's retail
scripts use (`MOTION_LAYOUTS` in `AgentLabSync.py`).

### The Xbox commands

The Xbox's commands are the PS2's where the Xbox's size is the PS2's. Nine differ: `SpawnResidentAgent` (8),
`DropAttachedObject` (48), `SendUserMessage` (54), `SendUserMessage2` (65), `SpawnResidentAgent2` (112), `UnlinkFromTarget` (163),
`StopTargetBehaviour` (172), `RestoreOwnObject` (184), `SetKeyNearestPlayer` (524). They keep every word, a word holding a PS2
argument whole named after it and the rest `paramN` (`XBOX_LAYOUTS` in `AgentLabSync.py`, worked out from both discs' scripts:
the Xbox's tools laid the halfwords and bytes the PS2 packs into one word out in words of their own). A word holding some of a
PS2 argument's fields has them, with what they refer to, and the rest of its bits as fields named after their first bit
(`param7 { int<object, spawns> id : 16, int unused16 : 16 }`), which the decompiler writes in hex. `XboxBehaviourCommand`
overrides `Defs` and `GetSize` to read them.

### Definitions made at run time

`LabDefinitionsWriter.Actions(definitions, source)` and `Conditions(...)` write an `AgentLabDefs` exactly the way
`LabActionGenerator.py` does. `AgentLabDefinitionFiles.Register(actionsText, conditionsText)` registers such definitions (a
project's PS2 definitions with what its engine changes add, see [../core/engine.md](../core/engine.md)) under
`ActionDefinitionsPs2.lab#` and 12 hex digits of both texts' SHA-256, refusing text that doesn't parse or defines a name twice.
A registration stays for the process; the symbol pass, completion and hover read every definitions name through
`AgentLabDefinitionFiles.ReadText`, so a registered name works like an embedded one. Register the commands before their
conditions are built (`BuildActions` before `BuildConditions`).

TT Lab picks a script's definitions with `Project.GetActionDefinitionsFile(asset)`, by the asset's version of the game.

## Rules and pitfalls

- **Change the script and the writer together.** `LabDefinitionsTests.TheWriterWritesTheGeneratedFiles` fails when the JSON and
  the `.lab` files, or `LabActionGenerator.py` and `LabDefinitionsWriter`, disagree.
- **Every command must keep what the game reads.** `AgentLabTests.EveryCommandKeepsWhatTheGameReads` and
  `EveryConditionKeepsWhatTheGameReads` put made-up words through every command and condition of both tables.
- **The symbol pass and the compiler must agree.** A value the check accepts must compile, and the reference slot's rules are
  shared (`AgentLabReferenceSlot`) for that reason; keep new checks in one place both use.
- **Definitions are parsed once per name.** They're shared between threads (`ParsedDefinitions`), so treat the trees as read-only.
  Checks run in parallel (`AgentLabTests.ChecksCanRunInParallel`).
- **Never let the lexer drop text.** Tokens plus trivia must give back the script; edits and the syntax model depend on it
  (`AgentLabTriviaTests`).
- **Don't add keywords lightly.** A new keyword or token type name breaks scripts that use the word as a name; the decompiler
  quotes such names, but existing projects store scripts as text.

## Extending it

- **A new command or condition**: change the decompilation, run `AgentLabSync.py`, then `LabActionGenerator.py`. For a command
  only an engine mod has, see [../core/engine.md](../core/engine.md).
- **A new attribute or statement**: a token (in `AgentLabToken.TokenType` and the lexer's keyword table), a node, parsing, a
  handler in both visitors, a line in `AgentLabFormat` for the decompiler, the syntax model (`SyntaxModelBuilder` and its
  `*Syntax` class), completion and hover, and tests in each of the suites below.

## Tests

In [`TT Lab.Core.Tests/TwinTech/`](../../TT%20Lab.Core.Tests/TwinTech/): `AgentLabTests`, `AgentLabCheckAndCompileTests`,
`AgentLabTriviaTests`, `AgentLabSpanTests`, `AgentLabSyntaxModelTests`, `AgentLabFormatTests`, `AgentLabDiagnosticsTests`,
`AgentLabCompletionTests`, `AgentLabReferenceCompileTests`, `AgentLabReferenceDecompileTests`, `AgentLabReferencesFindTests`,
`AgentLabDefinitionsTests`, `LabDefinitionsTests`, `BehaviourEditsTests`, `BehaviourNodeEditsTests`, `BehaviourGraphTests`,
`BehaviourGraphTemplateTests`. TT Lab's side: `TT Lab.Core.Tests/Assets/ScriptReferenceTests`, `ScriptImportTests`,
`Build/GraphStarterBuildTests`, `Build/ScriptReferenceBuildTests`, `Projects/ReusedGraphIdTests`, `Tools/EngineAgentLabTests`,
and in `TT Lab.Tests/Editor/`: `AgentLabCodeCompletionTests`, `AgentLabGrammarTests`, `BehaviourEditorTests`,
`ScriptReferenceEditorTests`.

## See also

- [agentlab.md](agentlab.md): the language
- [../game-reference/behaviour-scripts.md](../game-reference/behaviour-scripts.md): what the game does with the bytecode
- [../editor/blueprints.md](../editor/blueprints.md): the node graph editor built on the syntax model
- [../core/links-and-references.md](../core/links-and-references.md): the link index scripts feed

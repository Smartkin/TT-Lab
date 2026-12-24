# Code style

The codebase spans several eras: a port from WPF, Caliburn.Micro view models, the ReactiveUI property-graph editors,
the 2.0.0 core split. **Match the file you're in**: consistency within a file matters more than uniformity across
files. The rules below are for new code.

## Layout and naming

- **Namespaces**: file-scoped (`namespace X;`) in new files. Don't convert existing block-scoped files unless you're
  rewriting them.
- **Braces**: Allman braces, 4-space indent, braces even around a single-statement `if`. Prefer early-return guard
  clauses. Put a blank line after a closing block before the next statement.
- **Naming**:
  - PascalCase for types, methods, properties and public or protected members.
  - `_camelCase` for private instance fields, PascalCase for `private static readonly` fields.
  - `UPPER_SNAKE_CASE` for game IDs in `TwinTech/TwinsanityInterchange/Enumerations/Constants.cs`.
  - Game item interfaces are `ITwinX`, their PS2 implementations `PS2AnyX` or `PS2X`, asset data classes `XData`.
- **Names follow what the game does.** TwinTech's names and descriptions follow what the decompilation
  (`twinsanity-reversed`) found a value does. Values it shows are never read keep `Unused` or `Leftover` names, see
  [../twintech/README.md](../twintech/README.md).

## Types and syntax

- For binary-format fields and game data (TwinTech items, asset data mirroring a game struct) use the explicit BCL names
  `UInt32`, `Int32`, `UInt16`, `Single`, `Byte`, so the widths are obvious. Elsewhere new code uses the keywords
  (`string`, `bool`, `int`). `.editorconfig` forces neither.
- `var` for locals, target-typed `new()`.
- Collection expressions (`[]`) everywhere but TwinTech. **TwinTech is C# 11**: no collection expressions, no class
  primary constructors, no nullable annotations.
- Hex literals for IDs, masks and bit shifts (`_header >> 0xB & 0x1`), and `{id:X}` when formatting an ID.
- `nameof(...)` for property-change notifications and attribute references.
- `Debug.Assert` for internal invariants. Throw exceptions for bad input or bad game data.
- `using var` for streams, readers and writers.

## Comments and XML documentation

- Keep comments for what the code can't say: hacks, workarounds, bit layouts, format quirks, ordering requirements, and
  why something is done a surprising way. Don't narrate what the code does.
- No XML doc comments on new internal members, except in TwinTech's public interfaces and in files that already document
  every member.
- **The public surface of TT Lab.Core and TT Lab is documented.** Their public types are the plugin API: every public
  type and member has an XML summary saying what it is, when TT Lab calls it and on which thread, what it may do, and
  an `<example>` where an extension point's use isn't obvious. A missing summary doesn't build (CS1591 is an error in
  both projects, CS1573 is off). So make a type public only when plugins should see it, see
  [../core/plugins.md](../core/plugins.md).

## Where code goes

- **Nothing in TT Lab.Core may reference a UI framework**, see [../architecture/overview.md](../architecture/overview.md).
- **New editors use the property-graph system** ([../editor/documents-and-property-graph.md](../editor/documents-and-property-graph.md)),
  not the legacy Caliburn.Micro view models. Keep the legacy style when you edit one of those files.
- **Changes in `TwinTech/` must keep the game's files byte-identical** when nothing was edited. Every retail file
  TwinTech knows reads and writes back the same, see [../twintech/README.md](../twintech/README.md).
- **Generated files are regenerated, never edited**: the AgentLab definitions (`ActionDefinitions*.lab`,
  `ConditionDefinitions.lab`), the snapshots, `Plugins/API.md`. See
  [../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md) and [testing.md](testing.md).

## Notes for the next contributor

`CLAUDE.md` at the repository's root holds the maintainers' working notes on every subsystem. Keep its paragraph on a
subsystem up to date when you change how it works, and these pages too.

## See also

- [testing.md](testing.md)
- [../architecture/threading.md](../architecture/threading.md): the threading rules, which are part of writing correct
  code here.

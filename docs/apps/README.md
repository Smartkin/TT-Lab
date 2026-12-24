# The other programs

Besides the TT Lab editor, the solution builds three programs on TT Lab.Core. This page says what each is for, how they
share code with TT Lab, and covers the Twinsanity Command Interface, a developer's scratch harness.

| Program | Project | For | Page |
|---|---|---|---|
| **TT Lab ModManager** | [`TT Lab.ModManager/`](../../TT%20Lab.ModManager/) | Players: install mods on their own disc (a new disc image) or into the PC port | [modmanager.md](modmanager.md) |
| **TT Lab Converter** | [`TT Lab.Converter/`](../../TT%20Lab.Converter/) | Players and the PC port's author: turn the PS2 disc (or a project) into the PC port's files | [converter.md](converter.md) |
| **Twinsanity Command Interface** | [`Twinsanity Command Interface/`](../../Twinsanity%20Command%20Interface/) | Developers: one-off comparisons and measurements of game files | below |

## How they're built

```mermaid
flowchart BT
    twintech["TwinTech"]
    core["TT Lab.Core (no UI)"]
    pc["TT Lab.Pc"]
    ttlab["TT Lab (editor)"]
    mm["TT Lab.ModManager"]
    conv["TT Lab.Converter"]
    cli["Twinsanity Command Interface"]
    shared["Shared/ (DBusShutdown.cs, Look/)"]
    core --> twintech
    pc --> core
    ttlab --> core
    mm --> pc
    conv --> pc
    cli --> core
    shared -. compiled into .-> ttlab
    shared -. compiled into .-> mm
    shared -. compiled into .-> conv
```

- **The ModManager and the converter reference TT Lab.Core and TT Lab.Pc, never TT Lab.** An assembly of the editor
  would bring Avalonia's editor-only packages, Dock, Silk.NET and the rest along. `TT Lab.ModManager.Tests`'
  `BoundaryTests` checks the references and the `deps.json`; TT Lab.Core itself is kept free of UI frameworks by
  `CoreBoundaryTests` ([architecture/overview.md](../architecture/overview.md)).
- What they share with TT Lab's UI is compiled from [`Shared/`](../../Shared/) into each: `Shared/DBusShutdown.cs` (as
  `Util/DBusShutdown`, the Linux D-Bus workaround on quit, see [editor/avalonia-notes.md](../editor/avalonia-notes.md))
  and `Shared/Look/` (TT Lab's dark look: `TtLabLook.axaml`, which each app's `App.axaml` includes first, plus tooltip
  and combo box fixes).
- Both are WinExes of .NET 8 with compiled bindings, server GC with dynamic adaptation (they build the game's chunks in
  parallel like TT Lab), embedded symbols in Release, an `app.manifest`, and Avalonia, Fluent, Simple and Inter 11.3.12
  with ReactiveUI.Avalonia 11.3.8 (Avalonia.Diagnostics only in Debug).
- Both import [`NativeLibs.targets`](../../NativeLibs.targets) (PS2ImageMaker's native libraries into `runtimes/*/native`
  of the build, next to the executable when published for a runtime) and [`Publish.targets`](../../Publish.targets).
  `Publish.targets` publishes again the packages only TT Lab.Core references: as soon as one package reference isn't
  published (`Publish="false"`, which the single-file analyzer's ILLink tasks and Avalonia.Diagnostics in Release are),
  the SDK leaves out the packages only a project reference brings in, and the single file couldn't load Newtonsoft.Json.
- Published for a runtime, each is one **self-contained, compressed single file** (players don't have .NET), with the
  native libraries (PS2ImageMaker, SkiaSharp, HarfBuzzSharp) next to it. Both have a `--self-test` that CI runs on the
  published executable; see [getting-started/ci-and-publishing.md](../getting-started/ci-and-publishing.md).
- TT Lab.Core exposes its internals to both and to their test projects (`InternalsVisibleTo`); their own types are
  internal (views have `x:ClassModifier="internal"`).
- Each has its own settings file through the core's `Preferences` (`UserFolders.ModManagerSettingsFile`,
  `UserFolders.ConverterSettingsFile`) and its own log prefix in the shared logs folder (`modmanager_*`, `converter_*`),
  see [core/preferences-and-logging.md](../core/preferences-and-logging.md).
- Their view models are plain `ReactiveObject`s with a small `Command` class of their own that doesn't go through
  ReactiveUI's schedulers, so tests run commands where they are. Dialogues go through an `IDialogs` interface tests
  answer themselves. `MainThread.Current` is set to the app's `IMainThread` (`ModManagerMainThread`,
  `ConverterMainThread`), which is how the core hands work to the UI thread.
- Their tests use Avalonia.Headless.XUnit over the app's own `App`, `TestSupport` compiled in, in a collection that runs
  one at a time with `TestEnvironment`'s temporary folders and settings.

## The Twinsanity Command Interface

[`Twinsanity Command Interface/Program.cs`](../../Twinsanity%20Command%20Interface/Program.cs) is a console program used as
a scratch harness for TwinTech and AgentLab experiments, and a few comparison tools. It is **not a real CLI**: there's
no argument parsing to speak of, and what runs without a recognised first argument is whatever experiment was last left
in `Main` (much of it commented out). It references TwinTech and TT Lab.Core (not TT Lab) and sees TT Lab.Core's
internals (`InternalsVisibleTo "Twinsanity Command Interface"`).

The modes `Main` recognises:

| Command | Does |
|---|---|
| `psmdiff <a.psm> <b.psm>` | Compares two PSM files part by part: texture headers, data, decoded pixels (same, flipped, re-palettized) and materials |
| `psfdiff <a.psf> <b.psf>` | The same for fonts |
| `psmdump <file.psm> <index>` | Dumps a PSM texture's GS memory region up to its palette, through the palette |
| `psfdump <file.psf>` | Lists a font's characters: code, page, UV and size |
| `dupes <chunk.rm2>` | How many items of each graphics section have the same bytes as another (IDs aside) |
| `neardupes <chunk.rm2>` | Pairs of graphics items whose bytes differ in only a few places |
| `gfxlist <chunk.rm2>` | Every graphics item with its length, and materials' names and textures |
| `bvhstats <chunk.rm2>` | The game's collision tree of a chunk against what `BvhBuilder`'s strategies build of the same triangles, measured under the game's ray walk |
| `graphdump <chunk> <folder> <ids or names...>` | Writes the decompiled scripts of the chunk's behaviour graphs, `<file>_<id>.lab` each, for diffing |

Use it for throwaway investigations; anything worth keeping belongs in a test or in TT Lab.

## See also

- [modmanager.md](modmanager.md), [converter.md](converter.md)
- [core/mods.md](../core/mods.md), [core/pc-package.md](../core/pc-package.md)
- [getting-started/building-and-running.md](../getting-started/building-and-running.md)

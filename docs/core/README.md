# TT Lab.Core

`TT Lab.Core` is the part of TT Lab that has no user interface: projects, assets and their data, unpacking the player's game discs,
saving, building, packages and overrides, mods, prefabs, the link index, the plugin system's core and the tools TT Lab drives (PCSX2,
Blender, the twinstudio tools, the engine). TT Lab (the Avalonia editor), the ModManager, the PC converter and the Twinsanity Command
Interface are all built on it. Read this page first if you are going to touch anything below the editor, then the page of the subsystem
you need.

## What the core is

| | |
|---|---|
| Project | [`TT Lab.Core/TT Lab.Core.csproj`](../../TT%20Lab.Core/TT%20Lab.Core.csproj), assembly `TT Lab.Core`, root namespace `TT_Lab` |
| Target | .NET 8, C# 12 (the framework's default), nullable enabled, unsafe allowed, no implicit usings |
| References | [TwinTech](../twintech/README.md) (the game's formats), Newtonsoft.Json, GlmSharp, geometry3Sharp, SharpHash, SkiaSharp, System.Reactive, System.Text.Json, Microsoft.Msagl. Never a UI framework |
| Used by | `TT Lab`, `TT Lab.ModManager`, `TT Lab.Pc`, `TT Lab.Converter`, `Twinsanity Command Interface` and their test projects |
| Internals | Visible to TT Lab, the ModManager, the PC projects, the Command Interface and every test project (`InternalsVisibleTo` in the `.csproj`). Most types are `internal`; the public surface is the plugin API |

The files keep the namespaces they had when they lived in TT Lab: `TT Lab.Core/Project/Project.cs` is `TT_Lab.Project.Project`,
`TT Lab.Core/Assets/SerializableAsset.cs` is `TT_Lab.Assets.SerializableAsset`. A XAML view in TT Lab that names a core type has to map
the namespace with its assembly (`xmlns:assets="clr-namespace:TT_Lab.Assets;assembly=TT Lab.Core"`): Avalonia's XAML compiler only looks
in the view's own assembly for a `clr-namespace` without one.

### The boundary

The core must stay usable by programs without TT Lab's UI, so it never references Avalonia, ReactiveUI, Caliburn, Splat, Dock,
AvaloniaEdit, Silk.NET, SoundFlow or TT Lab itself. `Architecture/CoreBoundaryTests` in `TT Lab.Core.Tests` fails when the core or
anything it depends on references one of them, and when the core embeds a file other than the few it is allowed to (boat guy, the level
select's patch, the cutscene fixes, the engine's pins and the decompilation's requirements lock).

Where the core needs something only a UI can do (ask a question, show progress, close editors), it calls an interface that the program
plugs in:

| Interface | What it does | TT Lab's implementation | Without a UI |
|---|---|---|---|
| [`IProjectHost`](../../TT%20Lab.Core/Hosting/IProjectHost.cs) | Asks about migrations, missing game discs, missing mods, plugin consent and leaving legacy mode; reports errors; shows progress | `Services/Hosting/AvaloniaProjectHost` | `HeadlessProjectHost`: declines every question, logs progress |
| [`IEditorHost`](../../TT%20Lab.Core/Hosting/IEditorHost.cs) | Closes the editors showing assets (asking about unsaved changes), follows deleted and moved assets, shows changed assets again | `Services/Hosting/EditorsHost` | none (`EditorHost.Current` is null) |
| [`IMainThread`](../../TT%20Lab.Core/Hosting/IMainThread.cs) | Runs or posts work on the UI thread | `Services/Hosting/AvaloniaMainThread` | runs the work in place |

`TT Lab/Services/Hosting/CoreWiring.Connect()` installs TT Lab's implementations once and subscribes the editors to the core's events
(override layers changing, Replace everywhere writing files, and so on). See [the architecture overview](../architecture/overview.md) for
how the layers fit together and [threading](../architecture/threading.md) for what may run where.

### The open project

There is one open project per process, [`ProjectContext.Current`](../../TT%20Lab.Core/Project/ProjectContext.cs) (an `IProject`, the
concrete class is [`Project`](../../TT%20Lab.Core/Project/Project.cs)). It is set by the
[`ProjectManager`](../../TT%20Lab.Core/Project/ProjectManager.cs) that opens or creates it and can be read from any thread. Read it when
you need it and don't keep it: it changes as projects open and close. `AssetManager.Get()` is the open project's asset manager and
throws while no project is open.

## Folders of the core

| Folder | What's in it | Docs |
|---|---|---|
| [`Project/`](../../TT%20Lab.Core/Project/) | `Project`, `ProjectManager`, creation and unpacking, retail packages and releases, migration, the build (`Build/`, `BuildCache`), the link index (`Links/`), prefabs (`Prefabs/`), legacy mode | [projects](projects.md), [building](building.md), [links](links-and-references.md), [prefabs](prefabs.md) |
| [`Assets/`](../../TT%20Lab.Core/Assets/) | Asset metadata classes by category, `AssetManager`, `LabURI`, chunks' files (`Chunks/`), overrides (`Overrides/`), factories (`Factory/`), importers (`Importing/`), raw items (`Raw/`), Replace everywhere (`Replace/`), deleting, moving and duplicating | [assets](assets.md), [chunks](chunks.md), [overrides](overrides-and-mod-layers.md), [IDs](ids.md) |
| [`AssetData/`](../../TT%20Lab.Core/AssetData/) | The data classes (`AbstractAssetData` subclasses), including model files (`Graphics/TlModel/`) | [assets](assets.md), [models](../models/README.md) |
| [`AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/) | Turn the game's items into assets when a disc is unpacked | [projects](projects.md#unpacking-a-disc) |
| [`Attributes/`](../../TT%20Lab.Core/Attributes/) | `[Editable]`, `[EditorParam]`, `[ReferencesAssets]`, `[OnReferenceDeleted]`, `[OverrideList]`, `[NoChunkOverrides]`, `LinkScope` | [editor attributes](../editor/documents-and-property-graph.md) |
| [`Mods/`](../../TT%20Lab.Core/Mods/) | Mod manifests and packages, mod layers, conflicts, ID collisions, export and install | [mods](mods.md), [mod layers](overrides-and-mod-layers.md#mods-in-a-project) |
| [`Plugins/`](../../TT%20Lab.Core/Plugins/) | The plugin system's core: catalog, loader, checks, ledger, API | [plugins](plugins.md) |
| [`Discs/`](../../TT%20Lab.Core/Discs/), [`Libraries/`](../../TT%20Lab.Core/Libraries/), [`Patching/`](../../TT%20Lab.Core/Patching/) | Reading discs and images, writing ISO and XDVDFS images, hard links, the binary patch | [discs](discs-and-patching.md), [user folders](user-folders.md#hard-links-and-disc-staging) |
| [`Tools/`](../../TT%20Lab.Core/Tools/) | PCSX2 (`Pcsx2/`), Blender's asset side (`Blender/`), the engine (`Engine/`), the tools' installer (`Install/`), the twinstudio tools | [Play](play-in-pcsx2.md), [engine](engine.md), [live link](../blender-addon/live-link.md) |
| [`Blueprints/`](../../TT%20Lab.Core/Blueprints/) | The blueprints' model and layout | [blueprints](../editor/blueprints.md) |
| [`Hosting/`](../../TT%20Lab.Core/Hosting/) | The host interfaces above | |
| [`Services/`](../../TT%20Lab.Core/Services/), [`ServiceProviders/`](../../TT%20Lab.Core/ServiceProviders/) | ID generators for new assets | [IDs](ids.md#ids-of-new-assets) |
| [`Util/`](../../TT%20Lab.Core/Util/) | `DirectoryCase`, `AtomicFile`, `NameRules`, `FuzzyMatch`, `UserFolders`, `SafeExtraction`, `FileListing`, `FileLock`, ... | [user folders](user-folders.md) |
| `Log.cs`, `Preferences.cs` | Logging and the user's settings | [preferences and logging](preferences-and-logging.md) |

## The main ideas in one picture

A project is a folder of packages. Four of them are the game's (unpacked from the player's discs, read-only); one is the project's own.
What the project changes of the game's assets is kept as small JSON deltas (overrides) in its own package, and mods the project depends on
add read-only layers in between. Assets link to each other by `res://` URIs, never by the game's IDs: the build works the IDs out.

```mermaid
flowchart TB
    subgraph Project["Project folder"]
        tson["&lt;Name&gt;.tson<br/>(version, releases, mods, plugins)"]
        subgraph assets["assets/"]
            g2["Global PS2 / PS2<br/>Global XBOX / XBOX<br/>(the game's, read-only)"]
            own["&lt;Name&gt;<br/>(the project's own package:<br/>its assets, overrides, additions)"]
        end
        mods["mods/&lt;id&gt;/<br/>(read-only mod layers)"]
        disc["disc/ps2, disc/xbox<br/>(copies of the player's game files)"]
        build["build/<br/>(outputs, caches, index)"]
    end
    disc -- "unpack (resolvers)" --> g2
    g2 -- "layer 0" --> eff["The assets TT Lab works with<br/>(game's + mods' + project's values)"]
    mods -- "layers 1..n" --> eff
    own -- "last layer" --> eff
    eff -- "build (item factories)" --> build
```

## Pages of this section

Pages of the project's model and the asset system:

| Page | What it covers |
|---|---|
| [projects.md](projects.md) | The project lifecycle: create, open, save, folders named in another case, projects shared without the game's assets, both versions in one project, the CWD rules |
| [assets.md](assets.md) | `IAsset`/`SerializableAsset`, `AbstractAssetData`, sidecars, `LabURI`, `AssetManager`, data lifetime, internal assets, deletion, textures' pixels, importers, adding a new asset type |
| [chunks.md](chunks.md) | A chunk's JSON file, layouts, chunk overrides and views, what a chunk holds, raw items |
| [overrides-and-mod-layers.md](overrides-and-mod-layers.md) | Package overrides' engine, the override store, saving the game's assets, legacy mode, the write guard, editing, adding and taking out game assets, mods in a project, mod layers |
| [ids.md](ids.md) | Graphics IDs, IDs from URIs, layout indexes, ID allocation, IDs of mods' assets |
| [links-and-references.md](links-and-references.md) | The link index, Find usages, link rules, moving and duplicating, Replace everywhere, deletion's reference fixing, plain ASCII names |
| [prefabs.md](prefabs.md) | The prefab library, instance, element, group and scenery prefabs, prefabs made of the chunks, pictures |
| [user-folders.md](user-folders.md) | User folders, safe archive extraction, file listings, file locks, hard links and disc staging |

Pages of building, playing and distributing:

| Page | What it covers |
|---|---|
| [building.md](building.md) | The build pipeline: PS2 and Xbox outputs, profiles, build steps, parallel builds, the memory gate, failures, the build cache |
| [play-in-pcsx2.md](play-in-pcsx2.md) | Play, Reload and Stop, the dev folder, the executable patch, PINE, releases, the level select |
| [discs-and-patching.md](discs-and-patching.md) | Reading the player's disc, the binary patch, installing the tools |
| [mods.md](mods.md) | The `.ttmod` format, the install plan, installing, exporting, Export Mod |
| [engine.md](engine.md) | Engine tools, sources, builds, definitions, patches, engine mods |
| [plugins.md](plugins.md) | The plugin system: manifest, catalog, checks, loader, ledger, editor side, SDK, template, sample |
| [preferences-and-logging.md](preferences-and-logging.md) | `Preferences`, settings files, logging, Discord Rich Presence |
| [pc-package.md](pc-package.md) | `TT Lab.Pc`: what makes the PC port's package |
| [cutscenes.md](cutscenes.md) | Recorded cutscenes in TT Lab: assets, unpacking, building, the executables' patches |

## Rules that hold everywhere in the core

- **No UI types, no UI thread assumptions.** Data is loaded, saved and exported on whatever thread needs it; builds and project creation
  run on the task pool. Go through `IMainThread` or a host interface for anything the UI must do.
- **Don't change the current directory from code that can run in parallel.** Creating, opening and saving a project still call
  `Directory.SetCurrentDirectory`; everything else (data load and save, deletion, the build) works with absolute paths. See
  [projects.md](projects.md#the-current-directory).
- **The game's packages are read-only** outside legacy mode. Saving one of their assets writes an override; the
  [write guard](overrides-and-mod-layers.md#the-write-guard) refuses any other write into them.
- **Never keep a link as plain text.** Links are `LabURI` members of data marked `[ReferencesAssets]`, which moving, deleting, Replace
  everywhere and a mod's export all follow. See [links-and-references.md](links-and-references.md).
- **Write whole files.** Make the content before opening the file; use `Util/AtomicFile` for files that must never be cut short. See
  [assets.md](assets.md#writing-files).
- **No game data in the repository or the tests.** Projects are made from the player's own discs. Tests build made-up data
  (`TestSupport/TestProject`, `FakeDisc`, `TestArchives`).

## Tests

`TT Lab.Core.Tests` references the core and TwinTech alone (no Avalonia) and holds the tests that need neither TT Lab nor an Avalonia
application: formats, assets, overrides, the link index, building, `ProjectManagerTests` opening projects headless,
`Architecture/CoreBoundaryTests`. Tests that need TT Lab's types go in `TT Lab.Tests`. Both compile the shared helpers of
[`TestSupport/`](../../TestSupport/) at the repository's root; `TestSupport/TestProject` opens an empty project with the base packages in a
temporary folder, and tests using it belong in `[Collection(ProjectCollection.Name)]` because the open project is global. See
[testing](../getting-started/testing.md).

## See also

- [Architecture overview](../architecture/overview.md) and [threading](../architecture/threading.md)
- [The editor](../editor/README.md), which is built on the core
- [TwinTech](../twintech/README.md), the formats library the core builds on
- [Glossary](../glossary.md)

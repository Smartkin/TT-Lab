# Architecture overview

This page describes how the TT Lab solution is put together: the projects and what depends on what, the line between the UI-free
core and the Avalonia editor, how the editor wires the core in, dependency injection and the service locator, where each kind of code
lives, and the path a typical action takes through the layers. Read it first if you are new to the codebase; the other pages go deeper
into each layer.

## The projects

| Project | What it is | Language and build settings |
|---|---|---|
| [`TwinTech/`](../../TwinTech/) | Reads and writes Crash Twinsanity's binary formats (PS2 and Xbox), and the AgentLab script language (compiler, decompiler, completion). Root namespace `Twinsanity`. | C# 11 (`LangVersion 11`): no collection expressions or class primary constructors. Nullable off. XML docs generated. |
| [`TT Lab.Core/`](../../TT%20Lab.Core/) | The UI-free core shared by the editor, the ModManager and the converter: assets, projects, unpacking and building, packages and overrides, prefabs, Play in PCSX2, importers and exporters, mods, discs, the binary patch, the tools' installer, the engine tools, the plugin system's core, the blueprints' model and layout. Assembly `TT Lab.Core`, namespace `TT_Lab`. | C# 12 (.NET 8's default, no `LangVersion`), nullable on, unsafe allowed, no implicit usings, no UI framework. Public surface documented (CS1591 is an error). |
| [`TT Lab/`](../../TT%20Lab/) | The Avalonia desktop editor. Assembly `TT Lab`, namespace `TT_Lab`. | C# 12 (.NET 8's default), nullable on, unsafe allowed. Public surface documented (CS1591 is an error). Compiled bindings by default. Server GC. |
| [`TT Lab.Pc/`](../../TT%20Lab.Pc/) | Makes the PC port's resource package and levels ([`PC_FORMAT.md`](../../PC_FORMAT.md)) of an open project, for the converter and the ModManager. No UI. Namespace `TT_Lab.Pc`. | Nullable on, no implicit usings. |
| [`TT Lab.ModManager/`](../../TT%20Lab.ModManager/) | The players' app that installs mods into a disc image or for the PC port. Avalonia on the core and `TT Lab.Pc`. Assembly `TT Lab ModManager`. | Nullable on, compiled bindings, published as one self-contained file. |
| [`TT Lab.Converter/`](../../TT%20Lab.Converter/) | The PC converter: the game or a project as the PC port's files, with a window and a command line. Assembly `TT Lab Converter`. Its UI-free part is `Converting/`. | Nullable on, compiled bindings, published as one self-contained file. |
| [`Twinsanity Command Interface/`](../../Twinsanity%20Command%20Interface/) | A console app used as a scratch harness for TwinTech and AgentLab experiments. | Not a real CLI. |
| [`TT Lab.Core.Tests/`](../../TT%20Lab.Core.Tests/) | xUnit tests of the core and TwinTech, without Avalonia. | References the core and TwinTech alone. |
| [`TT Lab.Tests/`](../../TT%20Lab.Tests/) | xUnit tests of the editor, in Avalonia's headless platform. | |
| `TT Lab.ModManager.Tests/`, `TT Lab.Converter.Tests/`, `TT Lab.Pc.Tests/` | xUnit tests of those programs. | |
| [`TestSupport/`](../../TestSupport/) | Test helpers (made-up discs, chunks, animations, mods, plugins) every test project compiles in as source. | Uses only the core and TwinTech. |
| [`Shared/`](../../Shared/) | Source that TT Lab, the ModManager and the converter each compile: [`DBusShutdown.cs`](../../Shared/DBusShutdown.cs) and the shared look, [`Look/`](../../Shared/Look/). | Not a project: the three project files link the files in. |
| [`Plugins/`](../../Plugins/) | The test plugins (`Tests/`), the sample plugin (`Sample/`), the plugin SDK (`Sdk/`) and template (`Template/`), and the plugin authors' guide and API reference. | See [Plugins/README.md](../../Plugins/README.md). |
| [`TT Lab/BlenderTools/`](../../TT%20Lab/BlenderTools/) | The Python Blender add-on (`twin_tech_tools`), managed with `uv`. | See [the add-on's README](../../TT%20Lab/BlenderTools/README.md) and [../blender-addon/README.md](../blender-addon/README.md). |

The test data is always made up in the tests: no test reads the game's files. See [../getting-started/testing.md](../getting-started/testing.md).

## What depends on what

The project references, as the `.csproj` files have them (test projects and plugins left out but for the two plugin parts, which show
the same split as TT Lab itself):

```mermaid
graph TD
    TwinTech
    Core["TT Lab.Core"]
    Lab["TT Lab (editor)"]
    Pc["TT Lab.Pc"]
    MM["TT Lab.ModManager"]
    Conv["TT Lab.Converter"]
    TCI["Twinsanity Command Interface"]
    Shared["Shared/ (linked source)"]
    PCore["a plugin's core part"]
    PEditor["a plugin's editor part"]

    Core --> TwinTech
    Lab --> Core
    Lab --> TwinTech
    Pc --> Core
    MM --> Core
    MM --> Pc
    Conv --> Core
    Conv --> Pc
    TCI --> Core
    TCI --> TwinTech
    Shared -. compiled into .-> Lab
    Shared -. compiled into .-> MM
    Shared -. compiled into .-> Conv
    PCore --> Core
    PCore --> TwinTech
    PEditor --> Lab
    PEditor --> Core
    PEditor --> TwinTech
    PEditor --> PCore
```

The direction matters:

- **TwinTech knows nothing of TT Lab.** It is the file-format layer and can be used on its own (the Command Interface does).
- **The core never references TT Lab** and no UI library. Anything the core needs from the editor goes through the hosting interfaces
  below.
- **TT Lab.Pc, the ModManager and the converter run without the editor.** They use the core alone, so whatever they need (projects,
  builds, mods) must live in the core.
- `InternalsVisibleTo`: the core exposes its internals to TT Lab, the ModManager, the converter, `TT Lab.Pc`, the Command Interface and
  their test projects; TT Lab to `TT Lab.Tests`. Most of the code is `internal` because of this.

## The core/UI boundary

`TT Lab.Core` is what TT Lab shares with programs that have no editor. Two rules keep it that way:

1. **No UI framework.** [`CoreBoundary`](../../TT%20Lab.Core/Plugins/CoreBoundary.cs) lists the assembly prefixes the core may not
   reference: Avalonia, ReactiveUI, Caliburn, Splat, Dock, AvaloniaEdit, TextMateSharp, Silk.NET, Veldrid, SoundFlow, DiscordRPC,
   ProDataGrid, Xaml.Behaviors, Classic.Avalonia, `Microsoft.Extensions.Hosting`, and TT Lab itself.
   [`CoreBoundaryTests`](../../TT%20Lab.Core.Tests/Architecture/CoreBoundaryTests.cs) fails when the core, or anything it references,
   directly or through a package, is on that list. A plugin's core part is held to the same list, since the ModManager loads it.
2. **The core embeds only what its own code reads.** The test pins the core's manifest resources (boat guy's picture, the engine's pins
   and requirements lock, the PCSX2 and Xbox cutscene patches, the PAL level select patch). The shaders, icons and pictures are TT Lab's.

What this means when you write code:

- Asset data, projects, builds, importers, link rules, read rules and the blueprints' model go in the core. Their editors, viewport
  objects, menus and dialogues go in TT Lab.
- Core data classes carry editor **attributes** (`[Editable]`, `[EditorParam]`, `[ReadWhen]`, ...) from
  [`TT Lab.Core/Attributes/`](../../TT%20Lab.Core/Attributes/), which are plain data. What an attribute does to an editor is TT Lab's
  (`EditorAttributeAppliers`, `EditorDescRegistry`). See [../editor/documents-and-property-graph.md](../editor/documents-and-property-graph.md).
- What a viewport shows of a core data type is a **viewport object provider** in TT Lab
  ([`Rendering/Providers/`](../../TT%20Lab/Rendering/Providers/), `ViewportObjectProvider<TModel>`), never a method of the data. See
  [../rendering/viewport-editing.md](../rendering/viewport-editing.md).
- The core's data says which editor it wants **by key** (`EditorKeys`), not by type, because the editor's types aren't visible to it.

### The public surface is the plugin API

Every `public` type and member of TwinTech, the core and TT Lab is part of the plugin API. The core's and TT Lab's XML documentation
is compiled with CS1591 (a missing comment on a public member) as an error, and `PublicSurfaceTests` ([`TT Lab.Tests/Architecture/`](../../TT%20Lab.Tests/Architecture/))
keeps a snapshot of every public type and member in `PublicSurface/<assembly>.PublicSurface.txt` (`UPDATE_SNAPSHOTS=1` rewrites them).
So:

- Make new types and members `internal` unless plugins are meant to use them.
- A `[Reactive]` or `[ReactiveCommand]` field of ReactiveUI's source generators in a public type makes a public member. In public view
  models write internal properties by hand (`RaiseAndSetIfChanged`) instead.
- Changing the public surface changes the plugin API; see [../core/plugins.md](../core/plugins.md) and
  [Plugins/API.md](../../Plugins/API.md).

## How TT Lab wires the core in

The core reaches the program hosting it through three seams in [`TT Lab.Core/Hosting/`](../../TT%20Lab.Core/Hosting/), each with a
default that runs without any UI:

| Seam | What the core asks of it | Default without a host | TT Lab's implementation |
|---|---|---|---|
| `MainThread.Current` ([`IMainThread`](../../TT%20Lab.Core/Hosting/IMainThread.cs)) | Run work on the UI thread (`Invoke`, waiting) or later (`Post`, optionally at background priority). The project tree's sync, assets made for Blender's models. | `InlineMainThread`: runs everything where it's asked. | [`AvaloniaMainThread`](../../TT%20Lab/Services/Hosting/AvaloniaMainThread.cs): `Invoke` hands work to the dispatcher from other threads while an application runs; `Post` always goes to the dispatcher. |
| `EditorHost.Current` ([`IEditorHost`](../../TT%20Lab.Core/Hosting/IEditorHost.cs)) | The open editors: close the ones showing assets about to be deleted, moved or reverted; take a change as an edit of their own (`TryEdit`, `TryAddDependency`); which loaded assets they show (for the build cache); which links their histories keep. | `null`: no editors. | [`EditorsHost`](../../TT%20Lab/Services/Hosting/EditorsHost.cs), which looks `EditorsViewModel` up in the service locator on every call. |
| `IProjectHost` ([`IProjectHost.cs`](../../TT%20Lab.Core/Hosting/IProjectHost.cs)), given to `ProjectManager` | Questions while opening a project: migrate it, where the game's files are, missing mods, plugin consent, legacy mode; progress sessions; errors. | `HeadlessProjectHost`: asks nobody. | [`AvaloniaProjectHost`](../../TT%20Lab/Services/Hosting/AvaloniaProjectHost.cs): shows TT Lab's dialogues on the UI thread. |

[`CoreWiring.Connect`](../../TT%20Lab/Services/Hosting/CoreWiring.cs) sets the main thread and the editor host, and the dialogues that
moving and duplicating assets ask with, once per process: it is the first thing `App.OnFrameworkInitializationCompleted` does, and the
tests' application and `TestProject` call it too. Connecting again does nothing, so a test that replaced a hook keeps its own.

The ModManager and the converter set `MainThread.Current` to their own (`ModManagerMainThread`, `ConverterMainThread`) and have no
editor host.

### The project and its manager

There is one open project per process. [`ProjectManager`](../../TT%20Lab.Core/Project/ProjectManager.cs) (core) creates, opens, builds
and closes it. Code bound for the core reaches the open project through
[`ProjectContext.Current`](../../TT%20Lab.Core/Project/ProjectContext.cs), which the manager's `OpenedProject` setter sets
(`AssetManager.Get()` is the current project's asset manager). The UI takes the manager from the service locator; it is the same
object.

The manager tells what changes through events: `StateChanged` (raised with the name of `OpenedProject`, `IsCreatingProject`,
`WorkableProject` or `ProjectOpened`, on the thread changing it), `ProjectCreated`, `ProjectReady`, `ProjectClosing` and
`AssetFilesChanged`. TT Lab follows them through [`ProjectManagerBridge`](../../TT%20Lab/ViewModels/ProjectManagerBridge.cs), a DI
singleton `App` resolves right after the services are built (before anything can open a project). It republishes the state as
Caliburn `ProjectManagerMessage`s on the UI thread (the panels handle those), puts a created project into the recent projects, and
starts and stops the prefab pictures with the project.

## Dependency injection and the service locator

TT Lab uses Microsoft's DI container bridged to Splat, ReactiveUI's service locator. It is set up in
[`App.axaml.cs`](../../TT%20Lab/App.axaml.cs) and [`DependencyInjection.cs`](../../TT%20Lab/DependencyInjection.cs):

1. `Host.CreateDefaultBuilder().ConfigureServices(...)` calls `UseMicrosoftDependencyResolver()`, so Splat's `Locator.Current` resolves
   from the container, then initializes Splat and ReactiveUI and sets `RxApp.MainThreadScheduler` to `AvaloniaScheduler.Instance`.
2. The Dock serializer and `DockFactory` are registered (deserialized layouts resolve their panels from the container, so they come
   back as the same singletons).
3. `PluginHost.Start(services)` loads the plugins first: their panels must be in the container, and their views and services go into it.
4. `AddLabServices()` registers the services: `IWindowManager` and `IEventAggregator` (Caliburn), `IProjectHost`, `ProjectManager`,
   `ProjectManagerBridge`, the active chunk and audio services, `Pcsx2Service`, `ProjectTreeController`, the Discord presence, the
   Blender link server, `PrefabPictures` (all singletons) and `IDataValidatorService` (transient).
5. `RegisterAllViewsAndViewModels(typeof(App).Assembly)` registers views and view models:
   - Every non-abstract class whose name ends in `ViewModel` is registered as **transient**, except `ShellViewModel` (the singleton
     `ILabManager`), the registered dock panels (`DockPanels`, singletons) and the types in `DependencyInjection.SingletonViewModels`
     (`EditorsViewModel`). A type registered already (a plugin's panel) stays as it is.
   - Views are registered with `RegisterViewsForViewModels`, as `IViewFor<TViewModel>` only.

Views are found for view models by [`Util/ViewLocator`](../../TT%20Lab/Util/ViewLocator.cs), the application's data template
(`App.axaml`). It looks up the view model's class and then its base classes itself, because several views serve classes deriving from
their view model (the Scenes and Resources panels, editors' roots, lists). It is also an `IRecyclingDataTemplate`: see
[../editor/inspector.md#virtualization-and-recycling](../editor/inspector.md#virtualization-and-recycling).

**Service-locator access** (`Locator.Current.GetService<ProjectManager>()`) is common in TT Lab, especially in older code and where an
object isn't made by the container (rows of the project tree, editor descs, commands). New view models can take services in their
constructor when the container makes them.

## Where each kind of code lives

| You're looking for... | It's in |
|---|---|
| A game file format, an item's bytes | [`TwinTech/TwinsanityInterchange/`](../../TwinTech/TwinsanityInterchange/) ([../twintech/README.md](../twintech/README.md)) |
| The AgentLab compiler, decompiler, completion | [`TwinTech/AgentLab/`](../../TwinTech/AgentLab/) ([../twintech/agentlab-compiler.md](../twintech/agentlab-compiler.md)) |
| An asset type and its data | `TT Lab.Core/Assets/<Category>/` and `TT Lab.Core/AssetData/<Category>/` ([../core/assets.md](../core/assets.md)) |
| Turning game items into assets when a project is made | [`TT Lab.Core/AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/) |
| Projects, building, the build cache, prefabs | [`TT Lab.Core/Project/`](../../TT%20Lab.Core/Project/) ([../core/projects.md](../core/projects.md), [../core/building.md](../core/building.md)) |
| Editor attributes data carries | [`TT Lab.Core/Attributes/`](../../TT%20Lab.Core/Attributes/) |
| Link rules, read rules | [`TT Lab.Core/Assets/LinkRules.cs`](../../TT%20Lab.Core/Assets/LinkRules.cs), [`TT Lab.Core/Attributes/ReadRule.cs`](../../TT%20Lab.Core/Attributes/ReadRule.cs) |
| The blueprints' graph, edits and layout | [`TT Lab.Core/Blueprints/`](../../TT%20Lab.Core/Blueprints/) ([../editor/blueprints.md](../editor/blueprints.md)) |
| PCSX2, Blender's model files, the engine tools | [`TT Lab.Core/Tools/`](../../TT%20Lab.Core/Tools/) |
| The shell, dock panels, tabs | [`TT Lab/ViewModels/`](../../TT%20Lab/ViewModels/), [`TT Lab/Views/`](../../TT%20Lab/Views/) ([../editor/shell-and-docking.md](../editor/shell-and-docking.md)) |
| Menus and context menus | [`TT Lab/Commands/`](../../TT%20Lab/Commands/) ([../editor/commands-and-menus.md](../editor/commands-and-menus.md)) |
| The document, property graph, inspector editors | [`TT Lab/ViewModels/Editors/`](../../TT%20Lab/ViewModels/Editors/), [`TT Lab/Views/Editors/`](../../TT%20Lab/Views/Editors/) ([../editor/documents-and-property-graph.md](../editor/documents-and-property-graph.md)) |
| Custom controls (lists, timelines, curve graphs, dialogues) | [`TT Lab/Controls/`](../../TT%20Lab/Controls/) |
| The project tree's rows and creation entries | [`TT Lab/ViewModels/ResourceTree/`](../../TT%20Lab/ViewModels/ResourceTree/) ([../editor/project-tree.md](../editor/project-tree.md)) |
| The code editor's completion, hover hints, navigation | [`TT Lab/AgentLab/`](../../TT%20Lab/AgentLab/) |
| The renderer, viewports, viewport objects | [`TT Lab/Rendering/`](../../TT%20Lab/Rendering/) ([../rendering/README.md](../rendering/README.md)) |
| The Blender link, Discord presence (editor side) | [`TT Lab/Tools/`](../../TT%20Lab/Tools/) |
| Plugins (editor side) | [`TT Lab/Plugins/`](../../TT%20Lab/Plugins/) ([../core/plugins.md](../core/plugins.md)) |
| The core's hosting seams, TT Lab's implementations | [`TT Lab.Core/Hosting/`](../../TT%20Lab.Core/Hosting/), [`TT Lab/Services/Hosting/`](../../TT%20Lab/Services/Hosting/) |
| Editor-only settings | [`TT Lab/UiPreferences.cs`](../../TT%20Lab/UiPreferences.cs) (keys in the core's `Preferences` store, [../core/preferences-and-logging.md](../core/preferences-and-logging.md)) |
| GLSL shaders, icons | [`TT Lab/Media/`](../../TT%20Lab/Media/) |

## A request's path through the layers

Opening an asset from the project tree, changing a value in its editor and saving it touches every layer of the editor:

```mermaid
sequenceDiagram
    actor User
    participant Tree as ProjectTreeView / row
    participant Shell as ShellViewModel (ILabManager)
    participant Editors as EditorsViewModel / EditorsViewerViewModel
    participant Tab as ResourceEditorTabViewModel
    participant Doc as DocumentViewModel
    participant Graph as PropertyGraph / PropertyNode
    participant Asset as SerializableAsset (core)

    User->>Tree: double click
    Tree->>Shell: OpenEditor(asset)
    Shell->>Editors: ShowPanel(viewer), OpenEditor(asset)
    Editors->>Tab: new tab (or activate the open one)
    Note over Tab: on the task pool
    Tab->>Asset: GetData() loads the data file
    Tab->>Doc: new DocumentViewModel(asset)
    Doc->>Graph: PropertyGraphBuilder.Build (reflects [Editable] properties, follows links)
    Note over Doc: UI thread, as the inspector is shown
    Doc->>Doc: EditorDescRegistry.GetDesc(node).Construct()
    User->>Doc: types a value in a field
    Doc->>Graph: PropertyNode.SetValue(value)
    Graph-->>Doc: Changed(PropertyChange): History.Record, IsDirty, asset noted as changed
    User->>Tab: Ctrl+S
    Tab->>Doc: Save()
    Doc->>Asset: Save() of the document's asset and every changed linked asset
    Doc->>Doc: History.MarkSaved(), Saved event
```

Step by step:

1. **The row** ([`ResourceTreeElementViewModel.CreateEditor`](../../TT%20Lab/ViewModels/ResourceTree/ResourceTreeElementViewModel.cs))
   asks the shell, `ILabManager.OpenEditor(asset)`.
2. **The shell** ([`ShellViewModel.OpenEditor`](../../TT%20Lab/ViewModels/ShellViewModel.cs)) opens a chunk's folder as its chunk and
   a level chunk's resource as its chunk (they're edited in its scene), shows the viewer the asset goes to (level chunks go to Scenes,
   everything else to Resources) and asks `EditorsViewModel.OpenEditor`.
3. **The viewer** ([`EditorsViewerViewModel.OpenEditor`](../../TT%20Lab/ViewModels/EditorsViewerViewModel.cs)) activates the tab
   already open for the asset, or adds a new `SceneEditorTabViewModel`/`ResourceEditorTabViewModel` to its own Dock factory.
4. **The tab** ([`TabbedEditorViewModel`](../../TT%20Lab/ViewModels/Composite/TabbedEditorViewModel.cs)) loads on the task pool: it
   makes the viewport (when the asset has one), loads the asset's data, makes the `DocumentViewModel` and initializes the viewport with
   it. A failure is logged and the tab closes.
5. **The document** ([`DocumentViewModel`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs)) builds the asset's property graph
   (`PropertyGraphBuilder.Build`): a node per `[Editable]` property, list element and linked asset. Editors are made from the nodes on
   the UI thread when they're shown.
6. **An edit** goes through the node (`PropertyNode.SetValue`). The graph raises `Changed`; the document records the change in its
   `UndoHistory`, sets `IsDirty` and remembers the asset that owns the node (linked assets are edited in place, in the same document).
7. **Saving** (`TabbedEditorViewModel.SaveTab` → `DocumentViewModel.Save`) saves the document's own asset and every other asset its
   edits touched, then marks the history's save point and raises the static `DocumentViewModel.Saved` event (which Play in PCSX2 uses to
   reload). `SerializableAsset.Save` keeps the data loaded, because the editor goes on using it.
8. **Closing** the tab asks about unsaved changes, reverts what wasn't saved and releases the data nobody else uses. See
   [../editor/shell-and-docking.md#closing](../editor/shell-and-docking.md#closing).

## Rules and pitfalls

- **Never reference a UI library from the core**, or from anything the core references. `CoreBoundaryTests` catches it, also through
  NuGet dependencies.
- **Keep new code `internal`** unless it is meant for plugins; the public surface is snapshot-tested and documented.
- **The core may not assume a UI thread.** It hands UI work to `MainThread.Current`, which runs work inline where no host set
  one (the core's tests, programs without a UI). See [threading.md](threading.md).
- **One project per process.** `ProjectContext` and the current directory are global, so tests that open a project run in one xUnit
  collection (`[Collection(ProjectCollection.Name)]`).
- **Platform-specific code** is gated by `_WINDOWS`/`_LINUX`, which `TT Lab.csproj` sets from the OS doing the build: each platform is
  built on its own OS. See [../getting-started/building-and-running.md](../getting-started/building-and-running.md).
- **Legacy code** (Caliburn.Micro view models, WPF leftovers) still exists in older editors; keep its style when you edit it, but don't
  build on it. See [../editor/avalonia-notes.md#legacy-caliburnmicro-view-models](../editor/avalonia-notes.md#legacy-caliburnmicro-view-models).

## Tests

- `CoreBoundaryTests` (TT Lab.Core.Tests): the core references no UI library and embeds only its own resources.
- `PublicSurfaceTests` (TT Lab.Tests/Architecture): the plugin API's surface snapshots.
- `CoreWiringTests` (TT Lab.Tests): what `CoreWiring` connects reaches TT Lab's UI thread, editors and dialogues.
- `ProjectManagerBridgeTests`, `AvaloniaProjectHostTests` (TT Lab.Tests/Editor): the bridge's messages and the host's dialogues.
- `ViewLocatorTests`: views found through base classes without warnings.

## See also

- [threading.md](threading.md): what runs on which thread.
- [../editor/README.md](../editor/README.md): the editor's pages.
- [../core/README.md](../core/README.md): the core's pages.
- [../twintech/README.md](../twintech/README.md): the formats library.
- [../apps/README.md](../apps/README.md): the ModManager, the converter and the Command Interface.
- [../core/plugins.md](../core/plugins.md), [Plugins/README.md](../../Plugins/README.md): extending TT Lab without changing it.

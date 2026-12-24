# The editor (TT Lab)

`TT Lab/` is the Avalonia desktop application: the window, its docked panels, the editors that open in tabs, the inspector, the
project tree and the 3D viewports. It sits on top of `TT Lab.Core`, which owns the assets, projects and builds (see
[../architecture/overview.md](../architecture/overview.md)). This page is the map of the editor and the index of its pages; start here
when you need to change anything a user sees.

## The pieces

```mermaid
graph TD
    Shell["ShellView / ShellViewModel<br/>window, menus"]
    Dock["DockFactory<br/>shell layout"]
    Panels["Panels<br/>Project Tree, Log, Prefabs,<br/>Chunk Resources, Inspector, History,<br/>Usages, Cutscene Timeline"]
    Viewers["Scenes / Resources<br/>EditorsViewerViewModel"]
    Tabs["Tabs<br/>TabbedEditorViewModel"]
    Doc["DocumentViewModel<br/>property graph, undo history"]
    Insp["Inspector editors<br/>Document*ViewModel, *FieldViewModel"]
    VP["ViewportViewModel<br/>ViewportHost, render thread"]

    Shell --> Dock
    Dock --> Panels
    Dock --> Viewers
    Viewers --> Tabs
    Tabs --> Doc
    Tabs --> VP
    Doc --> Insp
    Panels -. follow the tab last used .-> Doc
```

- **The shell** ([`ShellView`](../../TT%20Lab/Views/ShellView.axaml), [`ShellViewModel`](../../TT%20Lab/ViewModels/ShellViewModel.cs))
  is the main window and its menu bar. Its layout is a Dock layout made in code by
  [`DockFactory`](../../TT%20Lab/ViewModels/DockFactory.cs).
- **Panels** are singleton Dock documents: the Project Tree, Log, Prefabs, Chunk Resources, Inspector, History, Usages and Cutscene
  Timeline,
  and the two editor viewers, **Scenes** (level chunks) and **Resources** (everything else).
- **Tabs** in a viewer are `TabbedEditorViewModel`s, one per open asset. A tab has a **document** (what's edited) and, for assets that
  have one, a **viewport**.
- **The document** ([`DocumentViewModel`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs)) reflects the asset into a property
  graph of nodes, keeps an undo tree of their changes and saves what was edited. Editors in the inspector are view models made from
  the nodes.
- **Viewports** draw the asset with a custom OpenGL renderer on a thread of their own.

## Starting up

1. [`Program.Main`](../../TT%20Lab/Program.cs) starts the session log, runs the plugin self-test when asked (CI), and starts Avalonia
   with OpenGL 4.6, the UI drawn off the UI thread and **popups drawn inside the window** (`OverlayPopups`). After the lifetime ends it
   disposes Avalonia's D-Bus connection on Linux ([avalonia-notes.md](avalonia-notes.md#d-bus-on-shutdown)).
2. [`App.Initialize`](../../TT%20Lab/App.axaml.cs) loads `App.axaml` (the view locator, Nodify's theme, the shared look, Dock's and
   AvaloniaEdit's themes) and applies the shared look (`TtLabLook.Apply`).
3. `App.OnFrameworkInitializationCompleted` connects the core (`CoreWiring.Connect`), builds the DI container (plugins first, then
   TT Lab's services, views and view models), resolves `ProjectManagerBridge`, installs the handlers that log unexpected exceptions,
   makes the `ShellView` with its view model, starts the Discord presence and the Blender link server, and makes the GL anchor context
   on the task pool. A project folder on the command line opens once the window shows.
4. `ShellViewModel`'s constructor loads the preferences and the recent projects, and restores the last layout from `layout.json` next
   to the executable, or makes the default one.

The details of the container and the core's seams are in [../architecture/overview.md](../architecture/overview.md#how-tt-lab-wires-the-core-in).

## Pages

| Page | What it covers |
|---|---|
| [shell-and-docking.md](shell-and-docking.md) | The shell, Dock layouts and factories, panels, tabs, keyboard shortcuts and focus, closing editors and TT Lab |
| [commands-and-menus.md](commands-and-menus.md) | The command registries behind every menu and context menu, how to add a command or a panel |
| [documents-and-property-graph.md](documents-and-property-graph.md) | `DocumentViewModel`, the property graph and its nodes, paths, editor descs, attributes, how to add an editor |
| [inspector.md](inspector.md) | The inspector: composites, lists, virtualization and recycling, captions and hints, read rules, linked fields, links, validation |
| [undo-copy-and-paste.md](undo-copy-and-paste.md) | The undo tree, steps, groups and branches, data steps, copy and paste of values, replacing links |
| [project-tree.md](project-tree.md) | The project tree, its rows, creation entries, import and export, Open Asset, Locate, drag and drop |
| [hot-reload.md](hot-reload.md) | Editors following files another program changed |
| [blueprints.md](blueprints.md) | The behaviour editor: code and blueprint, the blueprint's model in the core and its node-graph canvas |
| [cutscene-editor.md](cutscene-editor.md) | The cutscene editor: its tab, the timeline panel, playback, the preview, queuing |
| [avalonia-notes.md](avalonia-notes.md) | Avalonia, ReactiveUI and Dock pitfalls the code works around |

Elsewhere:

- [../rendering/README.md](../rendering/README.md) and [../rendering/viewport-editing.md](../rendering/viewport-editing.md): viewports,
  the scene, the gizmo, selection, scenery mode.
- [../core/assets.md](../core/assets.md): what an asset and its data are, which the editors edit.
- [../core/prefabs.md](../core/prefabs.md): the prefab library behind the Prefabs panel.
- [../core/preferences-and-logging.md](../core/preferences-and-logging.md): preferences, the Log, Discord presence.
- [../blender-addon/live-link.md](../blender-addon/live-link.md): the Blender link, which edits documents from outside.

## Reading order for new contributors

1. [../architecture/overview.md](../architecture/overview.md) and [../architecture/threading.md](../architecture/threading.md).
2. [documents-and-property-graph.md](documents-and-property-graph.md): almost every editor is built on it.
3. [inspector.md](inspector.md) and [undo-copy-and-paste.md](undo-copy-and-paste.md).
4. [shell-and-docking.md](shell-and-docking.md) and [commands-and-menus.md](commands-and-menus.md).
5. The page of the editor you're working on.

## Conventions in the editor

- **New editors use the document/property-graph system** with ReactiveUI view models and `DocumentBaseView<T>` views. Older editors
  still on Caliburn.Micro keep their style when edited, but nothing new is built on it
  ([avalonia-notes.md](avalonia-notes.md#legacy-caliburnmicro-view-models)).
- **Every `.axaml` has an `x:DataType`** (compiled bindings are on by default), and views of internal classes have
  `x:ClassModifier="internal"`.
- **Menus are registrations**, never edits of the shell's XAML ([commands-and-menus.md](commands-and-menus.md)).
- **Every change of a document goes through its nodes**, so it's undoable, followed by every editor showing it and saved
  ([documents-and-property-graph.md](documents-and-property-graph.md)).
- **Dialogues that tests must answer are hooks**: `Func<..., Task<...>>` properties that tests replace, static ones (`ValuesPaste.Ask`,
  `LinkReplacement.Ask`, `ImportExportCommands.AskForFileToRead`, `CutsceneDialogues.Ask`) and the editors' own
  `EditorsViewModel.AskAboutUnsavedChanges`.

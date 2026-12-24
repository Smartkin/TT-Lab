# Shell and docking

This page covers TT Lab's main window and its docked panels: how the layout is made and saved, the two Dock factories, the panels and
how they follow the editor in use, the editor tabs, keyboard shortcuts and focus, and what happens when an editor, the project or
TT Lab closes. Read it when you add a panel, change what a panel follows, or touch tab and closing behaviour.

TT Lab uses [Dock.Avalonia](https://github.com/wieslawsoltes/Dock) with its ReactiveUI model. Layouts are built in code, never in
XAML.

## Where in the code

| File | What it does |
|---|---|
| [`Views/ShellView.axaml`](../../TT%20Lab/Views/ShellView.axaml), [`.axaml.cs`](../../TT%20Lab/Views/ShellView.axaml.cs) | The main window: menu bar, the `DockControl`, closing |
| [`ViewModels/ShellViewModel.cs`](../../TT%20Lab/ViewModels/ShellViewModel.cs) | The shell's view model (`ILabManager`, Caliburn `Screen`): opening editors and projects, layouts, recent projects and closed editors |
| [`ViewModels/DockFactoryBase.cs`](../../TT%20Lab/ViewModels/DockFactoryBase.cs) | What both factories share: empty capability objects on every dockable |
| [`ViewModels/DockFactory.cs`](../../TT%20Lab/ViewModels/DockFactory.cs) | The shell's layout: the default layout, showing and revealing panels, layout serialization and validation |
| [`ViewModels/Panels/DockPanels.cs`](../../TT%20Lab/ViewModels/Panels/DockPanels.cs) | The registry of panels (`DockPanels.Register`, `DockPanelInfo`, `DockArea`) |
| [`Commands/PanelCommands.cs`](../../TT%20Lab/Commands/PanelCommands.cs) | TT Lab's own panel registrations |
| [`ViewModels/EditorsViewerViewModel.cs`](../../TT%20Lab/ViewModels/EditorsViewerViewModel.cs) | A panel holding editor tabs: Scenes ([`ScenesEditorsViewModel`](../../TT%20Lab/ViewModels/ScenesEditorsViewModel.cs)) and Resources ([`ResourcesEditorsViewModel`](../../TT%20Lab/ViewModels/ResourcesEditorsViewModel.cs)) |
| [`ViewModels/EditorTabsFactory.cs`](../../TT%20Lab/ViewModels/EditorTabsFactory.cs) | Each viewer's own Dock factory and layout of tabs |
| [`ViewModels/EditorsViewModel.cs`](../../TT%20Lab/ViewModels/EditorsViewModel.cs) | Both viewers together: opening, saving and closing editors, recently closed editors, hot reload |
| [`ViewModels/Composite/TabbedEditorViewModel.cs`](../../TT%20Lab/ViewModels/Composite/TabbedEditorViewModel.cs) | A tab: loading its document and viewport, saving, closing, reverting |
| [`ViewModels/ChunkResourcesViewModel.cs`](../../TT%20Lab/ViewModels/ChunkResourcesViewModel.cs), [`ChunkInspectorViewModel.cs`](../../TT%20Lab/ViewModels/ChunkInspectorViewModel.cs), [`HistoryViewModel.cs`](../../TT%20Lab/ViewModels/HistoryViewModel.cs), [`CutsceneTimelineViewModel.cs`](../../TT%20Lab/ViewModels/CutsceneTimelineViewModel.cs) | Panels that show parts of the editor last used |
| [`Views/EditorsViewerView.axaml.cs`](../../TT%20Lab/Views/EditorsViewerView.axaml.cs) | A viewer's view: shortcuts for the active tab, the focus after closing a tab |
| [`Controls/FocusKeeper.cs`](../../TT%20Lab/Controls/FocusKeeper.cs) | Keeps the keyboard focus in a view whose shortcuts need it |

## The shell's layout

`DockFactory.CreateLayout` makes the default layout: a horizontal split of the documents area and the side pane, the documents area
split vertically into the documents pane and the log's pane.

```mermaid
graph TD
    Root["Root (RootDock)"] --> Main["MainLayout (horizontal)"]
    Main --> Area["DocumentsAreaPane (vertical)"]
    Main --> Side["ProjectTreePane, 0.2<br/>Project Tree | Chunk Resources | Inspector | History"]
    Area --> Docs["DocumentsPane<br/>Scenes | Resources"]
    Area --> Bottom["LogPane, 0.15<br/>Log | Prefabs"]
    Area -. "made when first shown" .-> TL["CutsceneTimelinePane, 0.35 of the documents<br/>Cutscene Timeline"]
```

The panels are the panel view models themselves (singleton Dock `Document`s). The default layout has eight of them: Scenes, Resources,
Log, Prefabs, Project Tree, Chunk Resources, Inspector and History. The Cutscene Timeline is not in it: opening a cutscene shows it in
a pane of its own under the documents.

### Showing panels

- `DockFactory.ShowPanel(panel)` puts a panel into the layout if it isn't there (into the dock it came from, else its default area's
  pane, else a recreated pane of that area, else the documents' pane), makes it active and focuses it. `ShowPanel(id)` does it for a
  registered panel's ID.
- `DockFactory.RevealPanel(panel)` brings a panel's tab to the front **without taking the focus** (and shows it when it's closed).
  Inspecting something reveals the Inspector this way.
- Closing a panel hides it (`HideDockable`): it stays a singleton, its state survives, and the emptied pane collapses. A panel closed
  inside a floating window is moved to the main layout's hidden dockables, so it can be shown again after the window is gone.
- Closing a floating window (`CloseWindow`) hides its panels and closes its other dockables.

### Saving and loading layouts

- The layout is saved to `layout.json` next to the executable when the window closes (`ShellViewModel.SaveLayoutOnExit`, called from
  `ShellView.OnClosing` while the floating windows still exist) and restored at startup.
- Window > Save Layout..., Load Layout... and Reset Layout save, load and reset it by hand.
- Layouts are written with Dock's Newtonsoft serializer, which resolves panels through the DI container, so a loaded layout gets the
  same singletons back. **Only `[DataMember]` properties of dockables are serialized**, which keeps view model state out of layout files.
- `DockFactory.ValidateLayout` runs before deserializing: a layout whose root isn't an object of Dock's model is refused (before Load
  Layout closes the floating windows), and every object that isn't of Dock's model or a registered panel's type is taken out with the
  `$ref`s to it, with a warning naming it. That's how a layout saved with a plugin's panel still loads once the plugin is gone. Layouts
  are deserialized with type name handling, so this check is also what keeps a layout file from making arbitrary types.

## Two factories, never shared

There are two kinds of Dock factory:

- **`DockFactory`**, the shell's, owns the panels.
- **`EditorTabsFactory`**, one per editor viewer (Scenes and Resources), owns that viewer's own layout of tabs (a root with one
  `DocumentDock`, `EditorsDock`).

**Never share a factory between the shell and the editor docks.** Dock allows dragging between every `DockControl` that shares a
factory, so a shared one would let a tab be dragged into the shell's panes or a panel into a viewer.

Both derive from `DockFactoryBase`, whose `InitDockable` (which Dock runs on everything it lays out, adds or moves) gives every dockable
empty `DockCapabilityOverrides` and every dock an empty `DockCapabilityPolicy`. Dock's tab templates bind through both and log a
binding error for every tab while they're null; empty objects change nothing, their null values inherit.

The shell window gets its view model before its XAML loads (`ShellView(ILabManager)`), because the `DockControl`'s theme binds to its
`Layout` as soon as it's styled.

## Panels

A panel is a Dock `Document` registered with [`DockPanels.Register<TPanel>(DockPanelInfo)`](../../TT%20Lab/ViewModels/Panels/DockPanels.cs):

```csharp
DockPanels.Register<HistoryViewModel>(new DockPanelInfo("History", "History", DockArea.Side) { Order = 170 });
```

A registered panel:

- is a DI singleton (`DependencyInjection.AddViewModels` registers TT Lab's found by its scan and other assemblies' after it);
- gets a Window menu entry in the `Panels` group, ordered by `Order` (default 1000), which shows it;
- docks in its `DefaultArea` the first time it's shown: `Documents` (with Scenes and Resources), `Bottom` (the Log's pane) or `Side`
  (the Project Tree's pane);
- is allowed in saved layouts (`ValidateLayout`).

TT Lab's registrations are in [`PanelCommands`](../../TT%20Lab/Commands/PanelCommands.cs). A plugin's panel ID starts with its plugin
ID and a `/`, and can't take another's ID. The panel's own `Id` must be the same as its info's. See
[commands-and-menus.md#adding-a-panel](commands-and-menus.md#adding-a-panel).

### Panels that follow the editor in use

Several panels show part of the editor last worked in, not of the panel itself:

| Panel | Follows |
|---|---|
| **Chunk Resources** (`ChunkResourcesViewModel`) | The document of the Scenes panel's active tab. It keeps each chunk's view while the tab is open. |
| **Inspector** (`ChunkInspectorViewModel`) | The inspector of the Scenes panel's active tab, or of the Resources panel's active cutscene tab, whichever of the two panels was used last. Picking something new to inspect brings it to the front; switching scenes only shows what that scene inspects. |
| **History** (`HistoryViewModel`) | The undo tree of the editor last used, scenes or resources. |
| **Cutscene Timeline** (`CutsceneTimelineViewModel`) | The timeline of the Resources panel's active tab when it's a cutscene's (empty otherwise). |

"Used last" is `EditorsViewerViewModel.LastUsed`, a counter shared by both viewers that goes up on their `Used` event. A viewer is used
when one of its tabs is activated or focused, when the shell's tab switches to the viewer (`DockFactory` hears its own
`ActiveDockableChanged`/`FocusedDockableChanged` and calls `NoteUsed`), and on any click or focus inside the viewer's view
(`EditorsViewerView`), which also covers floating windows Dock says nothing about. The helpers:

- `EditorsViewerViewModel.FollowLastUsed(scenes, resources)`: an observable of the viewer used last.
- `EditorsViewerViewModel.CurrentEditor(scenes, resources)`: the active editor of the viewer used last, else of the other. The
  project tree's Locate, the History panel and the Discord presence go by it.
- `ChunkResourcesViewModel.FollowActiveTab(viewer)` / `FollowActiveEditor(viewer)`: the viewer's active tab (or its document) once
  loaded, told again when it loads another document (a hot reload). See
  [../architecture/threading.md](../architecture/threading.md#observeon-does-not-keep-the-order-of-changes-from-several-threads) for
  why it reads the tab again after `ObserveOn`.

Scene tabs show only their viewport; the chunk's resources and the inspector are in their own panels. The Inspector panel keeps each
document's inspector view and scroll position while its tab is open (`ChunkInspectorView`), because building a big inspector again on
every switch is slow.

### Chunk Resources

The Chunk Resources panel shows a chunk's `ChunkResources` like the project tree
([`ChunkResourcesTreeViewModel`](../../TT%20Lab/ViewModels/Editors/ChunkResourcesTreeViewModel.cs),
[`Views/Editors/ChunkResourcesTreeView`](../../TT%20Lab/Views/Editors/ChunkResourcesTreeView.axaml)): a folder for each kind of asset
(a level chunk always has the kinds of instances its scene makes, empty or not), the layouts of the kinds that have them, and the
resources in the chunk's order.

- Picking a row inspects it (the viewport selects it); what's inspected elsewhere gets its row picked and brought into view.
- A double click or Enter frames the resource in the scene, F2 renames it (its `Alias`, through the document), Delete takes an instance
  of a layout out.
- Right clicking a folder makes a resource of that kind only (`ViewportViewModel.CreateResource`, see
  [project-tree.md#creation-entries](project-tree.md#creation-entries)), in the folder's layout or the layout the chunk keeps most of the
  kind in. New resources go to the scene's cursor, or in front of the camera without one.

## Editor viewers and tabs

`EditorsViewerViewModel` is the abstract panel; `ScenesEditorsViewModel` (ID `ScenesPane`) makes `SceneEditorTabViewModel`s and
`ResourcesEditorsViewModel` (ID `ResourcesPane`) makes `ResourceEditorTabViewModel`s. `EditorsViewModel.GetViewerFor(asset)` sends
level chunks to Scenes and everything else to Resources. `OpenEditor` activates the tab already open for the asset (by URI) or adds a
new one.

A tab ([`TabbedEditorViewModel`](../../TT%20Lab/ViewModels/Composite/TabbedEditorViewModel.cs)):

- is titled `"<name> (Loading)"` until loaded, then `"<name>"`, with a `*` while its document is dirty;
- loads on the task pool (`StartLoading`): makes the `ViewportViewModel` when `asset.SupportsViewport`, loads the asset's data, makes
  the `DocumentViewModel` (taking over a document of no tab the Blender link made, `LinkedDocuments.HandOver`), initializes it and the
  viewport, and for a cutscene makes its `CutsceneEditorViewModel` on the UI thread. A failure is logged and the tab closes itself;
- exposes `PlainDocument`/`PlainViewport` for its view to lay out side by side, both null for a cutscene, whose editor lays them out
  itself ([cutscene-editor.md](cutscene-editor.md));
- can be made again in place by hot reload (`Unload`, `LoadAgain`, `KeptState`), see [hot-reload.md](hot-reload.md);
- reports what it shows: `GetReferencedAssets()` (its asset and everything its property graph read) and `Shows(assets)` (that, or what
  its viewport drew).

## Keyboard shortcuts and focus

The editor shortcuts are `KeyBinding`s:

| Where | Bindings |
|---|---|
| Scene tab views (`SceneEditorTabView`) | Ctrl+S, Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z, Ctrl+W |
| Resource tab views (`ResourceEditorTabView`) | Ctrl+S, Ctrl+W (the undo keys bubble up to the viewer's) |
| A viewer (`EditorsViewerView`), for when the focus is on its tab strip | Ctrl+S, Ctrl+W, Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z, on the active tab |
| Chunk Resources, Inspector, Cutscene Timeline | Ctrl+S and the undo keys, for the document they show (the Inspector also Alt+Left/Right) |
| History | The undo keys |

The shell's menu commands have their own hot keys through Avalonia's `HotKeyManager` (Ctrl+O, Ctrl+Shift+O, Ctrl+Shift+S,
Alt+Shift+L...), see [commands-and-menus.md](commands-and-menus.md).

Rules that keep them working:

- **Tab views are `Focusable`**, so a click anywhere in an editor moves the focus into it and its bindings see the keys.
- **Avalonia drops the focus altogether when the focused element leaves the visual tree** (the X of a list's element takes its own row
  away). [`FocusKeeper.KeepFocusIn(view)`](../../TT%20Lab/Controls/FocusKeeper.cs) makes the tab views and the chunk's panels take the
  focus back once a click or key inside them leaves nothing focused. It works because the input's route was made before anything got
  removed, so the event still reaches the view.
- **Closing a tab moves the focus into the editor shown next** (`EditorsViewerView.OnEditorClosed`), otherwise the next Ctrl+W has
  nowhere to go.
- **Ctrl+W goes through `TabbedEditorViewModel.RequestClose`**, the same path as the tab's close button (`Factory.CloseDockable`), so
  unsaved changes are asked about.
- **The bindings fire before AvaloniaEdit sees the key.** The code editor has no undo of its own; the document's history undoes typing
  ([undo-copy-and-paste.md#the-code-editor](undo-copy-and-paste.md#the-code-editor)).
- **Viewport one-key tools** (Q, T, R, E, L, F) ignore keys pressed with Alt, so Alt+Shift+L (Locate) doesn't flip the transform space.

## Closing

### An editor

```mermaid
flowchart TD
    A["Tab's close button or Ctrl+W"] --> B["EditorTabsFactory.CloseDockable (async)"]
    B --> C["TabbedEditorViewModel.CloseTab"]
    C --> D{"Document.CanCloseDocument"}
    D -- "not dirty" --> F["Cleanup"]
    D -- "dirty: UnsavedChangesDialogue" --> E{"answer"}
    E -- "Save" --> S["SaveTab"] --> F
    E -- "Discard" --> R["RevertToSaved"] --> F
    E -- "Cancel" --> X["tab stays"]
    F --> G["base.CloseDockable, ForgetDockControlReferences"]
    G --> H["EditorClosed: recently closed list, ReleaseUnusedAssetData"]
```

- **Nothing to save** leaves the asset's data alone: other editors may use it, and it's let go of once none does.
- **Discarding** (`RevertToSaved`) reads the asset's metadata back as saved (`ReadSaved`, with its overrides' values merged in), then
  drops the data: disposed when no other open editor (or a Blender-linked document) uses the asset, else only detached
  (`UnloadData`), because a chunk's view of a behaviour, model, picture or sound shares the asset's data object, and disposing it emptied
  what the chunk showed. Then the chunks' views are told (`DocumentViewModel.TellChanged`).
- **Cleanup** disposes the cutscene editor, closes the viewport and the document, and for a chunk forgets the instances (and the chunk's
  own resources) made for it that it no longer lists, which never got files (`AssetDeletion.ForgetUnsaved`).
- **After closing**, the factory evicts the tab from every `DockControl`'s control recycling cache and from Dock's private activation
  history (`_activationOrder`, reached by reflection; **recheck it after updating Dock**), otherwise closed editors leak. It then posts a
  collection at background priority.
- `EditorsViewModel` adds the tab to the **recently closed** list (10 at most; Window > Reopen Closed Editor, Ctrl+Shift+T, and
  Window > Recently Closed Editors reopen them) and
  releases the data of every asset no open editor references (`ReleaseUnusedAssetData`, which calls `UnloadData()` to detach without
  disposing, because renderers may still hold the data, then `RemoveOrphanedInternalAssets`).

Closing a floating window that holds editors docks them back into the viewer instead (`EditorTabsFactory.CloseWindow`): the window is
already gone, so an unsaved-changes prompt couldn't be cancelled.

### Every editor, the project, TT Lab

Closing TT Lab (`ShellView.OnClosing`, the close cancelled until it's answered), closing the project and closing every editor
(`EditorsViewModel.CloseAllEditors`, also when opening another project) ask **once** about every editor with unsaved changes
(`SaveOrDiscardUnsavedChanges`, the editors' names in the `UnsavedChangesDialogue`):

- **Save** saves them all; a save that throws stops everything and keeps it open.
- **Discard** goes on; closing every editor then reverts them (`CloseAllTabs(discardChanges: true)`).
- **Cancel** keeps everything open.

Before asking, it waits for what an earlier save is still followed by in the rest of the project (a default particle system's rename
spreading to other chunks, `ParticleSystemLinks.WhenFollowed`).

## Rules and pitfalls

- **Never share a Dock factory** between the shell and the editor viewers.
- **Keep view model state out of layouts**: only `[DataMember]` properties of dockables are serialized.
- **A binding path through a value that can be null uses `?.`** (`Document?.InspectorCrumbs`). Avalonia logs a null in the middle of a
  path whatever its `FallbackValue`, so the Inspector's and History's headers would log errors while no editor is open.
- **Dock's activation history is reached by reflection** (`EditorTabsFactory`); a `Debug.Assert` in its static constructor fires when
  the field is gone. Recheck after updating Dock.
- **Dock keeps reporting a closed editor as the focused one**; `EditorsViewerViewModel.UpdateActiveEditor` only takes an active editor
  that is still among its tabs.

## Tests

- `DockLayoutTests`: shows the shell's layout, brings every panel to the front and fails on any binding warning (`Support/BindingErrors`),
  counting what a view logged before it was in the window.
- `ChunkPanelsTests`, `CutscenePanelsTests`: the panels following the scene and cutscene tabs, their shortcuts.
- `EditorSavingTests`, `RevertToSavedTests`: saving and discarding.
- `Support/TestShell`: the shell with TT Lab's panels as the app has them (its window is made when asked and never shown: closing it
  would save the preferences and the layout next to the executable).

## See also

- [commands-and-menus.md](commands-and-menus.md): the menus and the Window menu's panel entries.
- [documents-and-property-graph.md](documents-and-property-graph.md): what a tab's document is.
- [undo-copy-and-paste.md](undo-copy-and-paste.md): the History panel's tree.
- [inspector.md](inspector.md#the-inspector-panel-and-its-trail): the Inspector panel's navigation.
- [avalonia-notes.md](avalonia-notes.md): focus, popups and D-Bus pitfalls.

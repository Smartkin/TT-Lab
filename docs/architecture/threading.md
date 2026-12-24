# Threading

TT Lab does a lot of work off the UI thread: tabs load on the task pool, every viewport has a render thread of its own, builds and
project creation run chunks in parallel, scripts are parsed in the background. This page collects the rules about what runs where, how
work moves between threads, and the current directory rule. Read it before you write code that touches assets, documents or viewports
from anything but a UI event handler.

## The threads

| Thread | What runs on it | Notes |
|---|---|---|
| **UI thread** (Avalonia's dispatcher, `Dispatcher.UIThread`) | Views and view models, the property graph and its editors, the undo history, the project tree's rows, menus and commands, hot reload, the Blender link's answers (`BlenderLinkAssets`). | Everything a document does. The core reaches it through `MainThread.Current`. |
| **Task pool** (`RxSchedulers.TaskpoolScheduler`, `Task.Run`) | Loading a tab (reading the asset's data, building the document and its property graph), parsing and checking scripts, warming AgentLab's definitions, Open Asset's search, the project tree watcher's throttles, decoding textures for the texture editor, reading files that might fail. | Results come back to the UI thread through `ObserveOn(RxSchedulers.MainThreadScheduler)` or `Dispatcher.UIThread.Post`. |
| **A render thread per viewport** (`ViewportHost`'s "Viewport Render Thread", "Offscreen Render Thread" for prefab pictures) | All GL work for that viewport: the scene graph's structure, buffers, textures, passes, frames. | See [../rendering/README.md](../rendering/README.md). |
| **The GL anchor thread** (`ViewportHost.MakeGlAnchor`, started by `App`) | Keeps a hidden context current for the whole run. | Some drivers (NVIDIA's EGL on Wayland) refuse new contexts once no thread has one current. |
| **Avalonia's own render thread** | The compositor's frames of the windows. | TT Lab sets `ShouldRenderOnUIThread = false` (`Program.cs`). See [../editor/avalonia-notes.md](../editor/avalonia-notes.md#the-compositors-frames). |
| **Build and creation workers** | Chunks built in parallel (`WriteChunks`), assets imported and written in parallel when a project is created (`CreationWriter`), the memory gate's watchdog. | See [../core/building.md](../core/building.md) and [../core/projects.md](../core/projects.md). |
| **File system watcher threads** | `ProjectTreeWatcher`'s events, throttled on the task pool, then posted to the UI thread. | See [../editor/hot-reload.md](../editor/hot-reload.md). |

```mermaid
flowchart LR
    UI["UI thread<br/>documents, graph, editors, history"]
    Pool["Task pool<br/>tab loading, parsing, searches"]
    Render["Render thread<br/>(one per viewport)"]
    Build["Build / creation workers"]
    Watch["File watcher"]

    Pool -- "ObserveOn(MainThreadScheduler)<br/>Dispatcher.UIThread.Post" --> UI
    UI -- "RenderContext.QueueRenderAction<br/>Renderable.QueueRenderTransform" --> Render
    Render -- "Dispatcher.UIThread.Post" --> UI
    Watch -- "throttle 0.5 s,<br/>MainThread.Current.Post" --> UI
    Build -- "MainThread.Current.Invoke / Post" --> UI
    UI -- "Task.Run, schedulers" --> Pool
```

## Moving work between threads

| From | To | Use |
|---|---|---|
| Any thread in TT Lab | UI thread | `Dispatcher.UIThread.Post(action)` (or `Invoke` to wait; `DispatcherPriority.Background` for work after input and rendering). |
| Any thread in the core | UI thread | `MainThread.Current.Post(action, background)` / `Invoke(action)`. Where no host set one (the core's tests, the Command Interface) it runs inline; the ModManager and the converter set their own. |
| An observable | UI thread | `.ObserveOn(RxSchedulers.MainThreadScheduler)`. Mind the ordering pitfall below. |
| UI thread | Render thread | `RenderContext.QueueRenderAction(action)` for GL work and scene graph structure; transforms, a skin's bones and weights through `Renderable.QueueRenderTransform`. |
| UI thread | Task pool | `Task.Run`, `RxSchedulers.TaskpoolScheduler.Schedule`, `Observable.Start(..., RxSchedulers.TaskpoolScheduler)`. |

TT Lab sets `RxApp.MainThreadScheduler = AvaloniaScheduler.Instance` in `App`. The tests use their own
(`Support/TestMainThreadScheduler`), see [Tests](#tests).

## Rules and pitfalls

### The UI thread owns documents and their graphs

- **Property nodes are made, changed and read on the UI thread.** `PropertyNode.SetValue` records a step of the document's history,
  runs linked fields and tells every editor showing the node. The one exception: a viewport's object provider reads nodes on its render
  thread while it makes its objects, and a rebuild that finds the graph changing under it (undoing many steps in a row) is tried again
  (`RebuildAttempts`).
- **Editors, descs and view models of the inspector are made on the UI thread**, as editors are shown.
- **A tab's document is built on the task pool** (`TabbedEditorViewModel.StartLoading`), then handed to the UI. Code that follows a
  tab's `Document` must look at it on the UI thread.
- **Undo history and saving** run on the UI thread. `History.BeginGroup` must be disposed on the thread that began it.

### `ObserveOn` does not keep the order of changes from several threads

`AvaloniaScheduler` runs work right away when it's already on the UI thread. So a change raised on the UI thread overtakes an older one
still queued from a loading thread, and a panel following both ends up on the old state. React to such changes by **looking at the
current state again** after `ObserveOn`, instead of passing the changed values on.
[`ChunkResourcesViewModel.FollowActiveTab`](../../TT%20Lab/ViewModels/ChunkResourcesViewModel.cs) is the pattern:

```csharp
editor.WhenAnyValue(x => x.IsLoaded, x => x.Document)
    .ObserveOn(RxSchedulers.MainThreadScheduler)
    // Read the tab again here rather than using the values the observable carried
    .Select(_ => editor.IsLoaded && editor.Document != null ? (editor, editor.Document) : (null, null))
```

### GL work only on the render thread

- **Every GL call** goes through `RenderContext.QueueRenderAction`, onto the viewport's render thread.
- **Scene graph structure** (adding and removing children) changes on the render thread; transforms, colors and visibility are set from
  the UI thread and reach what the render thread draws through the context's queue.
- **What the render thread reads may be changing on the UI thread.** The selection it draws is an array replaced whole, a resource's
  objects are rebuilt for the asset its node had when the rebuild was queued, and only while the node is still in the graph.
- **Exceptions on a render thread and GL errors are logged**, they don't end the application.

The details are in [../rendering/README.md](../rendering/README.md) and [../rendering/renderer.md](../rendering/renderer.md).

### Assets from several threads

- **The asset manager's storage takes a lock on every access**, so lookups are safe from any thread. Most other state of an asset
  (its loaded data) is not.
- **Data belongs to whoever loaded it.** A build gives each chunk an `AssetDataScope` (an `AsyncLocal`): the data a chunk loads and the
  internal assets it makes stay in the scope and are released when the chunk is written, so chunks never touch each other's data or the
  data editors have open. A build only reads the editors' data.
- **Hot reload waits for editors to settle.** A tab still loading may hold data it doesn't track yet, and a scene being built
  adds internal assets from its own thread. `EditorsViewModel.WaitForEditorsToSettle` waits until every tab is loaded, no scene is being
  built and the project is workable before reloading changed files. Releasing unused data when an editor closes
  (`ReleaseUnusedAssetData`) is skipped altogether while any tab is loading, a scene is being built, or a build or save makes the
  project unworkable.
- **What the build records it read** is collected per async flow (`AssetManager.RecordAccessedAssets`, also `AsyncLocal`), so work you
  start with `Task.Run` inside a build is still recorded, while unrelated work on other flows isn't.

See [../core/assets.md](../core/assets.md#data-lifetime) and [../core/building.md](../core/building.md).

### The current directory

Creating, opening and saving the project still rely on `Directory.SetCurrentDirectory`, and a lot of older code is relative to the
current directory. Asset data load and save, `SerializableAsset.Delete`, package and chunk serialization, new folders
(`AssetDataFactory.CreateFolderData`) and the whole build resolve absolute paths and leave the current directory alone, so they work from
any thread.

**Never change the current directory from code that a build or project creation runs in parallel with.** A build running while
something sets the directory to the project's assets would write its global files there or fail (`BuildDirectoryTests`). For the same reason,
an asset's `Import` must never touch the current directory, and new code should always build absolute paths (`FullPath`,
`FullDataPath`, the project's folders).

Because the open project and the current directory are global, tests that open a project run in one collection
(`[Collection(ProjectCollection.Name)]`).

### Blocking the UI thread

- **Don't block the UI thread on work that waits for it.** The project's opening awaits the host's questions (`IProjectHost`) instead
  of blocking on them. Work on other threads may wait for the UI thread (`ProjectManagerBridge` adds a created project to the recent
  projects with `Dispatcher.UIThread.Invoke` from the creating thread), so the UI thread must never wait synchronously for them in turn.
- **Long work off the UI thread**: reading or hashing big files, decoding textures, searching every asset, comparing data files. Show
  progress through `IProjectHost.ShowProgress`.
- **Batch what you post.** The Log panel takes its lines in batches at most every 100 ms at background priority: a dispatcher job and an
  edit of the panel per line would run ahead of input and rendering and freeze the UI.

### Exceptions

An exception escaping the UI thread's work (an event handler, an `async void` method) or a ReactiveUI command nobody observes is logged
as an error and TT Lab carries on (`App.LogUnexpected`, wired to `Dispatcher.UIThread.UnhandledException` and
`RxApp.DefaultExceptionHandler`). A tab whose loading throws logs why and closes. The tests' application installs neither handler, so
tests see the exceptions.

### Garbage collection pauses

TT Lab runs with the Server GC and dynamic adaptation (`ServerGarbageCollection`, `GarbageCollectionAdaptationMode` in
`TT Lab.csproj`), for project creation and builds. While little happens it works with a heap or two, and a collection of the young
generations pauses every thread, input and drawing included, for as long as their survivors take to copy. A stall that looks like the
input stopping is often a collection; `GC.GetTotalPauseDuration` and `GC.GetGCMemoryInfo` tell them apart. The blueprint canvas
collects in full when it has been left alone for a second, for this reason (see [../editor/blueprints.md](../editor/blueprints.md)).

## Tests

- UI tests use `[AvaloniaFact]` and run in the headless `Support/TestApplication`. Tests creating ReactiveUI objects must be
  `[AvaloniaFact]` too, so they run after the application set ReactiveUI's schedulers.
- The main thread scheduler in tests is `Support/TestMainThreadScheduler`, not `AvaloniaScheduler`: the headless session resets
  `Dispatcher.UIThread` between tests, and a thread pool thread asking for it then gets a dispatcher claiming every thread, which broke
  later tests' windows.
- Wait for views and closed tabs by polling, not with fixed delays.
- `BuildDirectoryTests` (TT Lab.Core.Tests/Build): builds don't depend on the current directory.

See [../getting-started/testing.md](../getting-started/testing.md) for the headless test setup.

## See also

- [overview.md](overview.md): the layers and the hosting seams.
- [../rendering/README.md](../rendering/README.md): viewport hosts, GL contexts and the render thread.
- [../core/building.md](../core/building.md): parallel builds, the memory gate, asset data scopes.
- [../editor/avalonia-notes.md](../editor/avalonia-notes.md): Avalonia's schedulers, compositor and input.
- [../editor/blueprints.md](../editor/blueprints.md): the script session's background parsing.

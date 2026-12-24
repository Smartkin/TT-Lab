# The project tree

The Project Tree panel shows the project's folders and assets as they are on disk, with a row per folder and asset. From it assets are
created, imported, exported, opened, renamed, moved, duplicated and deleted, and game objects are dragged onto scenes. This page covers
how the tree's rows are made from the core's folder model and kept in sync with the disk, what each kind of folder offers to create,
import and export, Open Asset, Locate, and drag and drop.

## Where in the code

| File | What it does |
|---|---|
| [`TT Lab.Core/Project/ProjectManager.cs`](../../TT%20Lab.Core/Project/ProjectManager.cs) | The folder model: `BuildProjectTree`, `ExploreFolder`, `SyncProjectTree`, `ShownRootDirectories` |
| [`TT Lab.Core/Project/ProjectFolders.cs`](../../TT%20Lab.Core/Project/ProjectFolders.cs) | The folder model's events: `Built`, `Added`, `Removed`, `Forgotten`, `Moved`, `Changed`, `Synced`, `Cleared` |
| [`TT Lab.Core/Project/ProjectTreeWatcher.cs`](../../TT%20Lab.Core/Project/ProjectTreeWatcher.cs) | Watches the project folder and syncs the tree (and feeds hot reload) |
| [`ViewModels/ResourceTree/ProjectTreeController.cs`](../../TT%20Lab/ViewModels/ResourceTree/ProjectTreeController.cs) | Keeps the rows following the folder model, the search |
| [`ViewModels/ResourceTree/ResourceTreeRows.cs`](../../TT%20Lab/ViewModels/ResourceTree/ResourceTreeRows.cs) | Which row class an asset gets, the rows kept with their assets |
| [`ViewModels/ResourceTree/ResourceTreeElementViewModel.cs`](../../TT%20Lab/ViewModels/ResourceTree/ResourceTreeElementViewModel.cs) and its subclasses | A row: children, context menu, rename, delete, open |
| [`ViewModels/ResourceTree/AssetCreationEntries.cs`](../../TT%20Lab/ViewModels/ResourceTree/AssetCreationEntries.cs) | What Create Asset makes in each kind of folder, and what a scene makes |
| [`ViewModels/ProjectTreeViewModel.cs`](../../TT%20Lab/ViewModels/ProjectTreeViewModel.cs), [`Views/ProjectTreeView.axaml.cs`](../../TT%20Lab/Views/ProjectTreeView.axaml.cs) | The panel: search, Locate, the drag |
| [`ViewModels/CreateAssetViewModel.cs`](../../TT%20Lab/ViewModels/CreateAssetViewModel.cs) | The Create Asset dialogue |
| [`Commands/ImportExportCommands.cs`](../../TT%20Lab/Commands/ImportExportCommands.cs), [`Commands/ProjectTreeCommands.cs`](../../TT%20Lab/Commands/ProjectTreeCommands.cs) | Import, Replace from file, Export as; the rows' common commands |
| [`Controls/QuickOpenDialogue.axaml.cs`](../../TT%20Lab/Controls/QuickOpenDialogue.axaml.cs), [`TT Lab.Core/Assets/AssetSearch.cs`](../../TT%20Lab.Core/Assets/AssetSearch.cs), [`TT Lab.Core/Util/FuzzyMatch.cs`](../../TT%20Lab.Core/Util/FuzzyMatch.cs) | Open Asset |
| [`Util/AssetIcons.cs`](../../TT%20Lab/Util/AssetIcons.cs) | Every asset's icon |
| [`Views/PrefabDropTargets.cs`](../../TT%20Lab/Views/PrefabDropTargets.cs) | Finding a drop target under the pointer in any of TT Lab's windows |

## The folder model and its rows

The tree has two halves:

- **The folders are the core's** (`Folder` assets, built by `ProjectManager.BuildProjectTree`/`ExploreFolder` and kept in sync by
  `SyncProjectTree`). The core tells what changes through `ProjectFolders`' static events, raised on the thread changing it, right after
  the change: the manager's opening and sync, `AssetFactory`, `AssetRelocation`, `AssetDeletion.ForgetUnsaved`, closing the project. A
  program without TT Lab's UI has the folders alone (`ProjectTreeTests.TheFoldersDontNeedTheTree`).
- **The rows are TT Lab's.** [`ProjectTreeController`](../../TT%20Lab/ViewModels/ResourceTree/ProjectTreeController.cs) (a DI singleton
  the Project Tree panel takes) hears those events and keeps the rows (`FullProjectTree`, and `ProjectTree`, what the search shows).

```mermaid
flowchart LR
    Disk["Project folder on disk"] -- "FileSystemWatcher" --> Watcher["ProjectTreeWatcher<br/>(0.5 s quiet)"]
    Watcher -- "UI thread" --> Sync["ProjectManager.SyncProjectTree"]
    Factory["AssetFactory / AssetRelocation / AssetDeletion"] --> Folders
    Sync --> Folders["Folder model<br/>ProjectFolders events"]
    Folders --> Controller["ProjectTreeController"]
    Controller --> Rows["Rows<br/>ResourceTreeElementViewModel"]
    Rows --> View["ProjectTreeView"]
```

### Rows

- **A row's class goes by its asset's type** ([`ResourceTreeRows`](../../TT%20Lab/ViewModels/ResourceTree/ResourceTreeRows.cs)): the
  maker registered for the type, or for the nearest of its base types with one, else the plain `ResourceTreeElementViewModel`. TT Lab
  registers folders, disc files, packages, chunks, a chunk's links, collision, dynamic scenery, particles and scenery, and the instance
  kinds; a plugin registers its own with `Register<TAsset>` (classes only: rows go by an asset's class and its base classes).
- **An asset's row is kept with the asset** (a `ConditionalWeakTable`) and made under the parent it's first asked for
  (`asset.GetResourceTreeElement(parent)`, an extension method: assets have no row members, `RowTypesTests`).
- **Folders come before assets, each in name order** (`BuildChildren`; `AddNewChild` inserts new rows the same way).
- **Rows change in place and follow the folder row they're added to** (`AddNewChild` sets the row's parent, `DeleteAsync` takes it out
  of it). Remaking a folder's rows gave the folders under it lists the tree didn't show.
- **Folders remember whether they're open** (`TreeViewItem.IsExpanded` is bound to the rows), so a sync giving the view new items doesn't
  close every folder.
- **Only the project's `assets` and `disc` folders are shown** (`ProjectManager.ShownRootDirectories`): nothing of the project's own
  folder (`build`, `prefabs`, `profiles`, a repository's `.git`).
- **A level chunk's resources never get rows or tabs of their own**: they're edited in its scene. A chunk's folder row builds no children
  but its Taken out group ([`TakenOutGroupViewModel`](../../TT%20Lab/ViewModels/ResourceTree/TakenOutGroupViewModel.cs), the instances
  the chunk owns and no longer lists). Opening such a resource anywhere opens its chunk (`ShellViewModel.OpenEditor`,
  `LevelChunk.Owning`). The startup chunk's resources are the whole game's, and open in their own editors.
- **The project's own package lists what it changed** of the game's packages and its mods (`OverridesListing`, the `Listed*` rows),
  see [../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md).
- **Disc folders** (`FolderMark.Disc`) list `DiscFile` rows, never assets of the project: a music archive (`.MH`/`.MB`) as one node and
  each PSS video, opened (double click or the context menu) with their twinstudio tool (`Tools/ExternalTools.Launch`: `twinmusic`,
  `twinpss` in `tools/` next to the executable). The Tools menu starts them too.
- **Icons** ([`AssetIcons.Of(asset)`](../../TT%20Lab/Util/AssetIcons.cs)): the one registered for its class or nearest base class
  (`AssetIcons.Register<TAsset>`), else the LabIcon its `IconPath` names. Rows, tabs, the Create Asset dialogue, Chunk Resources, the
  folder picker and Open Asset all show it.

### Keeping in sync with the disk

`ProjectTreeWatcher` watches the project through three watchers: the project folder without its subfolders (when `assets` or `disc` is
made, deleted or renamed, their watchers are made again and the tree synced), and `assets` and `disc` each with everything in them, so
the files builds and engine tools write elsewhere never reach the 64 KB buffer or the tree. In those two folders:

- asset JSON files, directories and the disc's music and video files **sync the tree** once changes stop for half a second:
  `SyncProjectTree`, on the UI thread at background priority, adds what appeared (assets loaded from their JSON, folders explored like
  at opening) and removes what's gone (assets taken out of the `AssetManager` too);
- data files written under `assets` go to hot reloading ([hot-reload.md](hot-reload.md)).

Rules the sync keeps:

- **Folders are never written as files** (`Folder.Serialize` does nothing): a folder's JSON in its own directory made the tree a cycle.
- **A new asset is listed in the folder of the directory its file goes in** (`AssetFactory.GetContainingFolder`): a chunk gets a folder
  of its own, a default chunk's instance the `<Type>/Layout_<n>` folders under its chunk's (made on disk right away), and what a chunk's
  file keeps none. One made in a folder of its package has its files in it (`IAsset.FolderInPackage`, kept in its JSON), unless its type
  decides where they go (chunks, instances, packages, global files).
- **Unsaved assets stay** (`SerializableAsset.IsUnsaved`: a layout's instance is only written when its chunk is saved). The sync only
  takes an asset out of the project when its own file, or its element of its chunk's file, is gone (`HasFile`); one listed in another
  folder than its file's just leaves that folder.

## Creation entries

[`AssetCreationEntries`](../../TT%20Lab/ViewModels/ResourceTree/AssetCreationEntries.cs) says what the Create Asset dialogue of each kind
of folder makes, and what a chunk's scene makes. An entry is a place, a display name, an asset type and a creator, plus a
`ViewportOrder` for what a scene makes with the same creator.

| `AssetCreationPlace` | Where | TT Lab's entries |
|---|---|---|
| `AnyFolder` | Every folder but the project's `assets` folder | Folder |
| `ProjectAssets` | The project's own `assets` folder (and nothing else there) | Package |
| `Levels` | A package's `levels` folder and the folders under it (which offer nothing else but folders) | Chunk |
| `Normal` | Other folders | Game Object, Game Model, Behaviour, Sound Effect, Skydome, Cutscene |
| `ChunkInstances` | A chunk's scene, in a layout | Object Instance, Position, Trigger, Camera, AI Position, AI Path, Path (viewport orders 10 to 70) |
| `DefaultOnly` | The default chunk only | Instance Template, Collision Surface |
| `Chunk` | A chunk's own resources that aren't a layout's instances (a plugin's kind), which no folder makes | |

- `AssetCreationEntries.Register(place, name, type, creator, viewportOrder)` registers one (TT Lab's in its static constructor, a
  plugin's from its editor part). The same place and type registered again replaces the entry where it was.
- The creator gets an `AssetCreationContext` (the new asset, the folder it's made in and, in a scene, the `Chunk` and where it goes,
  `At`) and returns an `AssetCreationStatus`; an async creator can ask first (the sound effect's wave file). A creator can refuse
  (`Failed`): nothing goes into the chunk and its history gets no step.
- `PlacesOf(folder)` and `For(folder)` are what a folder offers; `CreateAssetViewModel.RegisterAssetToCreate(entry)` is the dialogue's
  only input.
- A scene's menu offers the viewport entries but the `DefaultOnly` ones in their viewport order (`SceneMenuEntries`); object instances,
  AI paths and paths are made their own way (`ViewportViewModel.CreateResource`). Chunk Resources' folder of a kind offers its entry.
  `Chunk` resources are made in the chunk's folder (`ViewportViewModel.CreateChunkResource`), unsaved until the chunk is saved, and leave
  the project when the scene's tab closes without placing them, like instances.
- An asset type without an ID generator of its own (a plugin's) takes the lowest ID free among its assets
  (`TwinIdGeneratorServiceProvider.GetGenerator`).
- New chunks get a line in the level select; packages are made depending on the PS2 package (the Xbox one when only it's enabled) and
  added to the project package's dependencies. The data each creator makes is `AssetDataFactory`'s, in the core
  ([../core/assets.md](../core/assets.md)).

## Import and export

[`ImportExportCommands`](../../TT%20Lab/Commands/ImportExportCommands.cs) adds three asset commands:

- **Import...** on a folder (not a chunk's or the disc's) makes what its Create Asset makes, of a file an importer reads
  (`AssetImporters`, by the creation entry's type, `CanCreate`), named after the file. A game's package outside legacy mode takes no
  imports.
- **Replace from file...** puts a file's data in place of an asset's (`CanReplace`), closing the editors showing it first. On a chunk's
  view of a shared asset (its header in the chunk's inspector) it replaces the shared asset's data, every chunk's.
- **Export as...** writes an asset into a file through its exporters (`AssetExporters.For`).

The importers and exporters are the core's ([`TT Lab.Core/Assets/Importing/`](../../TT%20Lab.Core/Assets/Importing/)); a plugin can add
its own. `ImportExportCommands.AskForFileToRead`/`AskForFileToWrite` are the hooks tests answer.

## Renaming, moving, duplicating, deleting

The rows' context menus have Rename, Delete, Duplicate and Move To... (`ProjectTreeCommands`), and rows can be dragged onto folder rows,
which are marked while they'd take them. Renaming a folder is moving it into its parent folder under the new name. All of it is the
core's `AssetRelocation` and `AssetDeletion`, which fix every link that follows, close the editors of what's affected and put files back
when something fails: see [../core/links-and-references.md](../core/links-and-references.md). Their dialogues are hooks
(`AssetRelocation.Ask`, `AskName`, `AskFolder`, connected by `CoreWiring`).

Names are plain ASCII: renames refuse other characters (`Util/NameRules`), because the game keeps names a byte per character.

## Open Asset

Project > Open Asset... (Ctrl+Shift+O, `ShellViewModel.OpenAsset`,
[`QuickOpenDialogue`](../../TT%20Lab/Controls/QuickOpenDialogue.axaml.cs)) finds any asset by a fuzzy search of its name:

- [`FuzzyMatch`](../../TT%20Lab.Core/Util/FuzzyMatch.cs): every character typed, in order, in any case; the best way of lining them up
  is scored by runs, word starts, an early first match and a short name.
- [`AssetSearch`](../../TT%20Lab.Core/Assets/AssetSearch.cs): every word typed in the name or, at half the score, the asset's package
  and folders from its URI. It offers every asset but internal ones, folders, disc files and level chunks' resources (the default
  chunk's are offered).
- The assets are read and searched off the UI thread; a search starts 40 ms after the typing stops and drops the one before it. The
  best 100 are shown; Up, Down, Page Up and Page Down pick, Enter or a double click opens like the tree does, Escape gives up.

## Locate

The crosshair right of the search box, Window > Locate in Project Tree and Alt+Shift+L (`ProjectTreeViewModel.Locate`) pick the row of
the asset of the editor last worked in (`EditorsViewerViewModel.CurrentEditor`), open the folders down to it, scroll to it and focus it
(`ProjectTreeView.Reveal`, with synchronous layout passes making the opened folders' containers). It's disabled with the reason as its
tooltip while no editor is open.

- A row located before the panel's view exists (the hotkey reopening a closed tree) stays `PendingReveal` until it's shown.
- What the tree doesn't list is located as what holds it (`RowPathFor`, walking down from the top through the rows' internal children,
  never `GetResourceTreeElement`, which would make rows): a chunk's folder row for what's in a chunk's folder (`LevelChunk.Owning`, else
  the deepest chunk of the package whose directory has the asset's files: the default chunk's collision surfaces, a scenery's
  materials), the owner chain for internal assets, the package's folder for a package. Nothing with a row up the chain logs a warning.
- A search that doesn't show the row is cleared; one that shows it stays.

### Searching

The search box filters the tree (`ProjectTreeController.SearchAsset`). A search shows its matches in closed folders, the folders open
before it stay open (`RestoreExpanded`, which opens nothing around them): the tree's view doesn't virtualize, and opening every folder
holding a match made a row for every match on every keystroke. Clearing a search puts back the folders open before it plus the ones down
to a row picked among its results; the pick (`SelectedRow`) survives the view getting new items while the tree still shows it
(`ShowTree`).

## Drag and drop

- **Game objects dragged onto a chunk's scene become instances of them**, where the drop's ray hits the collision, else at the cursor,
  in the layout the chunk keeps its object instances in (`ViewportViewModel.PlaceObjectAt`, `CreateObjectInstance`), shown there while
  dragged (`ShowObjectPreview`). Only objects of the chunk's version are taken (`CanPlaceObject`).
- **Rows dragged onto folder rows** move there (`ProjectTreeView.DropAsset` → `AssetRelocation.MoveAsync`).
- **The drag is the panel's own**, not Avalonia's drag and drop: the tree keeps the pointer, and the target is found under the screen
  point in any of TT Lab's windows (`PrefabDropTargets.Find<IAssetDropTarget>`). Avalonia's drag and drop on Linux has no X11 drag
  protocol and only tells the window the drag started in, so a floating panel's drags never reached the scene. The cursor is the drag
  window's override (`TopLevel.SetCursorOverride`, internal, reached by reflection; recheck it after updating Avalonia), because while a
  control keeps the pointer Avalonia only takes the window's cursor from it when the pointer is right over it. The Prefabs panel's drag
  works the same way ([../core/prefabs.md](../core/prefabs.md)).

## Rules and pitfalls

- **Don't make rows to find them**: walk existing rows (`RowPathFor`), `GetResourceTreeElement` makes one under whatever parent asks.
- **Change the folder model in the core and let the rows follow** through `ProjectFolders`; don't edit rows to reflect a change.
- **Keep the folders' open state on the rows**, and don't open folders for a search.
- **Never write folders as files.**

## Tests

- `ProjectTreeTests`, `ProjectTreeOverrideTests`, `DiscFileTests`, `RowTypesTests`, `AssetIconsTests`.
- `AssetCreationEntriesTests`, `ProjectCreationTests`.
- `ImportExportCommandsTests` (TT Lab.Tests/Plugins).
- `QuickOpenTests`, `ProjectTreeLocateTests`, `ProjectTreeDragTests`.
- `AssetRelocationTests` (TT Lab.Tests/Assets), `PrefabLibraryTests.PlacedInstancesStayInTheProjectThroughSavingAndClosing`.

## See also

- [../core/projects.md](../core/projects.md): the project's folders and packages.
- [../core/links-and-references.md](../core/links-and-references.md): moving, duplicating, deleting.
- [commands-and-menus.md](commands-and-menus.md): the rows' context menus.
- [hot-reload.md](hot-reload.md): the watcher's data files.

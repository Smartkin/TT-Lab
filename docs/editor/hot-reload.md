# Hot reload

When another program writes an asset's file under the project's `assets` folder (a text editor saving a script, Blender exporting a
model over its `.tlm`, a version control checkout), the editors showing that asset are made again over what's still in memory, keeping
their unsaved changes, their undo history, a scene's camera and what's inspected. This page explains how TT Lab tells its own writes
from other programs', what counts as changed, how tabs are made again, and how unsaved changes in a changed asset are handled.

## Where in the code

| File | What it does |
|---|---|
| [`TT Lab.Core/Project/ProjectTreeWatcher.cs`](../../TT%20Lab.Core/Project/ProjectTreeWatcher.cs) | Watches `assets` and `disc`; hands data files written under `assets` on once writes stop for half a second |
| [`TT Lab.Core/Assets/AssetFileKinds.cs`](../../TT%20Lab.Core/Assets/AssetFileKinds.cs) | Which files are assets' data: every asset type's data file extension, its sidecars', override files |
| [`TT Lab.Core/Project/AssetFileStamps.cs`](../../TT%20Lab.Core/Project/AssetFileStamps.cs) | What TT Lab itself last read, wrote or deleted, so its own writes aren't taken for another program's |
| [`TT Lab.Core/Project/ProjectManager.cs`](../../TT%20Lab.Core/Project/ProjectManager.cs) (`OnAssetFilesWritten`, `AssetFilesChanged`) | What the core does first: override files read again, chunk files followed, the game's files told or recorded |
| [`ViewModels/EditorsViewModel.cs`](../../TT%20Lab/ViewModels/EditorsViewModel.cs) (`ReloadChangedFiles`, `ShowChangedAssets`) | What the editors do: find what changed, ask, make the tabs again |
| [`ViewModels/Composite/TabbedEditorViewModel.cs`](../../TT%20Lab/ViewModels/Composite/TabbedEditorViewModel.cs) (`Unload`, `LoadAgain`, `KeptState`) | Making one tab again |
| [`ViewModels/Editors/DocumentViewModel.cs`](../../TT%20Lab/ViewModels/Editors/DocumentViewModel.cs) (`Carry`, `TakeOver`, `Carried`) | What a new document takes over from the old one |
| [`Controls/ExternalChangeDialogue.axaml.cs`](../../TT%20Lab/Controls/ExternalChangeDialogue.axaml.cs) | The question about unsaved changes in a changed asset |

## The pipeline

```mermaid
sequenceDiagram
    participant FS as Another program
    participant W as ProjectTreeWatcher
    participant PM as ProjectManager (core)
    participant E as EditorsViewModel
    participant T as Tabs

    FS->>W: writes assets/.../Crate.data
    Note over W: throttled 0.5 s on the task pool,<br/>posted to the UI thread
    W->>PM: OnAssetFilesWritten(paths)
    PM->>PM: overrides read again, chunk files followed,<br/>the game's files told or recorded
    PM->>E: AssetFilesChanged(paths) → ReloadChangedFiles
    E->>E: WaitForEditorsToSettle
    E->>E: drop TT Lab's own writes (AssetFileStamps.IsAsRecorded)
    E->>E: changed assets: loaded or shown, and readable
    alt unsaved changes in a changed asset
        E->>E: ExternalChangeDialogue: Reload or Keep
    end
    E->>T: Unload(discard?) → KeptState
    E->>E: UnloadData of what's read again, RemoveOrphanedInternalAssets
    E->>T: LoadAgain(KeptState)
```

### 1. Watching

`ProjectTreeWatcher` has three watchers: the project folder without its subfolders, and `assets` and `disc` with everything in them
([project-tree.md](project-tree.md#keeping-in-sync-with-the-disk)). Files under `assets` whose kind is an asset's data
(`AssetFileKinds.IsDataFile`: every registered asset type's data file's extension and its sidecars' extensions, and `.override`, worked
out again when a plugin's types are registered or revoked) or the JSON of a chunk (`ChunkFiles.Knows`) are collected. Once writes stop
for half a second (`SettleTime`), the paths are posted to the UI thread at background priority.

### 2. The core goes first

`ProjectManager.OnAssetFilesWritten(paths)`:

- **Override files** another program wrote are read again (`OverrideStore.OnFilesChanged`): the metadata of the assets no editor shows
  is read again in place, their data let go of.
- **Chunk files**: a chunk's file another program wrote is a change of what it keeps (`EmbeddedAssets.FollowFiles`). Its new elements
  are read into the project, the ones it lost leave it but for what an editor shows, and a chunk no editor shows takes its list from
  the file. Added elements of a chunk's override follow the same way (`OverrideStore.FollowAdditions`).
- **The game's data files**, which are read-only outside legacy mode, are told (`IProjectHost.TellRetailFilesChanged`, a notice that
  doesn't wait for an answer); in legacy mode they're recorded (`LegacyWrites.RecordPath`). See
  [../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md).
- Then it raises `AssetFilesChanged(paths)`, which `EditorsViewModel` follows.

### 3. TT Lab's own writes

[`AssetFileStamps`](../../TT%20Lab.Core/Project/AssetFileStamps.cs) records every file TT Lab reads or writes: `AbstractAssetData.Load`
records after what loading writes itself, `Save` after writing, and `RecordDeleted` marks files TT Lab deleted (so a deleted
`.override` the watcher hands back is no other program's change). `IsAsRecorded(path)` compares the file's length and write time, and
for a file written within 2 seconds of being recorded (`SameTickWindow`) its content's hash as well: file systems keep write times to
their clock's tick, and on Windows another program writing as many bytes right after TT Lab saved got the same length and time.

An override or a chunk's file another program wrote stops being as recorded once it's read (`AssetFileStamps.Forget`). TT Lab's own
file put back with its time (a backup), or a file TT Lab had deleted being deleted again, is then a change like any other.

`EditorsViewModel.ShowChangedAssets(assets)` takes assets TT Lab itself changed outside their editors (what a Blender export brought
into a model's materials) through the same path, forced past the stamps.

### 4. What counts as changed

`ReloadChangedFiles` first **waits for the editors to settle** (`WaitForEditorsToSettle`: no tab loading, no scene being built, the
project workable): a tab still loading may hold data it doesn't track yet, and builds read the editors' data. Then:

- A changed asset is one whose data file or sidecar (a behaviour graph's `.blab`) is among the written files, or whose override file is,
  **and** that is loaded or shown by a tab: its document reaches it (`GetReferencedAssets`) or its scene drew it (`TabbedEditorViewModel.Shows`,
  through `RenderContext.ReadAssets`: the textures, materials and meshes the renderer read, which a chunk's document doesn't reach).
- Its file is **read first** in an `AssetDataScope` of its own, as a dry read (`IsDryRead`: nothing the file brings is taken yet, like a
  model's new materials), reading from the file even while an editor has the data loaded (`ReadAgain`). A file that doesn't read (a
  failed write, another kind of model exported over the asset) is warned about and left alone.
- Changed data no tab shows is simply let go of; the next read takes the file.

### 5. Unsaved changes in a changed asset

A tab whose document has unsaved changes in a changed asset (`DocumentViewModel.HasChangesIn`) asks, **once for all of them**
(`ExternalChangeDialogue`, `EditorsViewModel.AskToReloadChangedFiles`, a hook tests replace):

- **Reload** discards their changes like closing without saving does, and they show the file.
- **Keep my changes** leaves them, and every tab showing what they share, as they are; saving then writes over the file. The files are
  looked at again, without asking, once an editor is saved or closed (`Defer`, `RecheckDeferred` on `DocumentViewModel.Saved`).

Files written while the question is open wait for its answer and are handled after it.

### 6. Making the tabs again

For every tab showing a changed asset (and not keeping its changes):

1. `TabbedEditorViewModel.Unload(discard, reread, names)` lets go of its document and viewport and stays where it is, loading. It
   returns a `KeptState`: the chunk's camera (`ViewportViewModel.CurrentView`), the inspected node's path, and what the document
   carries over (`DocumentViewModel.Carry`): whether it was dirty, the assets its unsaved changes are in, a chunk's override session
   (`ChunkOverrideSession.Forget` drops the views of what's read again) and the history. A tab told to discard reverts to saved instead.
2. The changed assets' data is let go of (`UnloadData`) with their internal assets (`RemoveOrphanedInternalAssets`); an asset whose
   metadata changed too (an override, a chunk's file) reads it again (`ReadSaved`). **Everything else stays in memory**, unsaved changes
   included.
3. `LoadAgain(kept)` loads the tab like opening it: the new document takes over the old one's changes and history
   (`DocumentViewModel.TakeOver`, `UndoHistory.Adopt`; steps are kept by path, so they find the same values). When a step of the history
   is in what's read again, the history starts over (still dirty when it was). The viewport keeps the camera (`KeepView`), and the
   inspected node is inspected again, which the viewport selects once its scene has its objects.

## Rules and pitfalls

- **Record what you read and write.** New code writing assets' files must go through the asset's save (or call
  `AssetFileStamps.Record`), or hot reload takes TT Lab's own write for another program's and reloads the editors.
- **Read files that may be broken in a scope first**; never let a half-written file replace data an editor is using.
- **Keep editor state reproducible from the document**: a tab can be made again at any time, and only the camera, the inspected path
  and the document's carried state survive.

## Tests

- `ExternalChangeTests`: scripts and game objects changed outside TT Lab, with and without unsaved changes.
- `ExternalOverrideChangeTests`, `ChunkExternalChangeTests`: override files and chunk files.
- `ExternalWritesTests`, `AssetFileKindsTests` (TT Lab.Core.Tests): the core's side.

## See also

- [project-tree.md](project-tree.md): the same watcher syncs the tree.
- [shell-and-docking.md](shell-and-docking.md#editor-viewers-and-tabs): tabs and their loading.
- [undo-copy-and-paste.md](undo-copy-and-paste.md): the history a reloaded document adopts.
- [../blender-addon/live-link.md](../blender-addon/live-link.md): Blender changing assets through the link instead of files.

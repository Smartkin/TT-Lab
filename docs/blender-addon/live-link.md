# The Blender link

The Blender link connects a running Blender to the TT Lab that has the project of its models open: what Blender makes and changes of the
models' materials and pictures is the project's at once, what TT Lab changes of them comes into Blender, and syncing writes the models
through TT Lab. This page explains both sides of it: TT Lab's server, sessions, documents and revisions, and the add-on's linking,
syncing and undo handling, plus Edit in Blender and putting one model in another's place. Read it before you change anything in
`TT Lab/Tools/Blender/` or the add-on's `link_*.py` and `save_hook.py`.

The wire protocol (discovery file, frames, every message and its fields, revisions, what the blend file keeps) is specified in
[`TT Lab/BlenderTools/LINK.md`](../../TT%20Lab/BlenderTools/LINK.md); this page doesn't repeat it. Materials on the add-on's side are in
[materials.md](materials.md).

## Where in the code

**TT Lab** ([`TT Lab/Tools/Blender/`](../../TT%20Lab/Tools/Blender/), [`TT Lab.Core/Tools/Blender/`](../../TT%20Lab.Core/Tools/Blender/)):

| Type | What it does |
|---|---|
| `BlenderLinkServer` | The loopback socket, the discovery file with its port and token, the sessions; tells Blenders what changed |
| `BlenderLinkSession` | One linked Blender: the hello, then requests handled on the UI thread, pushes of TT Lab's changes |
| `LinkProtocol` | Frames; the state folder; limits before the hello (`MostHelloHeader`) |
| `BlenderLinkAssets` | Answers what a Blender asks of the project, on the UI thread; revisions (`RevisionOf`, `IsCurrent`); what it told (`_told`) |
| `LinkedDocuments` | The documents Blender's changes go into, of a tab or of none |
| `NodeValues` | Sets the values under a node that differ from another object's, one step |
| `LinkMarks` | What the project tree marks as linked |
| `BlenderEditing` | Edit in Blender and Use an Existing Blend File |
| `BlendFiles` | The blend file of each model, on this computer only (`blend-files.json`) |
| `BlenderInstall`, `BlenderAddonInstaller` | Finding Blender 4.5 or newer (through `Util/ProgramSearch`), installing the add-on as an extension |
| Core `BlenderAssets`, `TakenExports`, `ModelUsers` | Materials and pictures made in Blender; exports TT Lab took; what game objects need of a model |

**The add-on** ([`twin_tech_tools/`](../../TT%20Lab/BlenderTools/twin_tech_tools/)):

| Module | What it does |
|---|---|
| `link_protocol.py` | Frames and discovery, Blender-free |
| `link_client.py` | The socket, read on Blender's main thread when messages are taken, Blender-free |
| `link_state.py` | Linking a material again: Blender's changes over TT Lab's current values, Blender-free |
| `link_sync.py` | The scene's models linked to TT Lab (`Link`), the timer's `tick`, sending, answers, replacement, undo |
| `save_hook.py` | Syncing: the Sync with TT Lab button, saving, the preferences, telling what wasn't written |
| `tlm_operators.py` | Edit from TT Lab, Use for a TT Lab model, Link to Another TT Lab Model |

```mermaid
sequenceDiagram
    participant B as Blender (link_sync)
    participant S as TT Lab (session, UI thread)
    participant D as Documents
    B->>S: hello (token, blend file)
    S-->>B: welcome (project)
    B->>S: link_model (data file, URIs drawn, revision)
    S-->>B: model (uri, revision, changed, materials, pictures, missing)
    B->>S: create/update material, picture
    S->>D: step "From Blender: ..." (unsaved)
    D-->>S: TT Lab edits (0.3 s quiet)
    S-->>B: material/picture changed, model_changed
    B->>S: write_model (sync)
    S->>D: data replaced whole, saved
    S-->>B: ok (revision), or conflict, refused
```

## Connecting

- TT Lab listens on the loopback (`BlenderLinkServer`) and writes a discovery file with its port and a token into its state folder
  (readable by its user only), plus `tt-lab.json` with its command for Blender to start it. The add-on reads the discovery files to find
  the TT Lab with the model's project open.
- Anyone on the computer can connect to the port, and a frame's buffers are allocated before it's read, so until a connection's hello is
  welcomed its frames are limited (`LinkProtocol.MostHelloHeader`, no payload) and a wrong token closes it.
- A project still being read or created isn't offered (`LinkedProject`): a model linked meanwhile was answered the project had none and
  stayed unlinkable.
- Every linked Blender is a session (`BlenderLinkSession`); the session hands requests to `BlenderLinkAssets`, which answers on the UI
  thread because it touches documents.
- On the add-on's side the link is read on Blender's main thread, polled by the timer (`link_client._read`): Blender 4.5 segfaulted when a
  reader thread of the add-on ran Python while an operator ran under `temp_override`. The add-on has no threads of its own.
- Models the scene gets once it's linked (imported, made a model's) are linked by the next look too (`link_sync._look_for_tt_lab`,
  `Link.linking`; `Link.unlinkable` for the ones TT Lab refused). The panels redraw when the link changes (`link_sync._redraw`).
- TT Lab installs the add-on first, after asking (`BlenderAddonInstaller`: the legacy add-on of TT Lab 1.0.0 turned off,
  `extension install-file --enable`, recorded in `installed-addons.json`). TT Lab also takes a project folder and `--open-file <data file>`
  on its command line, which the add-on's Open in TT Lab uses.

## What Blender makes and changes

### Made in Blender

What Blender makes (a material or picture made in Blender, linked) is the project's at once and **unsaved**
(`AssetFactory.CreateAsset(unsaved: ...)`, repeat-safe by owner and Blender ID), and **isn't shown until a sync writes it**
(`SerializableAsset.IsHiddenUntilSaved`: listed in its folder but without a row, left out of the tree, Open Asset, link browsers and
Replace Everywhere's candidates). Its first save adds its row (`ShowInTree` telling `ProjectFolders.TellAdded`). Otherwise every New in
Blender showed a material in the tree that had no file and went again when Blender closed unsaved.

A save of the blend file without a sync (`link_sync.save_assets`) saves what Blender changed and, of what it made, only the pictures a
saved material draws; the rest is dropped when Blender closes and made again when the blend file links next.

### Changed in Blender

What Blender changes is a step **"From Blender: ..."** of the asset's document (`LinkedDocuments`):

- the asset's tab's document once it's loaded;
- for a level chunk's scenery, the chunk's scene's (`LinkedDocuments.Place`, `DocumentViewModel.FindChunkResource`);
- otherwise a **document of no tab**, kept until the project closes, which a tab opening on the asset or its chunk takes over.

A material's values are set node by node (`NodeValues`: only what differs, so editors keep showing what's the same, and one step undoes
them all). A picture or a model is data replaced whole (`DocumentViewModel.ReplaceData`, an `UndoHistory.DataStep` keeping the bytes
before and after, `AssetDataBytes`). A tab's history keeps 20 data steps, a document of no tab 8 (`UndoHistory.MostDataSteps`); data steps
next to each other share the bytes of the same file. The replaced data is let go of without disposing it (`PropertyNode.ReplaceValue`):
data of the same file shares its internal assets.

- **A change waits while the user's step is being made** (`LinkedDocuments.ForAsync`, `UndoHistory.IsGrouping`: a drag), a minute at
  most.
- A document of no tab whose asset left the project, or whose URI a new asset of the same name took, goes (`LinkedDocuments.HeadlessOf`
  compares the document's asset; `ForgetGone` once a second): otherwise a material deleted and made again in Blender would go into
  the deleted one's document and never be saved.
- **Dropping** (Blender closed unsaved, `drop`) takes back that Blender's steps since anyone else's last step and since the document was
  saved (`LinkedDocuments.BlenderEntries` keep each step's session, so one Blender's drop never takes back another's changes of a shared
  material), and what it made, except what a model file on disk draws (written as a replacement), which is saved instead
  (`BlenderAssets.UsersOf`, the project gone over once). A document of no tab that let go of the oldest of the Blender's steps (a picture
  painted more times than it keeps) reads the asset's files again (`UndoHistory.KeepsTooFewToUndo`, `LinkedDocuments.ReadSaved`, through
  `SerializableAsset.ReadSaved`).

### Renames

A material Blender made that has no file yet takes its new name for its file too (`BlenderAssets.TakeNameForFile`, from `rename`: its
URI's last part, unique in its place without case like a new one's) while nothing but Blender links to it; if anything else links to it,
it keeps its URI. Its document of no tab, the sessions' records and the folder listing it follow (`LinkedDocuments.Moved`,
`BlenderLinkServer.TellRenamed`, the other Blenders told `renamed`). The add-on takes the answer's URI (`link_sync._take_uri`), sends nothing
of the material until it's answered (`Link.renaming`), and undo giving it the URI it had gives it TT Lab's again (`Link.left`, by its
Blender ID, `_undone`). A saved asset's rename leaves its file where it is.

## Revisions

A model's **revision** tells whether TT Lab and a Blender have the same model (LINK.md's Revisions):

- `BlenderLinkAssets.RevisionOf` is the SHA-256 of the model's data file while no open document has unsaved changes of it (its own, or one
  changing it through a link), else of its data as TT Lab writes it, which saving makes the file's.
- So steps that leave the model as it was (a chunk's scene moving instances, a rename) change nothing. Comparing history positions instead
  would make every scene step a conflict.
- `IsCurrent` also takes Blender's `file:` revision of a file it read without TT Lab and `exported:` of one it wrote; `TakenExports` keeps
  what TT Lab wrote again of an export it took.

## Syncing

**In Blender** (`save_hook.py`): syncing writes the blend file's models. It runs from the Twin Tech Model panel's **Sync with TT Lab**
(`TTT_OT_SyncWithTTLab`, an undo step so Blender asks to save the revisions TT Lab answered) or when the blend file is saved, as the
extension's preference says (`TTT_AddonPreferences.sync_on_save`, also next to the button; `save_hook.SYNC_ON_SAVE` without the
preferences, which the tests set):

| Preference | Behaviour |
|---|---|
| Prompt to Sync on Save (default) | Asks once the blend file is saved (`ttt.sync_after_save`); its Sync writes the models and saves the blend file again so it keeps TT Lab's answers. Copies and the add-on's own saves ask nothing |
| Always on Save | Writes them within the save |
| Only Manually | Leaves them to the button: writing every model of a big scene makes every save long |

While syncing:

- Edit Mode is left meanwhile, whatever is active (`link_sync._out_of_edit_mode`): Blender puts what's edited into the bones and meshes
  only when it writes the blend file, and hides a mesh's UVs until then.
- One model failing leaves the others to be written; the status bar and the Info editor say what wasn't (`save_hook.TTT_OT_TellUnwritten`,
  modal: the reports of an operator Python runs to its end only reach the console).
- A sync waits up to 10 s for TT Lab's answers (`link_sync._wait_for_answers`, `ANSWERS_WAIT`; not for a link that closed meanwhile) so the
  blend file keeps the revisions TT Lab gave.
- Every save has TT Lab save what Blender changed of materials and pictures, which TT Lab has already (`link_sync.save_assets`):
  otherwise a picture painted, saved in the blend file without syncing and taken back when Blender closed was taken for changed in TT Lab
  when the blend file was opened again.

**In TT Lab**, `write_model`:

- is a **conflict** only when TT Lab's model isn't what the revision Blender sends says it has, checked once the user's step in progress
  has ended;
- is **refused** when a dry read of the file (`AssetDataScope.IsDryRead`) or `ModelUsers` refuses it;
- is **no step** when the file is what TT Lab has already (`ReplaceData` returns false), and saves nothing;
- otherwise is a step. When the document had no unsaved changes it's saved, with what Blender made that the model draws
  (`SaveMadeDrawnBy`); a document with unsaved changes gets it as one more unsaved step and the file stays as it was.

Every write the add-on makes carries `exported_by`, so reading it deletes the model's materials and pictures made in Blender that it
doesn't draw any more ([../models/README.md](../models/README.md#what-blender-brings)), except one that a step of an open document's
history keeps a link to (`UndoHistory.LinksKept`: every step of the open histories, by weak reference, gone over once for all the assets
asked about; `Step.Links` by reflection through `AssetLinks.UrisInValue`, data steps by their bytes through `UrisInDataBytes`) or that an
open tab shows (`EditorsViewModel.IsShown`): undone, the model would draw a deleted material.

## What TT Lab tells Blender

- What TT Lab changes of what a Blender's models use goes to it after 0.3 s of quiet (`DocumentViewModel.AssetChanged`, `Saved`), never
  back to the Blender whose change it was.
- A model is told `model_changed` with its revision once per revision (`BlenderLinkAssets._told`; what that Blender wrote, a rename or
  saving what it has tells nothing). The add-on marks it when it isn't the revision it has, and its next sync asks: overwrite, **Take TT
  Lab's** (`get_model`; `link_sync.take_tt_labs` imports TT Lab's bytes in its place and links it again, so what it draws is TT Lab's too;
  the model is left as it was when TT Lab doesn't answer within `TAKE_WAIT`), or leave it. **Write Blender's Over Them** forces only the
  models it asked about.
- A model moved in TT Lab is told `moved` (its new URI and data file; `BlendFiles.Move` moves its blend file along), one deleted `deleted`
  (then a model of no file in Blender).

### Open editors follow data replaced whole

Data replaced whole (a model written, its step undone or redone) has to show everywhere it's shown:

- An open editor's composite rebuilds its editors when the children of a node laid out with its own (an asset's data) are made again
  (`DocumentCompositeViewModel.InlineVersion`/`FollowInlineNodes`).
- The viewport makes the objects of a resource whose asset's data was replaced again (`ViewportViewModel.ForgetMeshesOf`), and every
  viewport hears data replaced in any document (`DocumentViewModel.DataReplaced`): a texture's picture is replaced in place
  (`TextureService.Refresh`, `TextureBuffer.Replace`), the objects drawing a replaced model are made again (`ViewportObject.Draws`). See
  [../rendering/renderer.md](../rendering/renderer.md#how-meshes-are-let-go-of).
- The other open documents showing the asset under their links follow it, undo and redo too (`LinkedDocuments.FollowReplacedData` from
  `DocumentViewModel.TellDataReplaced`; a chunk's view of a shared asset whose data can't have the chunk's values gets the new data,
  `SetViewData`). Otherwise a game object's tab would keep the old data, an edit there would go into it, and saving would lose Blender's.
- A gizmo drag defers rebuilds until it ends ([../rendering/viewport-editing.md](../rendering/viewport-editing.md#a-drag-is-one-step-that-always-ends)).

## Edit in Blender and blend files

**Edit in Blender** (`BlenderEditing`: the project tree's context menu, the asset header's button, a scene's toolbar for its scenery) opens
the model's blend file (`BlendFiles`, remembered per project UUID and model URI on this computer only, so a project shared between people
keeps everyone's own) or, for a model without one, asks for a new or an existing one (`AskNewOrExisting`). A new one goes where the user
says (the project's `source` folder first), Blender running `ttt.edit_from_tt_lab` to import and save it.

`blend-files.json` is kept to itself while it's read and written (`FileShare.None`, retried for half a second: every TT Lab of the computer
writes it) and its paths are compared through symbolic links (`IsSameFile`).

### The game's own models

Outside legacy mode the game's packages are read-only, and one of the game's models is edited in the project's override of it
([../core/overrides-and-mod-layers.md](../core/overrides-and-mod-layers.md)):

- Edit in Blender and Use an Existing Blend File give it a data file of the override first (`OverrideWriter.EnsureReplacement`: a copy of
  the game's bytes, which the tree doesn't mark).
- The linked Blenders hear `moved` to the same URI whenever a model's data file changes (`BlenderLinkAssets.FollowDataPaths` on
  `OverrideStore.AnyLayerChanged`: the copy made, the first write saved into the override, the override reverted). A blend file naming the
  game's file links by it (`ModelAt`) and gets the `moved` after the answer (`TakeAfterAnswer`).
- What Blender makes for a game's model goes into the project's package under the game's package's name
  (`AssetPlacement.ForReadOnlyOwner`, in `BlenderAssets.CreateMaterial`/`CreateTexture` and `TlmMaterials`' placeholders).
- The add-on refuses exporting into the game's packages' files outside legacy mode (`project.read_only_reason`), takes a file under
  `assets/<package>/<game's package>/` for the game's package's (`home_package_of`) and a data file of an override for its game's asset
  (`model_asset_of`).

### Putting one model in another's place

**Use an Existing Blend File** (from Edit in Blender's choice, the tree's menu, the header button's dropdown, the scene toolbar's dropdown;
`BlenderEditing.UseBlendFileAsync`) starts Blender with the blend file picked, in its folder (`InFolderOf`: relative paths of another
system led into TT Lab's), passing the model's data file, its model file's type (`ModelTypeOf`, else its data class's `TlmAssetType` by
name, `BlenderLinkAssets.DataTypeOf`) and its name after `--`. `ttt.tt_lab_request` runs at once and keeps the file's models of that type
from linking (`link_sync._held_back`); `ttt.use_for_tt_lab_model` runs once the window is up (a dialog when the file has several models of
the kind; Blender in the background takes the only one). A blend file a linked Blender has open (the session's `BlendPath`) gets a
`use_for` push instead: a second Blender would save over the first's.

**Link to Another TT Lab Model** (the Twin Tech Model panel, `ttt.link_to_tt_lab_model`) is the same choice made in Blender: a file browser
picks a `.tlm` of the model's kind with its asset's metadata next to it in a project's assets, not the one the model stands for
(`tlm_operators._link_problem`, reading the JSON alone with `tlm.TlmFile.read_json`; the browser's side panel says it of each file picked).

Then, on the add-on's side (`link_sync.use_for`):

1. The model picked is given the model's file; the scene's other model of the file stands for none (`unlink_model`) and the file the
   picked model had is `released`.
2. Another project's model (another UUID or none) gets the materials and pictures it draws made its own whatever this project has at their
   URIs, a block the scene's other models draw too copied for it (`link_sync.separate`).
3. It's linked with the URIs it draws (`link_model`'s `materials`/`pictures`); what the project lacks comes back `missing` and is made the
   model's own (`_make_again`). An answer for the file the model had before is dropped.
4. It's written over the model once what it draws is the project's (`write_model` with `replacing`: one step, "From Blender: X replaced by
   Y of file.blend"; a document with unsaved changes gets it as one more unsaved step and the file stays). The other sessions linking the
   model are told `released` (`BlenderLinkAssets.Release`) and their model stands for no file.
5. The blend file is saved (not one a newer Blender wrote) and remembered for the models it has as TT Lab has them, and forgotten for the
   released ones and for every model of other projects it no longer has (`blend_saved`'s `models`, `released` and `released_projects`;
   `BlendFiles.Forget`, `ForgetProject`).

The replacement waits in the root's `ttt_replaces` (its name and data file) and the released files in the scene's `ttt_released` until a
TT Lab is told, both kept with the blend file; undo gives a taken replacement's marker back, which is dropped again (`link_sync._taken`).
Refused, nothing is replaced and Blender says why (`save_hook.tell`); syncing once it's fixed writes it as a replacement. Saved while no TT
Lab has the project open, the model's file is left alone until one does. A replacement TT Lab takes after the sync's wait saves the blend
file again (`_replaced`, outside the save's own writes, `link_sync._blend_saving`); otherwise its marker stayed in the file and replayed
the replacement when the file was opened again.

**Add to TT Lab's Project** also separates another project's blocks and unbinds the model it stood for, releasing its file. A model of no
file or of another system's file is the project's it's put in.

## Projects sharing URIs and undo

- Every project has the same URIs for the game's assets, and two projects of one name share all their URIs. The add-on therefore looks
  materials and pictures up through `materials.ProjectBlocks` ([materials.md](materials.md#projects-sharing-uris)).
- What TT Lab said of a model is kept by its root's `ttt_uid` (`Link.record`, `forget`, `uids`): undo giving back another model of the
  name (the one before Take TT Lab's) or a model's earlier file keeps what that model had; a model of the name that isn't the one linked
  (its file imported again) links its own (`_prune`).
- The released files undo or a failed save took out of the scene come back (`_released_here`, `save_hook._save_failed` on
  `save_post_fail`).
- Blender IDs of materials and pictures are given in the undo step making them ([materials.md](materials.md#blender-ids-and-undo)).

## Rules and pitfalls

- **UI thread**: everything that touches documents (`BlenderLinkAssets`, `LinkedDocuments`, `LinkMarks`) runs on the UI thread.
- **Main thread in Blender**: never read the socket or run Python on a thread of the add-on's own.
- **Revisions, not history positions**: a model is the same while its bytes are the same.
- **Wait for the user's step**: a Blender change never lands in the middle of a drag (`ForAsync`), and a drag never stays open because a
  Blender change rebuilt what was dragged.
- **Nothing Blender made shows before it's saved**, and nothing a step of an open history links to is deleted.
- **Per project, per computer**: blend files are remembered by the project's UUID and the model's URI on this computer only.
- **Frames before the hello are small**: don't raise `MostHelloHeader`; anyone can connect to the port.

## Tests

- TT Lab ([`TT Lab.Tests/Tools/`](../../TT%20Lab.Tests/Tools/)): `BlenderLinkTests` (a socket of the test's, `TestBlender` in the same folder, which
  `BlenderEditingTests` links too), `BlenderEditingTests`, `BlenderOverrideTests`, `BlendFilesTests`, `BlenderAddonInstallerTests`,
  `BlenderInstallTests`, and `BlenderLinkEndToEndTests` (a real Blender through the add-on's `tests/blender_tt_lab_*.py` when `TTL_BLENDER`
  names one, skipped otherwise; Blender gets a HOME, `LOCALAPPDATA` and `BLENDER_USER_RESOURCES` of its own, because the add-on also looks
  for TT Labs in the home's state folder). `OgiAnimationEditorTests.AnOgisEditorShowsItsDataReplacedWhole`.
- The add-on: `tests/test_link_protocol.py`, `test_link_client.py`, `test_link_state.py` without Blender; `blender_link.py` and
  `blender_use_blend.py` in Blender against `tests/fake_tt_lab.py`, a TT Lab stand-in running as a process of its own driven over its
  standard input and output (under Python 3.11, Blender took another thread running Python for the main thread holding the interpreter,
  and 4.5 crashed about one run in ten while the stand-in's threads answered in Blender's process). The add-on's README lists everything
  `blender_use_blend.py` covers.

## See also

- [`LINK.md`](../../TT%20Lab/BlenderTools/LINK.md): the protocol
- [README.md](README.md): the add-on's modules
- [materials.md](materials.md): materials, Blender IDs, renames
- [../editor/undo-copy-and-paste.md](../editor/undo-copy-and-paste.md): undo history and data steps
- [../editor/hot-reload.md](../editor/hot-reload.md): files changed outside TT Lab

# The cutscene editor

A recorded cutscene (`.cts`) is a TT Lab asset ([`Cutscene`](../../TT%20Lab.Core/Assets/Cutscenes/Cutscene.cs), data
[`CutsceneData`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneData.cs)) edited in its own editor: actors posed by keyed tracks and
animation clips, a camera cut into shots, music, all played in a preview of the chunk it plays in, the way the game plays what the build
writes. This page covers the editor: its tab and the Cutscene Timeline panel, the timeline and its edits, playback and the preview,
the viewport and Look through, music, and placing what queues the cutscene. What the cutscene data is, how it's unpacked and built and
the executables' patches are [../core/cutscenes.md](../core/cutscenes.md); what the game does with a cutscene is
[../game-reference/cutscenes.md](../game-reference/cutscenes.md).

## Where in the code

| File | What it does |
|---|---|
| [`ViewModels/Editors/Cutscenes/CutsceneEditorViewModel.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneEditorViewModel.cs) | The editor: playhead and playback, lanes, selection, every edit, baking for the preview, Look through |
| [`CutsceneEdits.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneEdits.cs) | Keys, clips, actors and shots changed through the document's nodes |
| [`CutsceneTimelineModel.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneTimelineModel.cs) | What the timeline draws: `TimelineLane`, `TimelineKey`, `TimelineCurve`, `TimelineClip`, `TimelineShot` |
| [`CutscenePreview.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutscenePreview.cs) | What the viewport shows at the playhead, the gizmo's keying (`KeyTarget`) |
| [`CutsceneMusicViewModel.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneMusicViewModel.cs) | The music: tracks, languages, waveform, playing with the playhead |
| [`CutsceneQueuing.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneQueuing.cs) | Making a cutscene, its queuing object, the queuing instance and what starts it |
| [`CutsceneDialogues.cs`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneDialogues.cs) | The editor's dialogues, hooks tests answer |
| [`Controls/CutsceneTimeline.cs`](../../TT%20Lab/Controls/CutsceneTimeline.cs) | The timeline control: ruler, lanes, curves, mouse and keys |
| [`Views/Editors/Cutscenes/`](../../TT%20Lab/Views/Editors/Cutscenes/) | `CutsceneEditorView` (the tab: settings, viewport), `CutsceneTimelineEditorView` (toolbar and timeline) |
| [`ViewModels/CutsceneTimelineViewModel.cs`](../../TT%20Lab/ViewModels/CutsceneTimelineViewModel.cs), [`Views/CutsceneTimelineView.axaml`](../../TT%20Lab/Views/CutsceneTimelineView.axaml) | The Cutscene Timeline panel |
| [`ViewModels/ViewportViewModel.Cutscene.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.Cutscene.cs), [`Rendering/Providers/CutsceneDataObjects.cs`](../../TT%20Lab/Rendering/Providers/CutsceneDataObjects.cs), [`Rendering/Objects/CutsceneCameraVisual.cs`](../../TT%20Lab/Rendering/Objects/CutsceneCameraVisual.cs) | Look through, objects kept by the editor, the preview chunk's stage, the camera's frustum |
| [`ViewModels/Editors/PropertyGraph/Fields/CutsceneDataFields.cs`](../../TT%20Lab/ViewModels/Editors/PropertyGraph/Fields/CutsceneDataFields.cs) | Linked fields: the actors follow the queuing object, the instance's flags follow Plays once |
| Core: [`AssetData/Cutscenes/`](../../TT%20Lab.Core/AssetData/Cutscenes/) | `CutsceneBaker` (bake), `CutscenePlayback` (the game's playing), `CutsceneView` (spaces, lens), `CutsceneActors`, `CutsceneTemplate`, `CutsceneMusicBanks` |

## The tab and the panels

```mermaid
graph LR
    subgraph Resources panel
      Tab["Cutscene tab<br/>CutsceneEditorView:<br/>settings (Document.Root), viewport,<br/>refusals and warnings"]
    end
    subgraph Under the documents
      TL["Cutscene Timeline panel<br/>toolbar + timeline<br/>(CutsceneTimelineEditorView)"]
    end
    subgraph Side
      Insp["Inspector panel<br/>what the timeline or viewport selects"]
    end
    Ed["CutsceneEditorViewModel"]
    Tab --- Ed
    TL --- Ed
    Insp --- Ed
```

- **A cutscene's tab is its editor**: `TabbedEditorViewModel.CutsceneEditor` (made on the UI thread once the tab's document loads) shows
  `CutsceneEditorView`: the cutscene's own settings (the document's `Root`), the viewport next to them, and the build's refusals and
  warnings under it. The tab's plain layout gets no document or viewport (`PlainDocument`/`PlainViewport` are null for a cutscene), or the
  viewport would have two views.
- **The toolbar and timeline are the Cutscene Timeline panel's** (`CutsceneTimelineViewModel`, hosting a `CutsceneTimelineEditorView`
  for the editor of the Resources panel's active tab, empty for any other tab). It docks in a pane of its own under the documents
  (`CutsceneTimelinePane`, 0.35 of their height, made the first time it's shown; not in the default layout). A cutscene's tab loading
  its first editor shows the panel (opening it again if it was closed) and gives the timeline the keyboard focus (`FocusRequested`);
  switching back to the tab later only brings the panel to the front.
- **What the timeline or the viewport selects goes to the shell's Inspector panel** (`Document.Inspector`, nothing until something is
  selected), which follows the cutscene while the Resources panel was used last. A click or the focus in the timeline panel counts as
  using it (`CutsceneTimelineViewModel.NoteUsed`).
- The timeline panel's Ctrl+S, Ctrl+Z and Ctrl+Y are the cutscene's (`CutscenePanelsTests`).

## Making a cutscene

Create Asset's Cutscene (`CutsceneQueuing.CreateCutsceneAsync`) asks for its **queuing object**, the game object whose instance queues
it and whose model slots the actors play through: a new Generic Object with one empty model slot in the cutscene's folder
(`MakeObject`), an existing one picked, or later. A queuing object given later (in the inspector) gets every actor's OGI in its slots and
the actors their slot numbers in the same step (`CutsceneDataFields`: `Actors` follows `QueuingObject`).

## The timeline

[`CutsceneTimeline`](../../TT%20Lab/Controls/CutsceneTimeline.cs) is a drawn control whose lanes (`TimelineLane`s) the editor makes
again on every change of the graph (`RebuildLanes`):

| Lane (`TimelineLaneKind`) | Shows |
|---|---|
| `Actor` | An actor's header: its name, and whether it takes over a character of the preview chunk or is a copy (`CutsceneActors.TakenOverIn`: a character of the preview chunk, or a chunk it links, whose object's first model is the actor's OGI) |
| `Position`, `Turn`, `Visible` | The actor's keys; a lane's key is its channels' keys of a frame |
| `Clips` | The actor's animation clips |
| `Shots` | The camera's shots from cut to cut, and the shots' position, turn and field of view lanes (a key belongs to the shot whose segment it's in) |
| Music | The music track's waveform (`SoundWaveform.Peaks`) |

Over them a ruler with the playhead, the 150-frame boundaries of the parts the build writes, and the cutscene's end (dragged to change
its length); under them the selected lane's curves. Clicking the ruler or a lane moves the playhead; Ctrl and the wheel zooms, Shift and
the wheel scrolls along, the wheel scrolls the lanes. Space plays and pauses, K keys, Delete deletes.

### Edits

Every edit goes through the document's nodes ([`CutsceneEdits`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneEdits.cs)), so the
history keeps it, the inspector follows and saving writes it:

- **Keys**: a new key goes the way the key before it does (its interpolation: Constant, Linear or Smooth); the visibility channel always
  steps. Keys drag sideways, curve keys up and down. **A drag is one step** (`BeginDrag`/`EndDrag`), and a key dropped on another of its
  channel takes its place.
- **Clips** move, trim their animation's start keeping their end (`TrimClipStart`: the animation's frames at its rate) and loop past a
  cycle.
- **A new shot** (+ Shot, `AddShot`) is a cut keyed where the camera is, at the frame nearest the playhead the build takes a cut at:
  past the first frame, and at least `CutsceneBaker.LeastFramesBetweenCuts` (3) frames from every other cut (`CutFrameNear`). The
  playhead moves there. When there's no such frame it says why and adds nothing. The first shot plays from the start.
- **A new actor** (+ Actor, a model picked among the OGIs the cutscene's package can use) starts with the model's idle animation where
  it has one, and its OGI goes into the queuing object's model slots in the same step (`CutsceneEdits.SlotFor`, through the
  `QueuingObject` link's data; an empty slot 0 is kept for the object itself). Without a queuing object its slot is `NoSlot` (-1).
- **Key from view** keys the shot at the playhead where the viewport's fly camera is (`CutsceneView.GameCameraOf`, `ValuesOf`).

Multi-value edits close the open step and make a group (`History.CloseStep`, `BeginGroup`), so each is one undo step
([undo-copy-and-paste.md](undo-copy-and-paste.md)).

## Playback and the preview

- **Playback** is 25 frames a second (`CutsceneData.FramesPerSecond`) off a 60 Hz `DispatcherTimer`. Loop starts over at the end; a pause
  stops on a whole frame (the one keys are put at). The timers are made stopped: `DispatcherTimer`'s constructor taking a handler starts
  it, and the cutscene played as soon as its editor opened.
- **The preview plays what the build writes.** 40 ms after the last change the editor bakes a JSON copy of the data in the background
  (`CutsceneBaker.BakeForPreview`: the build's bake, what it refuses left out or baked as it is, the joints of unchanged clips kept
  between bakes in a `CutsceneJointCache`), and the newest bake becomes the `CutscenePlayback`, which plays it the game's way: values a
  share of the way between frames, turns the shorter way, a part's joints over its 6 seconds, a shot taken during the frame before its
  cut, the joints posed as the game's `AnimateJoint` plays them ([../core/cutscenes.md](../core/cutscenes.md)).
- An unpacked cutscene still as it was plays its kept parts (`KeptParts`), and kept clips play at `KeptFramesPerSecond`
  (`CutsceneEdits.FramesPerSecondOf`).
- **Why the build would refuse it** shows under the viewport (`CutsceneFiles.Refusals`: the version's builds take no cutscenes, no build
  writes it, it has no number, or `CutsceneBaker.WhyRefused`). Kept parts are written whatever a bake refuses. **Warnings** show too: the
  template's timeout shorter than the cutscene plus 5 s (`CutsceneTemplate.TimeoutWarning`, `TimeoutMargin`), and flag slots shifted
  (`WarnFlagSlots`). The editor bakes again when a behaviour changes elsewhere.

## The viewport

The cutscene's viewport is a **scene viewport** (`IsSceneViewport`: the camera flies, the gizmo and the tools' keys work; Delete, Ctrl's
keys and the chunk's tools don't).

- **The preview chunk** (the `PreviewChunk` link, `MaxLinkGraphDepth = 1`, so the cutscene's document doesn't read the chunk) is drawn
  from a graph of its own (`CutsceneStage`). Its objects are never picked (`IsDocumentsOwn`), and what that graph read counts as the
  tab's (`GetReferencedAssets`). The viewport follows the chunk's own scene moving its instances (`DocumentViewModel.AssetChanged`).
- **Hidden**: the characters the actors take over, and the queuing instance while its object's first model slot is empty (the game draws
  that slot; TT Lab would draw the instance's first model it has, an actor's). They're hidden again whenever the viewport makes the
  objects again (`ObjectsRebuilt`: Blender writing Crash's model, the object's model changing).
- **Actors and the camera are objects the editor keeps up to date itself** (`ViewportObject.IsKeptByItsEditor`: document changes
  neither move nor rebuild them; `ViewportViewModel.AddKeptObjects`/`RemoveKeptObjects`, `RebuildScene` for another preview chunk). An
  actor is an OGI posed every frame on the UI thread, its transform, bones and weights reaching the render thread through the context's
  queue; a skin's bone matrices are of the model's space (`OGI.ModelBoneMatrix`), the skin drawn with the model's matrix after them. The
  camera is a frustum along its Z as wide as its field of view on 4:3 (`CutsceneCameraVisual`).
- **Everything is placed at the `PreviewInstance`**: a track's turn and place times the instance's matrix (`CutsceneView.OriginOf`,
  `PlaceOf`).
- **The gizmo keys what it drags.** Dragging an actor or the camera goes through a `CutscenePreview.KeyTarget` and keys the position or
  turn channels at the playhead's whole frame once it's let go of: where its keys put it there, moved as far as the drag went (in the
  instance's space, each turn the set of angles nearest the one it had, `CutsceneView.ValuesOf`), one step per drag (the viewport's,
  `ViewportObject.StepName`). Given up on with Escape, nothing is keyed and no step is left. What's dragged stays where the drag left it
  until the bake with its keys lands (`ShowFrameOnceBaked`).

### Look through

Look through (`ViewportViewModel.LookThrough`, applied on the render thread before each frame, the fly camera put back after) shows the
shot with the game's lens:

- TT Lab's camera is the game camera's matrix turned half a turn about its Y (`CutsceneView.ViewOf`): it looks along the camera's Z and
  TT Lab's frame is shown mirrored, so the camera's X is the shown frame's right.
- The field of view goes from the frame's top to its bottom on the largest 4:3 frame that fits; the rest is dimmed
  (`CutsceneView.LensOf`, [`Controls/GameFrameMask`](../../TT%20Lab/Controls/GameFrameMask.cs)).
- The editor's visuals are left out the way a prefab's picture leaves them out (`HideEditorVisuals`, every frame while looking: objects
  of no game category, a game object's icons and its model's hulls, the gizmo, cursor and grids).
- The game draws a cutscene letterboxed (rows 72 to 408 of 480, the 4:3 view cropped), which Look through doesn't mark.

## Music

[`CutsceneMusicViewModel`](../../TT%20Lab/ViewModels/Editors/Cutscenes/CutsceneMusicViewModel.cs) offers the version's music bank's
tracks by number and header name, and a voice bank's track in the language picked (English first), through the core's
`CutsceneMusicBanks` (the version's disc's `Crash6` banks, whatever their case; the Xbox disc has no MH banks). The track plays from
frame 0 with the playhead, put back where the playhead is when it drifts 0.12 s off (`MostDrift`), looping with the cutscene's setting.
A track still being read when the editor closes or a hot reload makes it again plays nothing.

## Queuing instance

Queuing instance... (`CutsceneQueuing.PlaceInstanceAsync`) places what plays the cutscene in the preview chunk:

1. It asks what starts it: **a trigger around it** or **the level's start**.
2. It makes the template behaviour once per cutscene (`COM_CTS_<name>`, `CutsceneTemplate.Script`): it ends at once when the instance's
   persistent flag is set, else starts the cutscene, waits for it to finish under a timeout of its length plus 10 s, puts the follow
   camera back behind the player and ends the cutscene ([../core/cutscenes.md](../core/cutscenes.md)). The template is the user's from
   then on; its timeout is the cutscene's length when it was made, which the editor and the build warn about when the cutscene grows.
3. It places the instance (with its object's values; with Plays once, `CutsceneFiles.PlaysOnceFlags`: a persistent flag kept in the
   chunk's saved store) and, for a trigger, a 3 unit trigger sending its first message to the instance, **both in the trigger's
   layout** (a trigger only finds instances of its own layout). For the level's start it goes where the chunk keeps its object
   instances, never the crates' layout for a level's own object (`ViewportViewModel.ObjectInstanceLayoutFor`: the build brings neither
   the object nor the spawn script of that layout's instances into the chunk).
4. The placement is **one step of the chunk's scene**, at the viewport's cursor, which the user saves like any edit; the chunk's tab is
   opened when it has none (`CutsceneDialogues.OpenChunk`).
5. The cutscene's document gets, as a step of its own, the object's trigger message running the template (or the template as the
   instance's spawn behaviour).

Plays once ticked later gives the instance its flags in the cutscene's step (`CutsceneDataFields`: `PreviewInstance` follows
`PlaysOnce`), which the chunk's scene shows (`CutsceneEditorViewModel.ShowInTheChunksScene`). Saving the cutscene leaves an instance not
saved yet to its chunk's scene (`DocumentViewModel.IsSavedWithItsChunk`): the placement is an unsaved step there. Both warn when
instances of the chunk made after it keep a flag in the saved store (they'd get the next slot each and lose games saved before), and so
does the build (`CutsceneFiles.FlagSlotWarning`).

## Rules and pitfalls

- **Every edit goes through the nodes**; never change `CutsceneData` directly, or the bake, the inspector and the history miss it.
- **Make timers stopped** (`new DispatcherTimer(priority) { Interval = ... }` and `Tick +=`), not with the constructor taking a handler.
- **Objects the editor keeps aren't rebuilt by the viewport**; when the scene's objects are made again, hide what the cutscene takes
  over again.
- **Pose on the UI thread and hand the results to the render thread** through the context's queue; reading a model's transform on the
  render thread while the UI thread moves it tears.
- **The dialogues are hooks** (`CutsceneDialogues.PickAsset`, `Ask`, `OpenChunk`); tests answer them and `Reset` puts them back.

## Tests

- `CutsceneEditorTests` (TT Lab.Tests/Editor): the editor, the timeline driven with the mouse too.
- `CutscenePanelsTests`: the timeline panel and the Inspector following the cutscene, their shortcuts.
- `CutsceneLensTests` (TT Lab.Tests/Rendering): Look through's view and lens.
- `CutscenePreviewTests`, `CutsceneMusicTests`, `CutsceneBakeTests` (TT Lab.Core.Tests/Assets): the core's playback, music banks and
  bake.

## See also

- [../core/cutscenes.md](../core/cutscenes.md): cutscene assets, unpacking, building, the patches.
- [../game-reference/cutscenes.md](../game-reference/cutscenes.md): what the game does with `.cts` files.
- [../rendering/viewport-editing.md](../rendering/viewport-editing.md): the gizmo and viewport objects.
- [shell-and-docking.md](shell-and-docking.md): the panels following the cutscene.

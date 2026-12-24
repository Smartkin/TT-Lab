# Recorded cutscenes

What the retail game does with recorded cutscenes: the `CutScene\_nnn_ppp.cts` part files, their tracks and camera, how the video
controller queues, streams and plays them, and the commands scripts drive it with. You need it when you work on cutscene reading,
baking or playback, or on the executable patches TT Lab's cutscenes rely on. Facts are from the decompilation's
`cutscenereader.cpp`, `cutsceneplayer.cpp` and `videocontroller.cpp` and were checked in PCSX2 on PAL 1.01, NTSC 1.00 and NTSC 2.00;
the file layout is the same in every PS2 and Xbox release. How TT Lab keeps, unpacks and builds cutscenes is in
[../core/cutscenes.md](../core/cutscenes.md).

## Where in the code

| Game structure | TwinTech type |
|---|---|
| A part's file | [`TwinCutscene`](../../TwinTech/TwinsanityInterchange/Common/Cutscenes/TwinCutscene.cs) (`Folder`, `FileName`, `TryParseFileName`, `WrittenFrames`, `PartFramesOf`) |
| Blocks of values | [`TwinCutsceneBlock<T>`](../../TwinTech/TwinsanityInterchange/Common/Cutscenes/TwinCutsceneBlock.cs): `TwinCutsceneFloats`, `TwinCutsceneShorts`, `TwinCutsceneJoint` |
| Tracks | [`TwinCutsceneTracks.cs`](../../TwinTech/TwinsanityInterchange/Common/Cutscenes/TwinCutsceneTracks.cs): `TwinCutsceneInstanceTrack`, `TwinCutsceneSoundTrack`, `TwinCutsceneEmitterTrack`, `TwinCutsceneCameraTrack` |
| QueueObjectVideo's word | [`TwinCutsceneWord`](../../TwinTech/TwinsanityInterchange/Common/Cutscenes/TwinCutsceneWord.cs) (`Pack`, `Decode`, `NumberOf`) |

TT Lab's playback of baked parts, which mirrors the game's, is
[`CutscenePlayback`](../../TT%20Lab.Core/AssetData/Cutscenes/CutscenePlayback.cs) and
[`CutsceneView`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneView.cs).

## The files

A cutscene is numbered (0 to 999, three digits) and split into parts: `CutScene\_<number>_<part>.cts` (`_%03d_%03d.cts`), in the PS2
archive or loose on the Xbox disc. Everything runs at 25 frames a second (`TwinCutscene.FramesPerSecond`).

A part is little endian and nothing in it is aligned:

| Field | Size | Meaning |
|---|---|---|
| `Unused` | 4 | Skipped. |
| `Frames` | 2 | The cutscene's frames: it ends when its clock gets there. |
| `PartFrames` | 2 | The part's frames. 150 or more (`PartLength`) makes the game read the next part while this one plays (`StreamsNextPart`). |
| `Number`, `Part` | 2 + 2 | The next part's file is named of them. |
| track counts | 1 + 1 + 1 | Instance, sound and emitter tracks. Bytes the game doesn't check; the video controller has room for 32 of each (`MostTracks`), which TwinTech refuses past on writing. |
| `Unused08`, `Unused10[4]` | 2 + 16 | Read and never used. |
| tracks | | The instance tracks, the sound tracks, the emitter tracks, then the camera's track. |

Parts are 150 frames each before a shorter last one (`PartFramesOf`). The game asks for the part after a last part of exactly 150
frames, so a length of whole parts is written with one frame more (`WrittenFrames`).

### Blocks of values

Every track's values are blocks laid out like a dynamic scenery model's animation (4 byte floats, `TwinCutsceneFloats`) or an
animation's joints (16 bit values, `TwinCutsceneShorts`):

- A layout word: the joints in bits 0-6 (127 at most), the channels in bits 7-10, the static values in bits 11-21, the values a frame in
  bits 22-31.
- The frames.
- Only when there are frames: every joint's settings (`TwinCutsceneJoint`: its flags, a bit per static channel, where its static values
  and its values in each frame start), the static values and each frame's values.

The game reads nothing more of a block without frames, whose layout word is kept as it was (`EmptyLayout`). `ChannelsAt` gives the
first joint's channels at a frame the game's way (`FindFrameValues`), and `Sample` a share of the way to the next frame: the game reads
the next frame whatever the share, so a part's tracks have one frame more than it plays.

### Instance tracks

An instance track (`TwinCutsceneInstanceTrack`) moves a model:

- `ModelSlot`: a model slot of the object whose instance queued the cutscene. The video controller is given an instance for the model:
  a playable character whose object's first model is that OGI (its constructor registers it with the video controller,
  `SetVideoModelInstance`; the character is taken over, frozen, moved and given back where its track ended), else a bare instance made
  for the cutscene.
- `Values`: per frame of the part, the position's X, Y and Z, the turns about X, Y and Z in radians, and whether it's shown (above a
  half). Everything is in the queuing instance's space.
- `EndValues`: what skipping leaves.
- `Joints` and, with `BlendShapesByte` nonzero, `BlendShapes`: an animation's main and facial blocks, the way a chunk's animation keeps
  them (without its first word). They're played for 150 frames at 25 a second (`AnimationFrames`) whatever the part's length,
  restarted every part: `PlayInstanceTrackAnimation` forces 150 frames without looping, so joint frame j is shown at part frame
  `j × 150 / 149`. The game copies an animation's joints working a frame's values out as the joints times the channels less the
  static values, so the block's channel count has to be right (9, or a facial animation's shapes).
- `Unused34`, `Unused40`: two animations' data the game reads and never plays.

### Sound and emitter tracks

A sound track has a sound slot of the queuing object and values (X, Y, Z, a channel nothing reads, the volume); an emitter track two
values the game never uses and values (X, Y, Z, turns, on above a half). The game works the sound's position and volume out and plays
nothing, and nothing makes the emitter it would place.

### The camera's track

`TwinCutsceneCameraTrack`: its shots (each a block of the camera's values: X, Y, Z, the turns about X, Y and Z, the field of view in
radians; the camera looks along its turn's Z axis, the field of view from the frame's top to its bottom on the PAL screen's 4:3),
255 at most (`MostShots`), indexed by the part's frame; the cuts (16 bit values in 4096ths: the next shot starts where they go above
0, static cuts have to be 0 or below); and the end values. The shot the camera is on and the cuts' state carry over from part to part.
The game blends the cuts from a frame into the next, so the camera takes a shot during the frame before its cut, as soon as the cuts
go above 0; a cut less than 3 frames after another can be missed, which plays every later shot one behind.

## Queuing and playing

Scripts drive the video controller with commands (their names are the definitions'):

| Command | Index | What it does |
|---|---|---|
| `QueueObjectVideo(cutscene)` | 180 | Queues the cutscene on the instance running the script: the actors play its object's model slots, everything in its space. |
| `StartObjectVideo()` | 181 | Starts the queued cutscene once its first part is read and its music prepared. |
| `CancelVideo()` | 182 | Stops it. |
| `QueueVideo(track, loops)` | 185 | Queues a music-only video. |
| `StartQueuedVideo()` | 186 | Starts it. |
| `CutsceneFinished()` (condition) | 156 | Passes once the cutscene ended. |
| `CutsceneStart(seconds)`, `CutsceneEnd(seconds)` | 589, 590 | The cutscene screen, faded in and out (the level's music plays on at a quarter of its volume while it holds). |

At a cutscene's natural end the game writes the queuing instance's persistent flag (`cutsceneplayer.cpp`), which a script can test
with `IsLoadZoneStateSet` to play it only once. That needs both of the instance's state bits 6 (`PersistentFlag`, which gets it a
flag slot) and 7 (`FlagInChunkStore`, the chunk's saved store): `IsLoadZoneStateSet` reads the saved store only with bit 7
(`conditionchecks.cpp`), and with bit 6 alone the cutscene plays every time. 323 of the 472 flagged instances of the retail levels
have both. The game hands a chunk's flag slots out in the order it makes the instances (layout by layout, each in its instances'
order), so giving an instance a flag moves the slots of the flagged instances made after it. With the flag, restarting from a
checkpoint while the cutscene plays skips it, because the game doesn't start the flagged instance's script again.

### QueueObjectVideo's word

The retail game takes the whole word as the cutscene's number and plays music track 1, faded out at the end. TT Lab's patched
executables read a word with bit 24 set as `TwinCutsceneWord`:

| Bits | Meaning |
|---|---|
| 0-9 | The cutscene's number. |
| 10-19 | The music's track: an index of the version's music bank, played in the movie group's context slot (`MostTracks` 1024). |
| 20 | No music: nothing is requested or faded, the cutscene starts once read and started. |
| 21 | The track loops. |
| 22 | The track plays on after the cutscene's end (the end, `CancelVideo` and a reset don't fade it). |
| 24 | The word is TT Lab's. |
| 23, 25-31 | 0 in what TT Lab writes, kept as `UnknownBits` when read. |

A word without bit 24 decodes as the retail game's (`Decode`, `NumberOf`). The level's own music can't be paused for a cutscene: the
game's music players have no pause of one slot (MultiStream's `SND_PAUSE` pauses every stream and voice) and a track only starts from
its start, so it could only be faded out and started over.

## Retail problems the patches fix

The retail video controller has problems TT Lab's cutscenes run into; the executable patches
([../core/cutscenes.md](../core/cutscenes.md#the-executables-fixes)) change them:

- `StartObjectVideo` (181) is tried once: a slow music never starts the cutscene. Patched, it's tried every frame while the part is
  read and the music isn't prepared.
- Asking for the same track as the context slot already plays only fades it back up, and the cutscene waits for good. Patched, the slot's
  player is stopped before the request; a request no player takes starts the cutscene silent.
- DISC ERROR counts every early 181; patched only a playing cutscene's late part.
- A part being read can be freed (the cutscene stopped, ended or reset meanwhile) and the reader then writes into the freed part;
  patched, its reader lets go of it unread.
- `CancelVideo`, a second 180 and `QueueVideo` end a cutscene queued, read, playing or paused at once, with its characters given back.
- A pause during the first part's read resumes Ready instead of putting Queued back.
- No cutscene is skippable (the skip hint never shows).

**NTSC 1.00.** On NTSC 1.00, `ToggleCutsceneCamera({shown = 2}, 0.0)` (TT Lab 1.x's `{mode = 2}`) stops every clock of the chunk and the cutscene never ends, with
the retail executable or patched (NTSC 2.00 and PAL play it; the command's code and the camera rigs are the same, the cause isn't
found). TT Lab gives NTSC 1.00 no fixes and its builds no cutscenes.

## Rules and pitfalls

- Keep a cutscene's part lengths at 150 frames but the last, and a whole number of parts one frame longer.
- Every block's channel count must match what it holds; the game derives frame layouts from it.
- 32 tracks of each kind and 255 shots at most; cuts at least 3 frames apart.
- Sound and emitter tracks do nothing in game; TT Lab's baker doesn't write them.

## Tests

`CutsceneFormatTests` (including `BlocksAreWhatTheGamePlayed`) and `CutsceneWordTests` in `TT Lab.Core.Tests/TwinTech`,
`CutscenePatchTests` and `XboxCutscenePatchTests` in `TT Lab.Core.Tests/Tools`.

## See also

- [../core/cutscenes.md](../core/cutscenes.md): cutscene assets, unpacking, baking, building, the patches
- [../editor/cutscene-editor.md](../editor/cutscene-editor.md): the cutscene editor
- [models-and-animation.md](models-and-animation.md): animations' blocks
- [scenery.md](scenery.md#dynamic-scenery): the dynamic scenery animation layout the blocks share

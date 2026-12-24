# Cutscenes in TT Lab

How TT Lab keeps recorded cutscenes as assets, unpacks the disc's into them, numbers them, bakes them into the game's part files when
it builds, and patches the retail executables so they play TT Lab's cutscenes properly. Read it before you change cutscene data, the
baker, unpacking, the build's cutscene step or the patches. What the game does with the files is in
[../game-reference/cutscenes.md](../game-reference/cutscenes.md); the editor is in
[../editor/cutscene-editor.md](../editor/cutscene-editor.md).

## Where in the code

| File | What it does |
|---|---|
| [`Assets/Cutscenes/Cutscene.cs`](../../TT%20Lab.Core/Assets/Cutscenes/Cutscene.cs) | The asset: `KeptNumber`, `Unpacked` (what the disc has of it while it's unpacked). |
| [`AssetData/Cutscenes/CutsceneData.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneData.cs) | The data: length, queuing object, preview, music, plays once, actors, camera, kept file; channels, keys, clips, shots. `WordOf`, `FilesHashOf`. |
| [`AssetData/Cutscenes/CutsceneBaker.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneBaker.cs) | Bakes the data into parts (`Bake`, `PartFiles`, `KeptParts`), says why the game can't play one (`WhyRefused`), bakes for the editor's preview (`BakeForPreview`). |
| [`AssetData/Cutscenes/CutsceneUnpacking.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneUnpacking.cs) | Turns the disc's parts back into data (`Fill`, `MusicOf`, `KeepAsTheyAre`). |
| [`AssetResolvers/CutsceneResolver.cs`](../../TT%20Lab.Core/AssetResolvers/CutsceneResolver.cs) | Finds a version's parts and the scripts queuing them while a disc is unpacked, makes the assets (`MakeAssets`, `LooseParts`, `NameOf`). |
| [`Assets/Cutscenes/CutsceneNumbers.cs`](../../TT%20Lab.Core/Assets/Cutscenes/CutsceneNumbers.cs) | The numbers of a version's cutscenes (`Of`, `Free`, `NumberOf`, `WithNumber`). |
| [`Assets/Cutscenes/CutsceneFiles.cs`](../../TT%20Lab.Core/Assets/Cutscenes/CutsceneFiles.cs) | The build's step (`Write`, `Built`), the reasons a build refuses (`WhyNoCutscenes`, `WhyNotBuilt`, `Refusals`, `FlagSlotWarning`, `PlaysOnceFlags`). |
| [`AssetData/Cutscenes/CutscenePlayback.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutscenePlayback.cs), [`CutsceneView.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneView.cs) | What the game shows of baked parts at a time, and where its tracks and camera are, for the editor. |
| [`AssetData/Cutscenes/CutsceneActors.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneActors.cs) | Which actors take over a character where the cutscene plays (`TakenOverIn`, `TakesOver`). |
| [`AssetData/Cutscenes/CutsceneTemplate.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneTemplate.cs) | The behaviour a queuing object gets when the editor makes one. |
| [`AssetData/Cutscenes/CutsceneMusicBanks.cs`](../../TT%20Lab.Core/AssetData/Cutscenes/CutsceneMusicBanks.cs) | The version's music banks, for picking and previewing tracks. |
| [`Tools/Pcsx2/CutscenePatch.cs`](../../TT%20Lab.Core/Tools/Pcsx2/CutscenePatch.cs), `CutscenePatch.json` | The PS2 executables' fixes. |
| [`Tools/Xbox/XboxCutscenePatch.cs`](../../TT%20Lab.Core/Tools/Xbox/XboxCutscenePatch.cs), `XboxCutscenePatch.json` | The Xbox executables' fixes. |
| [`scripts/cutscene_patch/`](../../scripts/cutscene_patch/) | The fixes' sources (`cutscenes.s`, `cutscenes_xbox.s`) and the scripts making the JSON (`make_cutscene_patch.py`, `make_xbox_cutscene_patch.py`). |

```mermaid
flowchart LR
    Disc["disc: CutScene\_nnn_ppp.cts<br/>+ scripts' QueueObjectVideo words"] -->|CutsceneResolver, CutsceneUnpacking| Asset["Cutscene asset<br/>(CutsceneData JSON, Kept parts)"]
    Editor[cutscene editor] --> Asset
    Asset -->|CutsceneNumbers| Num[number 0-999]
    Asset -->|CutsceneBaker / KeptParts| Parts["TwinCutscene parts"]
    Num --> Parts
    Parts -->|CutsceneFiles.Write| Build["build folder: CutScene/_nnn_ppp.cts"]
    Build --> PS2[PS2 archive + patched ELF]
    Build --> XB[Xbox disc + patched XBE]
    Asset -->|WordOf| Scripts["scripts: QueueObjectVideo(NAME)"]
```

## The asset

A `Cutscene` is a built-in asset of JSON data, `res://<package>/Cutscene/<name>`, its ID the URI's hash. Its metadata keeps
`KeptNumber`, the number it keeps. `CutsceneData` holds:

| Member | Meaning |
|---|---|
| `Frames` | The length at 25 frames a second (16 bits; `MostFrames`). |
| `QueuingObject` | The game object whose instance queues it: everything is in that instance's space and the actors play its model slots. |
| `PreviewChunk`, `PreviewInstance` | Where the editor plays it; never built. |
| `Music` (`CutsceneMusic`) | `HasTrack`, `Track`, `Loops`, `PlaysOn`: packed with the number into QueueObjectVideo's word. The level's own music plays on under it. |
| `PlaysOnce` | The queuing instance remembers the cutscene played (its persistent flag, see below). |
| `Actors` (`CutsceneActor`, 32 at most) | `Name`, `Ogi`, `ModelSlot`, channels `X`/`Y`/`Z`, `TurnX`/`TurnY`/`TurnZ` (degrees about X, then Y, then Z), `Visible`, and `Clips`. An actor whose OGI is deleted goes. |
| `Clips` (`CutsceneClip`) | An OGI animation's ID, `Start` and `Length` on the timeline, `TrimStart`/`TrimEnd` frames left out, or `Kept`: an unpacked part's joints that no animation has, as `AnimationData.GetItemSource`'s bytes. |
| `Camera.Shots` (`CutsceneShot`, 255 at most) | `Name`, `Start` (its cut), position, turns and `FieldOfView` in degrees. `CutsceneCamera.InOrder` plays them by start, the first from frame 0. |
| `Kept` (`CutsceneKeptFile`) | An unpacked file's `Parts` and the `DataHash` of what it was unpacked as. |

A channel (`CutsceneChannel`) is `CutsceneKey`s (frame, value, `CutsceneInterpolation`: `Constant`, `Linear` or `Smooth`, an
automatic curve flat at the ends and where the keys turn, never past a key); before the first and after the last key it holds their
values (`ValueAt(frame, none, steps)`).

**Making one.** `AssetDataFactory.CreateCutsceneData` gives a new cutscene 5 seconds, one shot 5 units behind and 1.5 above the
instance at a 45° field of view, and the lowest number free in its version (`CutsceneNumbers.Free`). It refuses the game's packages:
cutscenes are made in the project's own package or a mod's. A duplicate gets a free number too (`AssetRelocation.CopyFiles`). The
editor gives the queuing object a template behaviour (`CutsceneTemplate`, `COM_CTS_<name>`): it ends at once when the instance's
persistent flag is set, else starts the cutscene screen, queues and starts the cutscene, shows its camera in one body, waits for it
to finish (a control packet's delay of its length plus 10 s cancels one that never started), then gives the follow camera back and
ends the cutscene screen. Modders change it as they like from then on; the editor and build warn when a script's timeout would cancel the
cutscene (`TimeoutWarning`, `TimeoutMargin`).

## Numbers

`CutsceneNumbers` numbers a version's cutscenes, every one of the project's of that version whatever its package or whether it's
built, by URI order: a cutscene keeping a number has it while no cutscene before it kept it, then the others (a collision: a copy made
outside TT Lab, a mod's) the lowest numbers left of 0-999; past those a cutscene has none, which the build refuses. Since every
cutscene TT Lab makes keeps its number, making, renaming and deleting others renumbers nothing, and a chunk a profile left out or Play
didn't build still queues the cutscene it named. The same project gives the same numbers whatever is loaded, so scripts compiled
anywhere, the build and the PC package agree. Nothing is recorded for a build.

## Scripts

Scripts queue a cutscene by name: `QueueObjectVideo(BEACH_INTRO);`. The command's first argument is `int<cutscene>`
(`AgentLabReferenceKind.Cutscene`):

- `ScriptReferences` finds cutscenes of the requester's scope and version (cutscenes are version-bound, `AssetVersions`: a version
  numbers its own) and compiles a name to `CutsceneData.WordOf(number)`, the number and the music. It refuses a cutscene no build
  writes (`CutsceneFiles.WhyNotBuilt`: its package off or not one the project's depends on, or the project's PS2 release NTSC 1.00).
- A word decompiles back to its cutscene's name, TT Lab's word and the retail game's number alike (`TwinCutsceneWord.NumberOf`); a
  number nothing has stays a number with a warning.
- Hovers say `cutscene NAME of PACKAGE, number n`, completion lists them, the link index has `script-cutscene`
  (`LinkExtractors.ScriptCutscene`, `LinkRules.ScriptCutscene`), and moves rewrite scripts naming a moved one.
- A chunk keeps a build cache dependency `ref:cutscene:<uri>` with the word (`ScriptReferences.CutsceneKeyPrefix`), so it's built
  again once the cutscene's number or music changes.

## Baking

`CutsceneBaker.PartFiles(data, number)` gives a cutscene's part files: the kept file's while the data's `FilesHashOf` is its
`DataHash` (`KeptParts`, unbaked, so an unedited unpacked cutscene is written as the disc had it whatever a bake would give or
refuse), else `Bake`:

- Every part's tracks get a row per frame of the part and one after it (the game reads the next frame); turns and the field of view
  in radians, visibility stepping, end values the last frame's.
- An instance track per actor, of its model slot. Sound and emitter tracks aren't written (the game plays nothing of them).
- Every shot is a block over the part where it can be on (the frame before its cut too, since the game blends the cuts) and one row of
  its start elsewhere; the cuts are 4096 at every shot's start but the first's and 0 elsewhere, the index carrying across parts.
- Joints: 150 frames each part, which the game plays once over the part's 6 seconds, so joint frame j is the pose at timeline frame
  `partStart + j × 150 / 149` (the cutscene's end holds the last frame). The clips playing at a frame are sampled the way the game
  plays an animation (`AnimationData.GetJointPose`: frames at the animation's rate, looping past the trimmed end while the clip goes
  on, the last frame held on its last cycle), crossfaded in their starts' order over each overlap, the last pose held where none
  plays (the first clip's first before any, the bind pose without clips). A frame one clip plays exactly on an animation frame keeps
  that frame's raw values; the rest get the game's Euler angles chosen over the part (`TlmAnimationFrames.ChooseAngles`). Written
  through `TwinAnimation`'s writer.
- Blend shapes only for an OGI with a blend skin (its shapes, 15 at most), from the clips' facial animations.

`FilesHashOf` is the SHA-256 of the number and everything the files are made of: the data's JSON without what the files don't hold
(the kept file, music, plays once, the preview, names, kept clips' bytes as they are) and, per actor, what the bake reads of its slot
and OGI (the queuing object's OGI in the slot, the joints' count, rest poses and additional rotations, whether it gets an animator, the
blend skin's shapes, every clip's animation). The objects and OGIs are read through the asset manager so the build cache records them.

**Refusals** (`WhyRefused`, each naming what's wrong): no frames or more than 16 bits of them, more than 32 actors, no shot or more
than 255, a shot starting before 0, at or past the length or where another does, a cut less than 3 frames after the one before
(`LeastFramesBetweenCuts`: the game blends cuts from a frame into the next and would play every later shot one behind), actors without
a queuing object, a slot past the object's, empty or of another OGI, an OGI the game gives no animator (`OGIData.GetsAnimator`), more
than 113 joints (`MostJoints`: 9 channels in a frame's 10 bits), a clip's animation the OGI hasn't got, a kept clip of another count
of joints or shapes than its OGI's.

`BakeForPreview` bakes the same way for the editor, leaving out or baking as it is what the build refuses, with the reasons; joints
already baked of the same clips are kept across bakes (`CutsceneJointCache`).

## Building

`CutsceneFiles.Write` is the build's step, after the startup files (the whole build, `BuildFiles` and Play's
`PackStartupAndLanguage` all run it):

- It writes the cutscenes of the packages a build takes (`Built`, `Project.BuiltPackages`) as `CutScene/_nnn_ppp.cts` into the build
  folder: the PS2 archive is made of it, the Xbox's files go onto its disc as they are.
- A cache entry `cutscene:<uri>` per cutscene keeps it while nothing it was baked of changed (the parts' names carry the number).
- `.cts` files no cutscene writes any more (one gone, renumbered or shorter) are taken out and logged; Play's folder drops them too.
- A refusal, or a cutscene past the version's 1000 numbers, is a `BuildException` naming it.
- **NTSC 1.00**: a project whose PS2 release is NTSC 1.00 (`Project.ReleaseOf`) builds no PS2 cutscenes (`WhyNoCutscenes`): the
  game stops when a cutscene's camera plays. Every PS2 build fails naming its first cutscene; the Xbox version's still build.
- **Plays once** gives the queuing instance the state bits `PlaysOnceFlags` (persistent flag and chunk store, bits 6 and 7). Since the
  game hands flag slots out in instance order, `FlagSlotWarning` warns when flagged instances made after it would move to other slots
  than games saved before have them in.

The PC package has cutscenes too (`PcPackager.MakeCutscenes`, the PS2 version's numbers), see [pc-package.md](pc-package.md).

## Unpacking

Creating a project (or unpacking the game's assets again) reads every `CutScene\_nnn_ppp.cts` of a version
(`CutsceneResolver`: the PS2 archive's records, the Xbox disc's loose folder found whatever its case, `LooseParts`), each part
through the memory gate when it's needed and never held. After each chunk's resolve it records the QueueObjectVideo words (command
180's first argument) of the chunk's graphs, with each object running the graph (listing it, a slot, a trigger message, a starter, an
instance starting with it, or a state's child of those), of its command sequences and of its objects' command packs.

Once every chunk is read, each number with a part 0 (numbers past 999 left out with a warning):

1. **Joins** the parts the game reads (from part 0, the next after every part of 150 frames or more). Parts it never reaches are left
   out with a warning. A part that doesn't read, a header naming another number or part than its file, or other frames, shots or
   tracks' model slots than part 0's are a `Problem`: every contiguous part is kept as it is.
2. Becomes a `Cutscene` of the home package of the scripts queuing it (the version's level package, where its queuing object and OGIs
   are; the global one when only the default chunk's scripts queue it), folder `CutScene`, named `CUTSCENE_nnn`, `KeptNumber` its
   number, its music the first queue's (`CutsceneUnpacking.MusicOf`), Plays once whether its preview instance has the flags. It's
   added before the scripts are decompiled, so they name it (`QueueObjectVideo(CUTSCENE_000)`).
3. Is made and written once the version's other assets are written and merged (`CreationWriter.WriteUnpackedCutscenes`;
   `VariantMerger` redirects a queuing object found as a variant): `CutsceneUnpacking.Fill` reads the queuing object's and OGIs'
   files in an `AssetDataScope` the way a build does. It's made whole, or of the disc's parts alone (`KeepAsTheyAre`: a problem, an
   exception, a failed import), never half made.

What the data is made of:

- The timeline is the game's clock: frame f is row f % 150 of part f / 150; the length is the files' frames (a length of whole parts
  has TT Lab's extra frame taken off).
- Every float track is a linear key on every frame (one key for a value whose bits never change), turns and the field of view in
  degrees that bake back into the files' radians bit for bit (`DegreesOf`); visibility constant keys where it changes.
- Shots start at the frames the cuts rise above 0 (`Shot n`), keyed from the frame before their cut to the frame before the next.
- Actors are the tracks' slots, their OGI the queuing object's in the slot, named after it.
- A body is a clip where baking it gives every part's joints and blend shapes exactly (`CutsceneBaker.BodyParts`): no clip, a clip of
  one of the OGI's animations looping to the end, or one played once; otherwise a kept clip per part, which bakes back into the part's
  frames.
- The first queue an object runs wins: its chunk is the `PreviewChunk`, its first instance of the object there the
  `PreviewInstance`. With no queue, or no object running it, the cutscene has no queuing object (warned), and once it's edited the
  build refuses it until it has one.
- `Kept` holds the disc's parts with `FilesHashOf`, so an unedited cutscene builds back byte for byte.

A disc without `.cts` files unpacks as before.

## The executables' fixes

The retail executables' cutscene code has the problems listed in
[../game-reference/cutscenes.md](../game-reference/cutscenes.md#retail-problems-the-patches-fix), and only reads the music settings
of a TT Lab word when patched. TT Lab patches the executable only when a build has `CutScene\*.cts` files.

### PS2 (`CutscenePatch`)

- **Source**: MIPS in `scripts/cutscene_patch/cutscenes.s`. The code goes into SetWobble's `ParseTokens` (654 words, never called:
  no command's `ParseTokens` is); the retail functions' first words jump to it (`QueueObjectMovie`, `QueueMovie`, `StopScriptMovie`,
  `StopCutsceneMusic`, `UpdateReadyCutscene`, `LoadCutscenePart` through a trampoline, `CutscenePartRead`, the reader's `Missing`) and
  a few words of `StartReadCutscene`, `StopCutscene` and the reader's `Read` call it. The video controller's 0x1514 (a pointer nothing
  sets) keeps the word's bits 20-24, and a part's byte 0xD marks it being read. The cave's calls keep `$ra` out of their delay slots
  (a `jal`'s delay slot storing `$ra` saves the address the `jal` just set).
- **Build**: `make_cutscene_patch.py --pal SLES_525.68 --ntsc200 SLUS_209.09 [--ps2dev /usr/local/ps2dev]` assembles and links it
  with ps2dev's binutils once per release
  (NTSC 2.00's cutscene module is PAL's less 0x858, the cave less 0x790; every function called outside it is checked to be PAL's code)
  into `CutscenePatch.json` (embedded as `TT_Lab.Tools.Pcsx2.CutscenePatch.json`: per release its CRC and each word's address, retail
  value and patched value). The cave's last word balances the CRC (the XOR of the words) back to the retail one, so PCSX2's settings
  of the game still apply. TT Lab needs no assembler.
- **API**: `Apply(release, retail)` refuses an executable of another CRC or other code where the words go (`InvalidDataException`;
  `ReleaseOf` by CRC); `Of(release)` gives the words; `HasCutscenes(folder)` says whether built files have cutscenes.
- **Where it's used**: Play puts it under its own patch when the project's builds write PS2 cutscenes (`Pcsx2Service.HasCutscenes`,
  `Pcsx2DevFolder.WriteExecutable`; the executable is read at boot, so a reload that adds or removes the first cutscene boots the game
  again). Build ISO and the ModManager's image installs get it through `CutscenePatch.ForImage` when nothing replaces the disc's
  executable (written into an `executable` folder next to the staged disc). Never into a development build: the decompilation's
  `tt-lab` branch has the same fixes in C++ behind `TT_LAB_CUTSCENES`. An engine executable with symbols but without
  `g_TtLabCutscenesVersion` (or of a version below `CutscenePatch.EngineVersion`, 1) plays them the retail way, which
  `WhyEngineLacksFixes` warns about. See [play-in-pcsx2.md](play-in-pcsx2.md) and [engine.md](engine.md).
- **NTSC 1.00** gets no fixes: `Of` refuses it.

### Xbox (`XboxCutscenePatch`)

- **Source**: the same fixes in x86, `scripts/cutscene_patch/cutscenes_xbox.s` (GNU as, Intel syntax), patched into `default.xbe`
  of Xbox PAL and NTSC. The code goes into SetWobble's `ParseTokens` (PAL 0x196e40, 0x608 bytes). The Xbox's compiler inlined what the
  PS2 calls, so sites go inside functions (`StopCutsceneMusic`'s fade in `StopCutscene` and `StopScriptMovie`, `DestroyCutscene`'s
  three copies in `StopCutscene`, `StopMusic` in `PlayMusicRequest`'s context branch). The controller's functions are MSVC thiscall or
  fastcall.
- **Build**: `make_xbox_cutscene_patch.py --pal <xbe> --ntsc <xbe>` (`--binutils-prefix` for a cross toolchain) writes
  `XboxCutscenePatch.json` (per release the certificate's regions and version, where .text is, each site's address, retail and patched
  bytes), checking with objdump that the functions are PAL's code, that each site covers whole instructions and that nothing else
  branches into the cave.
- **API**: `Apply` tells the release by the certificate (`ReleaseOf`), checks the retail bytes, and makes `.text`'s digest again
  (`DigestOf`: SHA-1 of the raw size as a word, then the bytes). The header's RSA signature can't be made again: a patched XBE runs
  where unsigned code does (a modified console, or xemu with a BIOS that skips the check).
- **Where it's used**: `ForImage` from `WriteXboxImage` (Create Xbox game and the ModManager's Xbox installs): the patched executable
  goes into an `executable` folder next to the staged game in place of the disc's; builds without cutscenes stay retail.

## Rules and pitfalls

- Never renumber a cutscene implicitly: scripts and other chunks hold its number in compiled words.
- Keep `FilesHashOf` covering everything a bake reads, or an edited cutscene keeps writing its old kept parts.
- An unpacked cutscene's kept parts are written whatever the baker would refuse; edits make the baker's rules apply.
- The patches replace exact words and bytes and refuse other code; regenerate the JSON with the scripts after changing the
  sources, never edit the JSON by hand.
- Cutscenes are bound to their version: a script can't queue the other version's.

## Tests

`TT Lab.Core.Tests/Assets`: `CutsceneTests`, `CutsceneBakeTests`, `CutsceneReferenceTests`, `CutsceneMusicTests`,
`CutscenePreviewTests`. `TT Lab.Core.Tests/Build`: `CutsceneBuildTests` (`ProjectsOfNtscOneHundredBuildNoCutscenes`,
`PlayDecidesOnTheFixesByTheProjectsCutscenes`). `TT Lab.Core.Tests/Projects`: `CutsceneUnpackTests`. `TT Lab.Core.Tests/Tools`:
`CutscenePatchTests`, `XboxCutscenePatchTests`. `TT Lab.Core.Tests/Mods`: `ModInstallerTests` (images with cutscenes get the fixes).
`TT Lab.Core.Tests/TwinTech`: `CutsceneFormatTests`, `CutsceneWordTests`. `TT Lab.Pc.Tests`: `CutsceneEntryTests`. `TT Lab.Tests`:
`CutsceneEditorTests`, `CutscenePanelsTests`, `CutsceneLensTests`.

## See also

- [../game-reference/cutscenes.md](../game-reference/cutscenes.md): the files and the game's video controller
- [../editor/cutscene-editor.md](../editor/cutscene-editor.md): the editor
- [building.md](building.md), [play-in-pcsx2.md](play-in-pcsx2.md), [mods.md](mods.md), [pc-package.md](pc-package.md)
- [../models/skeletons-and-animations.md](../models/skeletons-and-animations.md): animation sampling and angle choice

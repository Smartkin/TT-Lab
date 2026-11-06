# The PC files

This is what TT Lab Converter writes for the PC port of Crash Twinsanity: format 1, the number in `manifest.json`. The converter takes the PS2 disc of any
release (PAL 1.01, NTSC 1.00, NTSC 2.00) or a TT Lab project, so what a mod changes is in the same files with the same shape. The release is in the manifest.

Everything is made of what the game keeps: IDs are the game's, values have the meaning they have in the decomp, and behaviours are the game's bytecode. What changes
is that nothing is packed into chunk files any more. A resource is a file, and resources find each other by links.

## The folder

```
manifest.json                what was converted, written last: a folder without it isn't complete
index.json                   game IDs to links
Global PS2/                  what the game has of itself: everything of the startup, what every level shares
  Startup/  startup/default/ the startup's files, the default chunk
  Extras/  Language/         the gallery, every language's pictures and texts
  GameObject/ OGI/ Texture/ Material/ SoundEffect/ BehaviourGraph/ ...
PS2/                         the levels' package
  levels/earth/hub/beach/
    beach.json               the chunk, its instances in it
    Scenery/Scenery 0.tlm    its scenery, collision and dynamic scenery included
    Texture/  Material/      its pictures and materials
    Own/                     its own versions of shared assets
  GameObject/ OGI/ Texture/ Material/ Skydome/ BehaviourGraph/ ...
  SoundEffect/ SoundEffectEN/ SoundEffectFR/ ...  sounds, the ones a language has of its own under it
Audio/                       music and voices
  audio.json
  Music/  English/  French/  German/  Italian/  Spanish/
FMV/                         videos, the disc's paths in upper case
```

A project's own packages are folders next to `PS2`, under their names, and they work the same way. A mod's too.

## Links

A link is `{"_uri": "res://PS2/GameObject/CRAB"}` wherever a value refers to another resource. `res://` and the rest are a path in this folder without its extension:
`res://PS2/levels/earth/hub/beach/beach` is `PS2/levels/earth/hub/beach/beach.json`. The extension says the kind:

| Resource | File | What it is |
|---|---|---|
| Texture | `<Name>.png` | RGBA, not premultiplied, its rows in the game's order. It's the picture at full range, twice what the GS is given: drawn like the game, a pixel is the PNG times the vertex color's bytes over 255 |
| Material | `<Name>.json` | [A JSON resource](#json-resources) |
| OGI (a model), skydome, scenery, save icon, the startup's meshes | `<Name>.tlm` | [TT Lab model files](TT%20Lab/BlenderTools/TLM.md), materials by links |
| Sound effect | `<Name>.wav` | 16 bit PCM at the rate the game plays it at, mono or stereo. A loop is a `smpl` chunk: a loop's end is the last sample played |
| Game object | `<Name>.json`, `<Name>.pack.bin` | A JSON resource and [its command pack](#behaviours) |
| Behaviour graph | `<Name>.bin`, `<Name>.starter.bin` | [The graph](#behaviours), and its starter when it has one |
| Behaviour command sequence | `<Name>.bin` | [The sequence](#behaviours) |
| Level chunk | `<Name>.json` | [A chunk](#chunks) |
| Instance template, collision surface, default particles, UI sound library, the decal's PTC | `<Name>.json` | A JSON resource |
| Text file | `<Name>.txt` | The game's text as it is, Latin-1, with `~` for a new line and the characters the fonts draw as buttons |
| Font | `<Name>.json`, `<Name>/<page>.png` | [Pictures](#pictures) |
| PSM | `<Name>.json`, `<Name>.png` or `<Name>/<index>.png` | [Pictures](#pictures) |
| Raw item | `<Name>.bin` | An item of a chunk nothing reads yet, as its bytes |

Three kinds of link aren't files:

- `{"_uri": "res://EMPTY"}` is no link: 65535 in the game's files, an empty slot.
- A chunk's instances are in the chunk's JSON. `res://PS2/levels/earth/hub/beach/ObjectInstance/Layout_0/Instance 5` is the element named `Instance 5` of the `ObjectInstance` list of layout 0 in
  `beach.json`, the file of the folder before its kind. `.../ChunkLinks/Chunk Links` and `.../Particles/Particles` are the chunk's `ChunkLinks` and `Particles`.
- Object behaviour slots can link a pack of a command sequence, `res://Global PS2/BehaviourGraph/570/0`: `index.json`'s `CommandPacks` says which sequence and pack it is.

**Inside a chunk, a link looks in the chunk's `Own` first**, see below.

Paths keep the case of the URI. The startup's files have two: `Global PS2/Startup/` for what's on the disc and `Global PS2/startup/default/` for the default chunk. On a case sensitive system they're two folders, and
a link finds its file either way.

## JSON resources

A resource kept as JSON, and every element of a chunk, is its ID, its name and its data:

```json
{
  "ID": 1,
  "Name": "REDWUMPA_1",
  "Data": {
    "Type": 1,
    "SubType": 17,
    "Name": "REDWUMPA",
    "ModelSlots": [ { "Ogi": { "_uri": "res://Global PS2/OGI/RedWumpa" }, "Animation": 65535 } ],
    "BehaviourSlots": [ { "_uri": "res://Global PS2/BehaviourGraph/570/0" }, { "_uri": "res://EMPTY" } ],
    "SoundSlots": [ { "_uri": "res://Global PS2/SoundEffect/Wumpa_Get" } ],
    "InstanceStateFlags": 270,
    "FloatProperties": [ 1.0 ],
    "IntProperties": [ 0, 0 ]
  }
}
```

- `ID` is the ID the game's files would have: an object's or a behaviour's, a layout element's place among its chunk's elements of its kind and layout, what the game numbers them by, a texture's and a material's the disc's while they're what the disc had.
- `Name` is the resource's, the last part of its link. An object's `Data.Name` is the name the game has for it.
- `Data` has TT Lab's names for the game's values, the ones its inspector shows. A value means what the decomp says it means, and `TT Lab.Core/AssetData/` has them with what's known of each.

| Kind | Its data |
|---|---|
| Game object | `AssetData/Code/GameObjectData.cs`, its slots in `AssetData/Code/Object/BehaviourSlotEvents.cs` |
| Material | `AssetData/Graphics/MaterialData.cs`, `Shaders/LabShader.cs` |
| Object instance, trigger, camera, position, path, AI position, AI path | `AssetData/Instance/ObjectInstanceData.cs`, `TriggerData.cs`, `CameraData.cs`, `PositionData.cs`, `PathData.cs`, `AiPositionData.cs`, `AiPathData.cs` |
| Chunk links, particles | `AssetData/Instance/ChunkLinksData.cs`, `ParticleData.cs` |
| Collision surface, instance template, default particles | `AssetData/Instance/CollisionSurfaceData.cs`, `InstanceTemplateData.cs`, `DefaultParticleData.cs` |

Enums and flags are their numbers (`TwinTech/TwinsanityInterchange/Enumerations/Enums.cs`). Vectors are `{"X", "Y", "Z"}` and `"W"` where they have one, matrices `{"Column1" ... "Column4"}`. A value of memory the
game never reads can be a float JSON has no number for, written as the string `"NaN"`: 15 of them in the retail data, all in cameras' unread values. Shaders keep their vectors of leftover bytes as words, so those stay exact. A material's `Shaders` are in
the order the game draws them, `TextureId` their link to a texture. Rotations of instances, triggers and cameras are degrees about X, then Y, then Z, and a trigger's `GameRotation` is the game's quaternion.

A camera's `CameraLookAt` (the point it looks at) and `CameraPositioning` (where it stands) are `null` or a camera subtype, worked out from where the player is. Only their `$type` tells which, and nothing else in the JSON resources has one: it's the name of a class of TwinTech with its namespace and assembly,

```json
"CameraLookAt": {
  "$type": "Twinsanity.TwinsanityInterchange.Common.CameraSubtypes.CameraPoint, TwinTech",
  "Point": { "X": 0.0, "Y": 0.0, "Z": 0.0, "W": 0.0 },
  "Follow": 1,
  "FollowRate": 0.0,
  "Offset": 0.0
}
```

so read the class's name between the last `.` and the `,`. Its other keys are that class's, in `TwinTech/TwinsanityInterchange/Common/CameraSubtypes/`, which says what they do:

| Class | What it gives |
|---|---|
| `CameraPoint`, `CameraPoint2` | A point, or a share of the way or a distance from the target to it |
| `CameraLine`, `CameraLine2` | A point on a line, the player's nearest or by the player's distance along it |
| `CameraPath` | A point on a path, the AI paths' spline |
| `CameraSpline` | A point on a spline of samples |
| `CameraZone` | Where the player is in one flat box is where the camera goes in another |
| `BossCamera` | A point around an arena, by the player's direction from its middle. The game's are all `CameraPositioning` |
| `OrbitCamera`, `SplineArmCamera` | Nothing of the game's has them, the game's own read of them takes almost nothing. They can only come from a mod |

## Chunks

A chunk is everything of one level file that isn't a file of its own:

```jsonc
{
  "ID": 2612360241,
  "Name": "beach",
  "Skydome": { "_uri": "res://PS2/Skydome/Earth" },
  "Scenery": { "_uri": "res://PS2/levels/earth/hub/beach/Scenery/Scenery 0" },
  "ChunkLinks": { "ID": 0, "Name": "Chunk Links", "Data": { "Links": [ /* ... */ ] } },
  "Particles":  { "ID": 0, "Name": "Particles", "Data": { /* ... */ } },
  "Layouts": [
    {
      "Layout": 0,
      "Trigger": [ { "ID": 0, "Name": "Trigger 0", "Data": { /* ... */ } } ],
      "Position": [ /* ... */ ],
      "Path": [ /* ... */ ],
      "ObjectInstance": [ { "ID": 0, "Name": "Instance 0", "Data": { "ObjectId": { "_uri": "res://Global PS2/GameObject/CHECKPOINTCRATE_10A" }, /* ... */ } } ]
    },
    { "Layout": 4, "Camera": [ /* ... */ ] },
    { "Layout": 6, "AiPosition": [ /* ... */ ], "AiPath": [ /* ... */ ] }
  ],
  "Resources": [ /* what else the chunk has files for: links */ ],
  "ItemVersions": [ /* links */ ],
  "Own": {
    "res://Global PS2/GameObject/AKUAKUCRATE_129": "PS2/levels/earth/hub/beach/Own/GameObject/AKUAKUCRATE_129.json"
  }
}
```

`Layouts` are the chunk's 8 layouts that have anything, in order, each list in the order the chunk lists them. `ID`s are the elements' places the way the game numbers them, so what a script calls an instance by works: the IDs have no gaps even where a mod took an instance out.

`ItemVersions` lists the objects and sounds the chunk has on the disc. Where an ID has several resources (see [IDs](#ids)), the one in this list is the chunk's.

**`Own`** is the chunk's own values of what it shares: the same asset with this chunk's values, a whole copy in the chunk's `Own` folder, written like the shared one (`.pack.bin` next to it). `Own` maps the shared link to the copy's file, relative to this folder. Inside a chunk, a link looks there first: on the beach `res://Global PS2/GameObject/AKUAKUCRATE_129` is `Own/GameObject/AKUAKUCRATE_129.json`, in another level the shared file.

The default chunk (`Global PS2/startup/default/default.json`) is the startup's: it has no layouts or `Scenery`, and every resource it has is a link in its `Resources`, each a file of its own: the collision surfaces (every level's collision finds them by ID), the crates' instance templates, the startup's meshes the game's code finds by their IDs, and the default particles.

The chunk files don't list what a chunk holds. The build works that out from objects, their slots and the scripts' spawns, and the port doesn't need it: it loads by link and by ID.

## IDs

`index.json` has what the game finds by ID, for what scripts and bytecode name by a number:

```jsonc
{
  "Format": 1,
  "Objects":           { "1": [ "res://Global PS2/GameObject/REDWUMPA_1" ] },
  "Behaviours":        { "1": [ "res://PS2/BehaviourGraph/COM_CRASH_IDLE" ] },
  "Starters":          { "0": [ "res://PS2/BehaviourGraph/COM_CRASH_IDLE" ] },
  "CommandSequences":  { "0": [ "res://Global PS2/BehaviourCommandsSequence/Pickup_Wumpa" ] },
  "Sounds":            { "1": [ "res://PS2/SoundEffect/DocAmok_SpikyStump_JumpedOn" ] },
  "Models":            { "0": [ "res://PS2/OGI/Crash" ] },
  "CollisionSurfaces": { "0": [ "res://Global PS2/startup/default/CollisionSurface/Layout_7/SURF_DEFAULT_0" ] },
  "Textures":  { "res://PS2/levels/earth/hub/beach": { "<id>": [ "res://PS2/levels/earth/hub/beach/Texture/..." ] } },
  "Materials": { "res://Global PS2": { "<id>": [ "res://Global PS2/Material/..." ] } },
  "CommandPacks": { "res://Global PS2/BehaviourGraph/570/0": { "Sequence": "res://Global PS2/BehaviourCommandsSequence/Pickup_Wumpa", "Pack": 570 } }
}
```

IDs are decimal. An ID has a list because the game reuses them: a language's version of a sound has the ID of the others (its link says which, `SoundEffectEN/`, `SoundEffectFR/`...), and a few behaviours are another chunk's script under the same ID (the chunk's `ItemVersions` and `Own` say which it has).
Textures and materials are by the folder they're in, a chunk or a package, because the game's chunks reuse their IDs for other pictures: a chunk looks in its own folder, then its package's. Parts are linked from their materials, so a port rarely needs these two.

## Behaviours

Scripts are the game's bytecode, what the game's files have, so AgentLab in the port reads them as they are. They're compiled by TT Lab's own build, so they're right for a mod too, and references (IDs of objects, behaviours, sounds) are what a build writes.

| File | The bytes of | The game reads it with |
|---|---|---|
| `BehaviourGraph/<Name>.bin` | The graph item | `ScriptGraph::Read` (`ReadMainScript`) |
| `BehaviourGraph/<Name>.starter.bin` | Its starter, the assigners that run the graph on its own. A graph only scripts run has none | `ScriptStarter::Read` (`ReadHeaderScript`) |
| `BehaviourCommandsSequence/<Name>.bin` | The sequence: its kind, slot, packs and command | `CodeModel::Read` (`ReadCodeModel`) |
| `GameObject/<Name>.pack.bin` | The object's command pack | `ReadScriptPack` (`LoadScriptPack`) |

Nothing has a header of the converter's: the first byte of a file is the first byte the reader reads. An item's ID is in `index.json`, whether its bytes have it or not. Values the game never reads (arguments of commands a flag says aren't used, the tools' leftovers) are the same `0xCD` fill in every script rather than what each retail chunk had, and every other byte is the game's: on the PAL disc every graph, sequence and object's pack is a retail copy's script.

## Pictures

A font is its character table and its pages:

```jsonc
{
  "ID": 1234, "Name": "Arial_startup_fonts_arial.psf",
  "Data": {
    "FirstCharacter": 32,
    "CharacterData": [ { "PageUv": { "X": 1.5, "Y": 253.5 }, "Size": { "X": 11.0, "Y": 25.0 }, "FontPageSpecifier": 0 } ],
    "Pages": [ { "File": "Global PS2/Startup/Fonts/Arial_startup_fonts_arial.psf/0.png", "Material": { "ID": 1, "Name": "...", "Data": { /* a material without its texture's link */ } } } ]
  }
}
```

A character's place in the table is its code less `FirstCharacter`. `PageUv` is the bottom left corner of its box in pixels on the page, and the pages are upside down, as the game keeps them: page `0` and `1` are the first, `2` the second.

A PSM is one picture or a set of them:

```jsonc
{
  "ID": 1234, "Name": "Loading3_language_loading_loading3.psm",
  "Data": {
    "IsPicture": true, "Width": 512, "Height": 512,
    "Picture": "Global PS2/Language/Loading/Loading3_language_loading_loading3.psm.png",
    "Parts": [ { "Index": 0, "X": 0, "Y": 0, "Width": 128, "Height": 256, "Name": "...", "Material": { /* as a font's */ } } ]
  }
}
```

With `IsPicture` true the parts are tiles of `Picture`, the whole thing the right way up: the legal, loading, game over and credits screens, the gallery, the level titles. Otherwise (`Global PS2/Startup/Icons_startup_icons.psm`, whose 40 icons the HUD draws one at a time) each part has a `File`, `<Name>/<index>.png`, the right way up, in the order the game keeps them, which is how the HUD names them; `X` and `Y` are only where TT Lab lays them out.
Their parts have no files of their own, so `res://` links never lead to them: a material in a font or PSM has no `TextureId`, it draws its part.

## Audio

`Audio/audio.json` has every bank's every index, which is what the game plays a track by:

```json
{
  "Format": 1,
  "Banks": {
    "Music": {
      "BlockSize": 65536,
      "Tracks": [
        { "Index": 0, "Kind": "Mono", "File": "Audio/Music/000 undefined.ogg", "Name": "undefined", "SampleRate": 32000, "Channels": 1, "Loop": null, "StreamValue": 0 },
        { "Index": 7, "Kind": "Interleaved", "File": "Audio/Music/007.ogg", "Name": null, "SampleRate": 32000, "Channels": 2, "Loop": null, "StreamValue": 64912 },
        { "Index": 11, "Kind": "InVoiceBank", "File": null, "Name": null, "SampleRate": null, "Channels": null, "Loop": null, "StreamValue": 0 }
      ]
    }
  }
}
```

The banks are `Music` and one per language of the disc (`manifest.json`'s `Languages`: `English`, `French`, `German`, `Italian` and `Spanish` on the PAL disc, `American` on the NTSC ones), each with the same 143 indexes. The game plays a track of the music bank, and when that entry's `Kind` is `InVoiceBank` the same index of the language's bank instead (`StartTrack`). That's why those entries have no file. Files are Ogg Vorbis, named `<index:000>[ <name>].ogg`, a mono track's name is the one in its bank.

Records of one bank that are the same samples share a file: every `undefined` entry is the one placeholder record the banks have at the indexes they don't use, so `File` is the first index's for all of them. `Loop` is `{"Start", "Length"}` in samples when the track's ADPCM flags have a loop, which are also the file's `LOOPSTART` and `LOOPLENGTH` comments. None of the retail tracks has one: the game loops a track by the `loops` bit of the request playing it, from its start. `StreamValue` is where an interleaved track's data ends in its last block in bytes, which the OGG already ends at, kept for reference. Sound effects aren't here, they're the `.wav` resources.

## Videos

`FMV/` has the disc's videos under the same paths, MP4 of H.264 video and AAC audio (`FMV/H01_A.mp4`, `FMV/BONUS/BONUS1.mp4`). The names are in upper case, the way the discs have them, whatever case a folder of the disc's files had: only the extension is in lower case. The picture is the PSS's size at its frame rate, and it isn't always square pixels: 512x288 is the widescreen story, the others go on a 4:3 screen as the game's `g_Movies` table has them.

A video has an audio stream per dub, in the PSS's order, so the picture is stored once. The PAL disc's story videos have five, one per language, and the game picks by the language's number (`GameController::PlayMovie`: `audioChannels == 1 ? 0 : g_CurrentLanguage`), which goes:

| Stream of audio | Language |
|---|---|
| 0 | English |
| 1 | French |
| 2 | German |
| 3 | Spanish |
| 4 | Italian |

Note that isn't the order of the banks' names. Every other video (the logos, attract, the bonus videos, the ending, and all of the NTSC discs') has one stream for every language.

## Models

`.tlm` files are exactly TT Lab's, written down in [TLM.md](TT%20Lab/BlenderTools/TLM.md): a JSON tree of nodes with the arrays in binary after it. Their materials are links to the `.json` materials next to everything else. An OGI has its animations in it, a game object's `ModelSlots` pair an OGI with the ID of one of them. A scenery has its collision, its dynamic scenery and its lights in it.

## The manifest

`manifest.json` is the last file written. A folder without it is a conversion that didn't finish or was cancelled, and it says what the folder has, whichever conversion made it:

```json
{
  "Format": 1,
  "Converter": "2.0.0",
  "Source": { "Kind": "disc", "ReleaseId": "ps2-pal-1.01", "ReleaseName": "PS2 PAL 1.01" },
  "Languages": [ "English", "French", "German", "Italian", "Spanish" ],
  "Counts": { "BehaviourGraph": 1841, "GameObject": 561, "LevelChunk": 135, "Texture": 5580 },
  "Steps": {
    "Assets": { "State": "Done", "Message": "19688 assets", "Count": 19688 },
    "Music":  { "State": "Done", "Message": "410 tracks of 6 banks", "Count": 410 },
    "Videos": { "State": "Failed", "Message": "twinpss isn't there", "Count": 0 }
  },
  "Warnings": [],
  "Folders": [ "Audio", "FMV", "Global PS2", "PS2", "index.json" ]
}
```

`Source` of a project has its `Project` name too, and the release it was made from. A step is `Done`, `Skipped` or `Failed`, and what failed is named under its `Problems`: the other steps' files are fine. Reading a folder, check `Format` first.

A conversion can leave steps out of what it runs. A step left out keeps its files and its entry here as they were, `Failed` included, and leaving out the assets keeps `Counts`, `Warnings` and `index.json`, leaving out the music keeps `Languages`. So `Skipped` means the folder has nothing of the step, and every step's files are of the release in `Source`: a conversion of another release refuses to leave out a step that has files. A step that didn't finish can't be left out either, the conversion refuses until it runs again.

`Folders` is what's the converter's at the top of the folder, the only names a later conversion takes out. Anything else there isn't the game's and stays.

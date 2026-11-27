# The PC files

This is what TT Lab Converter writes for the PC port of Crash Twinsanity: format 2, the number in `manifest.json`. The converter takes the PS2 disc of any release (PAL 1.01, NTSC 1.00, NTSC 2.00) or a TT Lab project. Mods made with TT Lab come as one more package that goes over it, which TT Lab ModManager writes ([Mods](#mods)).

Everything is made of what the game keeps: IDs are the game's, values have the meaning they have in the decomp and behaviours are the game's bytecode. What changes is that chunk files are gone. Every different resource is once in one package, and a level is a small file that says what it uses of it and has what's only its own: where its things are.

## The folder

```
manifest.json              what was converted, written last: a folder without it isn't complete
Resources.zip              the resource package
Levels/
  default.json             the startup's chunk, what's always loaded
  earth/hub/beach.json     a level, at the path the game has for it without "Levels"
  ...
Audio/                     music and voices
  audio.json
  Music/  English/  French/  German/  Italian/  Spanish/
FMV/                       videos, the disc's paths in upper case
Mods.zip                   what mods change, only with mods installed
```

## The package

`Resources.zip` is a plain ZIP file: an entry is stored or deflated, no ZIP64, no encryption, names in UTF-8 with `/`. PNG and WAV entries are always stored, and a stored entry's bytes start at a multiple of 64 from the start of the file, so they can be read (or mapped) in place. The entries are sorted by their paths and all have the time 1980-01-01: the same input is the same file. No two paths are the same without regard to case, so it extracts on every system.

Contents are in it once: a picture that 20 levels have is one entry. (What's at a path of its own, a level's collision, a spoken sound of a language or a disc's file, is there at each of them even where two are the same.) An entry's folder says what it is:

| Entry | What it is |
|---|---|
| `Texture/<Name>.png` | RGBA, not premultiplied, its rows in the game's order. It's the picture at full range, twice what the GS is given: drawn like the game, a pixel is the PNG times the vertex color's bytes over 255 |
| `Material/<Name>.json` | [A material](#json-entries) |
| `OGI/<Name>.tlm`, `Skydome/<Name>.tlm` | [Model files](#models) |
| `Mesh/<hash>.tlm`, `Mesh/<Name>.tlm` | Model files: the meshes of the levels' sceneries, named by their content, and the startup's meshes |
| `Collision/<level>.tlm`, `DynamicScenery/<level>.tlm` | Model files of a level's own |
| `GameObject/<Name>.json` | [A game object](#json-entries) |
| `CommandPack/<hash>.bin` | [An object's commands](#behaviours), named by their content |
| `BehaviourGraph/<Name>.bin`, `BehaviourGraph/<Name>.starter.bin` | [A behaviour](#behaviours), and its starter when it has one |
| `BehaviourCommandsSequence/<Name>.bin` | [A command sequence](#behaviours) |
| `SoundEffect/<Name>.wav`, `SoundEffect/<Language>/<Name>.wav` | [A sound](#sound-effects), a spoken one in its language's folder |
| `CollisionSurface/<Name>.json`, `InstanceTemplate/<Name>.json`, `DefaultParticles/<Name>.json` | The startup chunk's: [JSON entries](#json-entries) |
| `Startup/...`, `Language/...`, `Extras/...` | The disc's own files at their paths on it: [pictures, fonts](#pictures-and-fonts) and texts. A text (`.txt`) is the game's as it is, Latin-1, with `~` for a new line and the characters the fonts draw as buttons. `Startup/Frontend.json` is the menus' sounds, `Startup/Crash.tlm` the save's icon |
| `RawItem/<Name>.bin` | An item of a chunk nothing reads yet, as its bytes. The game has none |
| `CutScene/_<nnn>_<ppp>.cts` | [A recorded cutscene's](#cutscenes) parts, the game's own files at its paths |
| `<Package>/...` | What a project's own packages (a mod's) add, at their assets' paths in TT Lab: `MyMod/GameObject/CRAB.json` |
| `Tables.json` | [What the game keeps in its executable](#the-executables-tables) |
| `Index.json` | [Every entry](#the-index) |

Names are TT Lab's, with `_` for what a file's name can't have. When several different things have one name, the first has it and the others get the level they're from (`Texture/Texture DF14B867_earth_hub_hubd.png`) or a number after it. A name says nothing but where the entry is.

## Links

A link is the path of an entry as a string, `"OGI/Crash.tlm"`, and `null` is no link (the game's 65535, an empty slot). It's the same entry wherever it's read: a link never depends on the level. These are different:

- **A spoken sound** has `{language}` where its folder is: `"SoundEffect/{language}/L01_Cortex_highpath.wav"`. Put the language in, one of `Tables.json`'s `Languages`. Every spoken sound of the game has every language of its release, under the same name. (A mod's needn't, which the manifest's `Warnings` say.)
- **A behaviour** is its graph: `"BehaviourGraph/COM_CRASH_IDLE.bin"`. Where the game has a starter, an object's behaviour slots and trigger messages, an instance's spawn script, a template's starters, it's the `.starter.bin` next to the graph.
- **A pack of a command sequence**, what an object's behaviour slot can have in place of a behaviour, is `{ "Sequence": "BehaviourCommandsSequence/Pickup_Wumpa.bin", "Pack": 570 }`.
- **An element of a level**, an instance a trigger is linked to for one, is `{ "Layout": 0, "ID": 5 }`: the element of that ID in its kind's list of that layout of the same level.
- **A level** is its file: `"Levels/earth/hub/pier.json"`.

Only what scripts and bytecode name by a number has to be looked up, and a number only means something in a level: [its table](#levels) says what it is there.

## Levels

```jsonc
{
  "ID": 2612360241,
  "Name": "beach",
  "Path": "earth/hub/beach",
  "Resources": {
    "Objects":          { "1": "GameObject/REDWUMPA_1.json" /* ... */ },
    "Models":           { "0": "OGI/Crash.tlm" },
    "Behaviours":       { "1": "BehaviourGraph/COM_CRASH_IDLE.bin" },
    "Starters":         { "0": "BehaviourGraph/COM_CRASH_IDLE.starter.bin" },
    "CommandSequences": {},
    "Sounds":           { "20": "SoundEffect/Crate_Bounce.wav",
                          "171": { "English": "SoundEffect/English/L01_Cortex_highpath.wav", "French": "SoundEffect/French/L01_Cortex_highpath.wav" /* ... */ } },
    "CollisionSurfaces": {},
    "Templates":        {},
    "CodeMeshes":       {},
    "Materials":        [ "Material/AC_AC1_lambert11_2C163A31.json" /* ... */ ],
    "Textures":         [ "Texture/AkuAku.png" /* ... */ ],
    "Meshes":           [ "Mesh/00623d5f618a1d58.tlm" /* ... */ ],
    "Other":            [],
    "Skydome":          "Skydome/Earth.tlm",
    "Collision":        "Collision/earth/hub/beach.tlm",
    "DynamicScenery":   null
  },
  "Scenery":    { /* below */ },
  "ChunkLinks": { "ID": 5, "Name": "Chunk Links", "Data": { "Links": [ /* ... */ ] } },
  "Particles":  { "ID": 8, "Name": "Particles", "Data": { /* ... */ } },
  "Layouts": [
    {
      "Layout": 0,
      "Trigger": [ { "ID": 0, "Name": "Trigger 0", "Data": { /* ... */ } } ],
      "ObjectInstance": [ { "ID": 0, "Name": "Instance 0", "Data": { "ObjectId": "GameObject/CHECKPOINTCRATE_10A.json" /* ... */ } } ]
    }
  ]
}
```

**`Resources`** is everything the level uses, by kind: what the game's own chunk files of the level hold, no more and no less. What the game finds by an ID is by its ID, in decimal, and this is the only place an ID leads anywhere, because the game uses IDs again: 3 behaviours, 30 textures, 42 materials and 7 models of the PAL disc are other things in other levels under the same ID. `Starters` have the IDs the game has for them, one before their graph's but for two (3070 starts graph 3053, 3948 graph 3941). `Materials`, `Textures` and `Meshes` are what's drawn with, reached through the models and the scenery, as lists: nothing in the game asks for one by its ID, and what a chunk's files hold that nothing of the level is drawn with isn't in them. `Other` is anything else. A level's own `ID` is TT Lab's (the CRC-32 of its URI), the game's chunks have none.

**The default chunk** (`Levels/default.json`) is what's always there: the global objects (crates, wumpa fruit) with their models, behaviours and sounds, the collision surfaces, the crates' templates, the meshes the game's code finds by their IDs (`CodeMeshes`, the shapes it draws shadows with) and, in `Other`, the default particles. It has no `Scenery`, `ChunkLinks`, `Particles` or `Layouts`, unless a project puts something of them into it. The game loads a level over it and skips what it has already: an ID is the default chunk's when it's in its table, else the level's.

**An element** (`ChunkLinks`, `Particles`, everything in `Layouts`) is its ID, its name and [its data](#json-entries). `ChunkLinks` and `Particles` have the IDs of their items in the chunk's file, 5 and 8. `Layouts` are the level's 8 layouts that have anything, in order. An element's ID is its place among the elements of its kind and layout, which is what the game numbers them by and what scripts call instances by. It has no gaps, also where a mod took something out.

### The scenery

```jsonc
"Scenery": {
  "Fog": 5, "UnusedByte": 0, "TreeDepth": 5,
  "BoundsMin": [ -210.15796, -136.1143, -251.18536 ], "BoundsMax": [ 210.15796, 136.1143, 251.18536 ],
  "Placements": [
    { "Mesh": "Mesh/881918388755ad86.tlm", "Matrix": [ /* 16 */ ], "BoundingBox": [ /* 8 */ ] },
    { "Levels": [ "Mesh/9b3875442dfece5e.tlm", "Mesh/7a897aefbbdf16e5.tlm", "Mesh/57e0941937f382ce.tlm" ],
      "LodType": "SquaredDistances", "MinDrawDistance": 0, "MaxDrawDistance": 90000, "SwitchDistances": [ 6400, 14400, 1641631945 ],
      "Matrix": [ /* 16 */ ], "BoundingBox": [ /* 8 */ ] }
  ],
  "Tree": [
    { "Path": "", "BoundsCenter": [ /* 4 */ ], "BoundsMin": [ /* 4 */ ], "BoundsMax": [ /* 4 */ ], "BoundsHalfSize": [ /* 4 */ ], "Placements": [] },
    { "Path": "06", /* ... */ "Placements": [ 12, 40 ] }
  ],
  "AmbientLights": [], "DirectionalLights": [], "PointLights": [], "SpotLights": [], "LightOrder": []
}
```

- **`Placements`** are the scenery's meshes where they stand, each a `Mesh` or a LOD. A LOD is its meshes from the closest (`Levels`) and the distances of `LodModelData`: the next mesh past each switch distance, one less of them than meshes (what's after is the tools' memory), nothing nearer than the nearest or past the farthest. `Matrix` is row by row for row vectors, its last four numbers the place. `BoundingBox` is the two corners the game has of it, X, Y, Z and W each.
- **`Tree`** is the octree the game draws and collides by, in the game's order: a node, then its children in the order of their octants. `Path` is the octants from the root down, a digit each: bit 0 is X, bit 1 Y, bit 2 Z, a set bit the lower half. `Placements` are the indexes of what's in the node, its meshes first. A node culls by `BoundsMin` and `BoundsMax`, which hold everything under it, and the rest is as the game has it.
- `Fog` is the number of a table of `Tables.json`. The lights have TwinTech's keys (`TwinTech/TwinsanityInterchange/Common/Lights`), `LightOrder` is the order the game lists them in when the file has one, two numbers a light: its place in the list of its kind, and the kind (0 ambient, 1 directional, 2 point, 3 spot).

The level's collision is a [model file](#collisions) of its own, and so is its dynamic scenery (what moves by itself, `null` for a level without any).

## IDs and versions

Links are always right, so a port only meets reused IDs through the tables. Where a level has another picture under a texture's ID than its other levels, everything that draws it is another entry there: the material, the models drawn with it, the objects with those models and the objects that spawn those. Such an entry is named after a level having it (`OGI/Nina_school_rooftop_buschase.tlm`), and the levels' tables and what's placed in them lead to it. So is what the game itself has another thing of under an ID: a model of two other bodies in 12 levels, a material that's drawn otherwise in two. On the PAL disc 9 materials, 7 models and 5 objects are more than one entry.

What only differed between levels because of how the PS2's chunk files are packed is one entry. A level's copy of a startup object lists and holds nothing, the game skips it. The values spawned instances start with (`InstanceStateFlags` and the property lists) are only in the files of the levels whose scripts spawn the object: its entry always has them.

## JSON entries

The root of a JSON entry is its data, with TT Lab's names for the game's values, the ones its inspector shows. A value means what the decomp says it means, and `TT Lab.Core/AssetData/` has them with what's known of each. IDs and TT Lab's URIs are in [`Index.json`](#the-index), not in the entries.

```json
{
  "Type": 1,
  "SubType": 17,
  "Name": "REDWUMPA",
  "ModelSlots": [ { "Ogi": "OGI/RedWumpa.tlm", "Animation": 65535 } ],
  "BehaviourSlots": [ { "Sequence": "BehaviourCommandsSequence/Pickup_Wumpa.bin", "Pack": 570 }, null ],
  "SoundSlots": [ "SoundEffect/Wumpa_Get.wav" ],
  "InstanceStateFlags": 270,
  "FloatProperties": [ 1.0 ],
  "IntProperties": [ 0, 0 ],
  "CommandPack": "CommandPack/2d18949a1b187f9f.bin"
}
```

| Kind | Its data |
|---|---|
| Game object | `AssetData/Code/GameObjectData.cs`, its slots in `AssetData/Code/Object/BehaviourSlotEvents.cs`. `CommandPack` is its commands' entry, `null` for none. A model slot's `Animation` is the ID of one of the OGI's animations, 65535 for none |
| Material | `AssetData/Graphics/MaterialData.cs`, `Shaders/LabShader.cs`. The shaders are in the order the game draws them, `TextureId` is the texture's link |
| Object instance, trigger, camera, position, path, AI position, AI path | `AssetData/Instance/ObjectInstanceData.cs`, `TriggerData.cs`, `CameraData.cs`, `PositionData.cs`, `PathData.cs`, `AiPositionData.cs`, `AiPathData.cs` |
| Chunk links, particles | `AssetData/Instance/ChunkLinksData.cs`, `ParticleData.cs`. A loading hull (`Hulls`) is its `Source`, what the game has of it with its planes; `Placement`, `Vertexes` and `Faces` are the same for TT Lab's editor |
| Collision surface, instance template, default particles | `AssetData/Instance/CollisionSurfaceData.cs`, `InstanceTemplateData.cs`, `DefaultParticleData.cs` |

Enums and flags are their numbers (`TwinTech/TwinsanityInterchange/Enumerations/Enums.cs`), but for a LOD's `LodType`, which is its name. Lists of bytes are base64. Vectors are `{"X", "Y", "Z"}` and `"W"` where they have one, matrices `{"Column1" ... "Column4"}`. A value of memory the game never reads can be a float JSON has no number for, written as the string `"NaN"`: 15 of them in the retail data, all in cameras' unread values. Shaders keep their vectors (`LeftoverVector`, `ShaderColor`, `UvScroll`) as the bits of their floats, words, so leftovers that are no float stay exact. Rotations of instances, triggers and cameras are degrees about X, then Y, then Z, and a trigger's `GameRotation` is the game's quaternion.

A camera's `CameraLookAt` (the point it looks at) and `CameraPositioning` (where it stands) are `null` or a camera subtype, worked out from where the player is. `Type` tells which:

```json
"CameraLookAt": { "Type": "CameraPoint", "Point": { "X": 0.0, "Y": 0.0, "Z": 0.0, "W": 0.0 }, "Follow": 1, "FollowRate": 0.0, "Offset": 0.0 }
```

Its other keys are that class's, in `TwinTech/TwinsanityInterchange/Common/CameraSubtypes/`, which says what they do:

| Type | What it gives |
|---|---|
| `CameraPoint`, `CameraPoint2` | A point, or a share of the way or a distance from the target to it |
| `CameraLine`, `CameraLine2` | A point on a line, the player's nearest or by the player's distance along it |
| `CameraPath` | A point on a path, the AI paths' spline |
| `CameraSpline` | A point on a spline of samples |
| `CameraZone` | Where the player is in one flat box is where the camera goes in another |
| `BossCamera` | A point around an arena, by the player's direction from its middle. The game's are all `CameraPositioning` |
| `OrbitCamera`, `SplineArmCamera` | Nothing of the game's has them, the game's own read of them takes almost nothing. They can only come from a mod |

## Models

`.tlm` files are TT Lab's, written down in [TLM.md](TT%20Lab/BlenderTools/TLM.md): a JSON tree of nodes with the arrays in binary after it. The contents are TT Lab's exactly, with these in other words:

- A material (`materials`) is `{ "uri": "Material/Crash_fur.json", "name": "Crash_fur" }`, `uri` a link and `name` the entry's. What TT Lab keeps of Blender is left out.
- A collision's `surfaces` are links to `CollisionSurface/...` entries.
- A scenery is no model: its meshes are models of their own, each what TT Lab's file of a mesh is (`asset.type` `Mesh`).

An OGI has its animations in it, a game object's `ModelSlots` pair an OGI with the ID of one of them.

### Collisions

A collision's root is TT Lab's (TLM.md's `collision`: the triangles of every surface, to draw or edit) with `tree` in it, what the game finds triangles by, as arrays:

| Key | Type | What it is |
|---|---|---|
| `min`, `max` | f32, 3 a node | The node's box |
| `first_child`, `second_child` | i32, 1 a node | The indexes of the node's children. A leaf has `~group` in both |
| `group_first`, `group_count` | u32, 1 a group | A leaf's run of `triangles` |
| `vertexes` | f32, 3 a vertex | |
| `triangles` | u32, 3 a triangle | Every triangle's vertexes, in the tree's order |
| `surfaces` | u32, 1 a triangle | The place of its surface in the root's `surfaces` |

Node 0 is the root. It's the tree TT Lab builds for the game, balanced like the game's own (leaves of 30 triangles or fewer).

## Behaviours

Scripts are the game's bytecode, what the game's files have, so AgentLab in the port reads them as they are. They're compiled by TT Lab's own build, so they're right for a mod too, and references (IDs of objects, behaviours, sounds) are what a build writes: the level's table says what they are there.

| Entry | The bytes of | The game reads it with |
|---|---|---|
| `BehaviourGraph/<Name>.bin` | The graph item | `ScriptGraph::Read` (`ReadMainScript`) |
| `BehaviourGraph/<Name>.starter.bin` | Its starter, the assigners that run the graph on its own. A graph only scripts run has none | `ScriptStarter::Read` (`ReadHeaderScript`) |
| `BehaviourCommandsSequence/<Name>.bin` | The sequence: its kind, slot, packs and command | `CodeModel::Read` (`ReadCodeModel`) |
| `CommandPack/<hash>.bin` | An object's command pack | `ReadScriptPack` (`LoadScriptPack`) |

Nothing has a header of the converter's: the first byte of an entry is the first byte the reader reads. Values the game never reads (arguments of commands a flag says aren't used, the tools' leftovers) are the same in every level rather than what each retail chunk had: a command's bits the game never reads are the tools' `0xCD` fill, and arguments a flag says aren't used are one retail copy's. Every other byte is the game's: on the PAL disc every graph, sequence and object's pack is a retail copy's script but for 28 graphs of none, whose conditions 572 lose a bit the game never reads.

One copy stands for all levels, the way TT Lab has scripts. The tools wrote a few scripts with memory nothing had filled in values the game does read, so 77 of the PAL disc's scripts aren't the same bits in every chunk file: where they differ is never anything a script's author wrote.

## Sound effects

A `.wav` is 16 bit PCM at the rate the game plays it at, mono or stereo. (The game's rates are steps of 48000 / 4096 Hz, the files have the usual rate next to them: 22050 for 22042.97.) A loop is a `smpl` chunk: a loop's end is the last sample played.

## Pictures and fonts

The disc's pictures (PSM), fonts (PSF) and single textures (PTC) are one PNG and one JSON of the same name each, whatever textures the game splits them into, and they're drawn with one material:

```jsonc
// Language/Loading/Loading3.json
{
  "Picture": "Language/Loading/Loading3.png", "Width": 512, "Height": 512,
  "Material": { "Name": "...", "RenderBucket": 24, "Shaders": [ { "ShaderType": 13, "TextureId": "Language/Loading/Loading3.png" /* ... */ } ] }
}
```

`Material` is a material like the entries of `Material/`, its texture the picture itself. The game's parts have a material each, which only differ in what the game doesn't read with the settings they have, so the first one's is all of them's.

- **A picture**, the legal, loading, game over and credits screens, the gallery, the level titles, is the whole thing the right way up.
- **Icons** (`Startup/Icons.json`) are the HUD's 40 icons on a sheet. `Parts` has them in the order the game numbers them, `{ "Name": "1up-crash", "X": 0, "Y": 0, "Width": 64, "Height": 64 }`, the rectangle in the PNG's pixels from its top left. An icon's edges go on 4 pixels around it, so drawing it with filtering takes nothing of its neighbours (not past the sheet's own edge, where there are none).
- **A font** (`Startup/Fonts/Crash_Euro.json`) has its pages side by side, the right way up, and where each character's glyph is:

```jsonc
{
  "Picture": "Startup/Fonts/Crash_Euro.png", "Width": 400, "Height": 256, "Material": { /* ... */ },
  "FirstCharacter": 32,
  "Characters": [ { "X": 0.0, "Y": 1.0, "Width": 16.0, "Height": 39.0 }, { "X": 178.0, "Y": 1.0, "Width": 11.0, "Height": 39.0 }, null ]
}
```

A character is at its code less `FirstCharacter`, `null` when the font has no glyph for it. Its box is in the PNG's pixels from the top left. (The game's boxes are from the middle of their first texel, in sixteenths of one, on pages that are upside down.)

- **The decal** (`Startup/Decal.json`) is the way up the game has it, which the decals' rectangles in the default particles go by.

## The executable's tables

`Tables.json` has what assets and scripts refer to by a number and the game keeps in its executable. A table that isn't found in an executable is left out, which the manifest's `Warnings` say. A project converted without the game's disc files has no `Tables.json`.

| Key | What it is |
|---|---|
| `Format` | 2, the number in `manifest.json` |
| `Fog` | 8 tables of 256 colors `[R, G, B, A]`, by a scenery's `Fog`. Entry `i` is for the depths with `i` in their bits 8 to 15 of a 24 bit depth below 65536 (nothing nearer is fogged): a pixel becomes `(pixel - color) * A / 128 + color`, so 128 leaves it as it is |
| `Movies` | By the number scripts play a video by: `File` (in `FMV/`), `Widescreen`, `AudioStreams` (1 for every language, else one for each by its number), `Width`, `Height` |
| `LevelTitles` | By the area play is in (what scripts' `SetPlayArea` sets): the title the pause menu shows, `Picture` with `{language}` |
| `ScreenPictures` | By the game's number of the screen: what it's for (`Use`) and its `Picture`. One of the three loading screens is picked at random, the gallery's two draw the picture the gallery is at |
| `Languages` | The languages by the game's numbers, the names `{language}` stands for and the voices' banks have |

## The index

`Index.json` has every entry of the package but itself and `Tables.json`, for tools (the ModManager goes by it) and for finding what a thing is in TT Lab:

```jsonc
{
  "Format": 2,
  "Release": "ps2-pal-1.01",
  "Entries": {
    "OGI/Crash.tlm": {
      "Kind": "OGI",
      "Hash": "dc741867...", "Size": 7916164,   // the SHA-256 of its bytes and how many they are, whether or not they're deflated
      "IDs": [ 0 ],                             // the game's IDs of it, when it has any
      "Uris": { "res://PS2/OGI/Crash": [] },    // the TT Lab assets it is, in which levels when it's only theirs
      "Levels": [ "altearth/core/afttreas" ]    // the levels using it
    }
  },
  "Levels": { "earth/hub/beach": { "Hash": "...", "Size": 231092, "Uri": "res://PS2/levels/earth/hub/beach/beach" } }
}
```

`Kind` is the entry's folder for the game's, and `Starter`, `CommandPack`, `DiscFile` and `Cutscene` for what those are (a cutscene's `IDs` its number). Starters and skies have no IDs here: a level's table has its starters' by theirs, and nothing finds a sky by one. `Levels` are the levels with the entry in their own table, or reached through it: what's the default chunk's is every level's, and only `default` is listed for it.

## Audio

`Audio/audio.json` has every bank's every index, which is what the game plays a track by:

```json
{
  "Format": 2,
  "Banks": {
    "Music": {
      "BlockSize": 65536,
      "Tracks": [
        { "Index": 0, "Kind": "Mono", "File": "Audio/Music/000 undefined.wav", "Name": "undefined", "SampleRate": 32000, "Channels": 1, "Loop": null, "StreamValue": 0 },
        { "Index": 7, "Kind": "Interleaved", "File": "Audio/Music/007.wav", "Name": null, "SampleRate": 32000, "Channels": 2, "Loop": null, "StreamValue": 64912 },
        { "Index": 11, "Kind": "InVoiceBank", "File": null, "Name": null, "SampleRate": null, "Channels": null, "Loop": null, "StreamValue": 0 }
      ]
    }
  }
}
```

The banks are `Music` and one per language of the disc (`manifest.json`'s `Languages`: `English`, `French`, `German`, `Italian` and `Spanish` on the PAL disc, `American` on the NTSC ones), each with the same 143 indexes. The game plays a track of the music bank, and when that entry's `Kind` is `InVoiceBank` the same index of the language's bank instead (`StartTrack`). That's why those entries have no file. Files are 16 bit PCM WAV at the bank's rates, named `<index:000>[ <name>].wav`, a mono track's name is the one in its bank.

Records of one bank that are the same samples share a file: every `undefined` entry is the one placeholder record the banks have at the indexes they don't use, so `File` is the first index's for all of them. `Loop` is `{"Start", "Length"}` in samples when the track's ADPCM flags have a loop, which the file's `smpl` chunk has too. None of the retail tracks has one: the game loops a track by the `loops` bit of the request playing it, from its start. `StreamValue` is where an interleaved track's data ends in its last block in bytes, which the WAV already ends at, kept for reference. Sound effects aren't here, they're the package's.

## Cutscenes

A recorded cutscene (the decomp's video controller, `cutscenereader.cpp`) is its parts' files as a build writes them, at the game's paths: `CutScene/_<nnn>_<ppp>.cts`, `nnn` its number and `ppp` the part, both in three digits, every part but the last 150 frames long (25 a second) and the last fewer (a cutscene of whole parts gets a frame more). Nothing has a header of the converter's: they're the bytes the game reads, its instance tracks (a model slot of the queuing object each, its position, turn and visibility a frame at a time, the joints' and blend shapes' animation data played 150 frames at 25 a second whatever the part's length), the camera's shots and cuts, no sound or emitter tracks. Positions are in the space of the instance that queued the cutscene, turns and the field of view in radians.

A script queues a cutscene with `QueueObjectVideo`'s word, which the port reads the way the game TT Lab patches does: with bit 24 set (what TT Lab's compiler writes) bits 0-9 are the number, 10-19 the music bank's track, bit 20 no music, 21 the track loops, 22 it plays on after the end and 23 the level's music is paused meanwhile (faded out and back in) rather than played on quietly; without bit 24 the whole word is the number, track 1, faded out at the end, as the retail game has it. A cutscene starts once its first part is read and its track is prepared (none: at once). Numbers are the PS2 version's, every cutscene of the project's packages the lowest free one by its URI, an unpacked one keeping its own.

## Videos

`FMV/` has the disc's videos under the same paths, MP4 of H.264 video and AAC audio (`FMV/H01_A.mp4`, `FMV/BONUS/BONUS1.mp4`). The names are in upper case, the way the discs have them, whatever case a folder of the disc's files had: only the extension is in lower case. The picture is the PSS's size at its frame rate, and it isn't always square pixels: 512x288 is the widescreen story, the others go on a 4:3 screen as the game's `g_Movies` table (`Tables.json`'s `Movies`) has them.

A video has an audio stream per dub, in the PSS's order, so the picture is stored once. The PAL disc's story videos have five, one per language, and the game picks by the language's number (`GameController::PlayMovie`: `audioChannels == 1 ? 0 : g_CurrentLanguage`): stream `i` is `Tables.json`'s `Languages[i]`, on the PAL disc English, French, German, Spanish and Italian. Every other video (the logos, attract, the bonus videos, the ending, and all of the NTSC discs') has one stream for every language.

## Mods

`Mods.zip` is what the installed mods change of the game, written into the folder by TT Lab ModManager (its PC port target) and replaced by every install. The mods are put together there, in their load order, the way they are for the PS2: a port only loads the result. It's a ZIP file like `Resources.zip` with:

- the entries the mods change, at their paths, and the ones they add: a mod's own assets are under its packages' folders, what a mod changes of the game's assets in some levels alone is under `Mods/`,
- `Levels/<path>.json`, the whole file of every level that's changed or new,
- `mod.json`:

```jsonc
{
  "Format": 2,
  "Release": "ps2-pal-1.01",
  "Base": "a0d770a8...",                                                  // the Index.json it was made over: the manifest's Package.Index
  "Mods": [ { "Id": "me.gold", "Name": "Gold crabs", "Version": "1.0.0" } ],  // in their load order
  "LeftOut": [ "Gold crabs's engine changes: the PC port has its own code" ],
  "Entries": { /* its entries, as Index.json has them */ },
  "Levels": { /* its levels, as Index.json has them */ }
}
```

To load it, check `Format` and that `Base` is the folder's: the game converted again can be another package, which the mods have to be installed over again. Then an entry of `Mods.zip` goes before the one of its path in `Resources.zip` and a level's file in it before the one in `Levels/`. Links don't change, they're the same paths in both. `LeftOut` is what of the mods isn't in it, a line each for the player: engine changes, what plugins do to the PS2's files and assets only a plugin knows.

Mods go over the game itself. A folder converted from a project has that project's changes in its package and the ModManager refuses it.

## The manifest

`manifest.json` is the last file written. A folder without it is a conversion that didn't finish or was cancelled, and it says what the folder has, whichever conversion made it:

```json
{
  "Format": 2,
  "Converter": "2.0.0",
  "Source": { "Kind": "disc", "ReleaseId": "ps2-pal-1.01", "ReleaseName": "PS2 PAL 1.01" },
  "Package": { "File": "Resources.zip", "Index": "a0d770a8...", "Source": { "Kind": "disc", "ReleaseId": "ps2-pal-1.01", "ReleaseName": "PS2 PAL 1.01" } },
  "Languages": [ "English", "French", "German", "Italian", "Spanish" ],
  "Counts": { "BehaviourGraph": 1841, "GameObject": 568, "Level": 135, "Texture": 1461 },
  "Steps": {
    "Assets": { "State": "Done", "Message": "19115 entries, 135 levels", "Count": 19115 },
    "Music":  { "State": "Done", "Message": "410 tracks of 6 banks", "Count": 410 },
    "Videos": { "State": "Failed", "Message": "twinpss isn't there", "Count": 0 }
  },
  "Warnings": [],
  "Folders": [ "Audio", "FMV", "Levels", "Resources.zip" ]
}
```

`Package.Index` is the SHA-256 of `Index.json`'s bytes, which is what a mod package says it was made over. `Package.Source` is what the package was made of, `Source` what the folder's last conversion was of: they differ where that one left out the assets. `Source` of a project has its `Project` name too, and the release it was made from. A step is `Done`, `Skipped` or `Failed`, and what failed is named under its `Problems`: the other steps' files are fine. Reading a folder, check `Format` first.

A conversion can leave steps out of what it runs. A step left out keeps its files and its entry here as they were, `Failed` included, and leaving out the assets keeps `Package`, `Counts` and `Warnings`, leaving out the music keeps `Languages`. So `Skipped` means the folder has nothing of the step, and every step's files are of the release in `Source`: a conversion of another release or format refuses to leave out a step that has files. A step that didn't finish can't be left out either, the conversion refuses until it runs again.

`Folders` is what's the converter's at the top of the folder, the only names a later conversion takes out. Anything else there (`Mods.zip` too) isn't the converter's and stays.

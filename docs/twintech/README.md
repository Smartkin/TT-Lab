# TwinTech

TwinTech is the library that reads and writes Crash Twinsanity's binary files, for the PS2 and the Xbox versions, and that
compiles and decompiles the game's behaviour scripts (AgentLab). Everything TT Lab knows about the game's files goes through it:
unpacking a disc turns its items into TT Lab assets, and building turns the assets back into TwinTech items and writes them. Read
this page before you touch anything under [`TwinTech/`](../../TwinTech/), or when you need to know how a game item gets from a file
into TT Lab and back.

What the game *does* with each value is in the [game reference](../game-reference/README.md). This page and the other `twintech/`
pages describe the library's code.

## Where in the code

| Path | What it holds |
|---|---|
| [`TwinTech.csproj`](../../TwinTech/TwinTech.csproj) | The project. Root namespace `Twinsanity`, assembly `TwinTech`, .NET 8, **C# 11**, nullable off, XML documentation generated. |
| [`TwinsanityInterchange/Interfaces/`](../../TwinTech/TwinsanityInterchange/Interfaces/) | `ITwinSerializable`, `ITwinItem`, `ITwinSection`, and under `Items/` the platform-agnostic `ITwin*` item interfaces. |
| [`TwinsanityInterchange/Implementations/Base/`](../../TwinTech/TwinsanityInterchange/Implementations/Base/) | `BaseTwinItem` (an item kept as raw bytes) and `BaseTwinSection` (a container of items). |
| [`TwinsanityInterchange/Implementations/PS2/`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/) | The PS2 classes (`PS2Any*`, `PS2*`): chunk roots, sections, items, sub items, the archives (`Archives/`). |
| [`TwinsanityInterchange/Implementations/Xbox/`](../../TwinTech/TwinsanityInterchange/Implementations/Xbox/) | The Xbox classes (`XboxAny*`, `Xbox*`), most of them subclasses of the PS2 ones. |
| [`TwinsanityInterchange/Common/`](../../TwinTech/TwinsanityInterchange/Common/) | Structures shared by items and by both versions: vectors, matrices, `TwinTrigger`, shaders, joints, camera subtypes, lights, particles, cutscenes, AgentLab's bytecode parts... |
| [`TwinsanityInterchange/Enumerations/`](../../TwinTech/TwinsanityInterchange/Enumerations/) | `Constants` (section and item IDs, sizes), `Enums` (game flags and enums), `DefaultHashes` (retail asset names by ID). |
| [`PS2Hardware/`](../../TwinTech/PS2Hardware/) | VIF, GIF and DMA packets: the PS2 model and texture data. See [ps2-hardware.md](ps2-hardware.md). |
| [`Libraries/`](../../TwinTech/Libraries/) | ADPCM, swizzling, hashing, palette quantization, DXT5, WAV files, byte-per-character text, embedded files. See [libraries.md](libraries.md). |
| [`AgentLab/`](../../TwinTech/AgentLab/) | The behaviour script language: lexer, parser, compiler, decompiler, completion, syntax model, edits. See [agentlab.md](agentlab.md) and [agentlab-compiler.md](agentlab-compiler.md). |
| [`AgentLabDefsPS2.json`](../../TwinTech/AgentLabDefsPS2.json), [`AgentLabDefsXbox.json`](../../TwinTech/AgentLabDefsXbox.json), [`AgentLabSync.py`](../../TwinTech/AgentLabSync.py), [`LabActionGenerator.py`](../../TwinTech/LabActionGenerator.py) | The command and condition definitions and the scripts that generate them. See [agentlab-compiler.md](agentlab-compiler.md#the-definitions). |
| [`TextureDescriptionHelper.json`](../../TwinTech/TextureDescriptionHelper.json) | The GS memory layouts the game's tools gave palette textures of each size. |

TT Lab's side of the bridge (asset data importing items and exporting them) is in `TT Lab.Core`: the factories
[`ITwinItemFactory`](../../TT%20Lab.Core/Assets/Factory/ITwinItemFactory.cs),
[`PS2ItemFactory`](../../TT%20Lab.Core/Assets/Factory/PS2ItemFactory.cs) and
[`XboxItemFactory`](../../TT%20Lab.Core/Assets/Factory/XboxItemFactory.cs). See [../core/assets.md](../core/assets.md) and
[../core/building.md](../core/building.md).

## Items and sections

Every piece of a game file is an item. The contracts are in `Interfaces/`:

| Interface | Members | Meaning |
|---|---|---|
| [`ITwinSerializable`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinSerializable.cs) | `Read(BinaryReader, Int32 length)`, `Write(BinaryWriter)`, `Compile()`, `GetLength()` | Anything with a binary form. Common structures implement only this. |
| [`ITwinItem`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinItem.cs) | `GetID`/`SetID`, `GetName`, `GetHash`/`ComputeHash`, root and parent, lazy loading flags | An item a section keeps under an ID. |
| [`ITwinSection`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinSection.cs) | `GetItem(index)`, `GetItem<T>(id)`, `ContainsItem`, `AddItem`, `RemoveItem<T>`, `GetItemsAmount`, `GetContentLength` | An item holding other items. |

`Read` receives the length of the item's bytes, as its section's record says. `Compile()` works out values that depend on other
values before writing (for example behaviour starters' IDs, see [agentlab-compiler.md](agentlab-compiler.md#starters-and-ids)).
`GetLength()` must return exactly the number of bytes `Write` emits: a section writes its records (offset, size, ID) from the
children's `GetLength()` before it writes the children, so a wrong length shifts every item after it.

### The section format

[`BaseTwinSection`](../../TwinTech/TwinsanityInterchange/Implementations/Base/BaseTwinSection.cs) reads and writes every
container the same way:

| Bytes | Content |
|---|---|
| 4 | Magic: `GetMagicNumber()` in the low half (1 by default, 3 for the sections of graphics items: textures, materials, models...), the version (1) in the high half. A version of 2 or more, or another magic, is refused. |
| 4 | Item count. |
| 4 | Content length (the sum of the items' lengths). |
| 12 per item | [`Record`](../../TwinTech/TwinsanityInterchange/Common/Record.cs): `Offset` (from the section's start), `Size`, `ItemId`. |
| ... | The items' bytes, in record order. |
| rest | `extraData`: whatever follows the items (for example the PS2 sounds' samples). |

A section of length 0 reads as "skipped" and writes nothing.

When it reads, a section looks up each record's ID in its `idToClassDictionary` (through `ProcessId`, which the behaviours
section overrides to `id % 2`: even IDs are starters, odd IDs graphs) and creates that class; an ID it doesn't map becomes its
`defaultType`, a raw [`BaseTwinItem`](../../TwinTech/TwinsanityInterchange/Implementations/Base/BaseTwinItem.cs) unless the
section says otherwise. A raw item writes back exactly the bytes it read, so an unknown item survives a round trip untouched.

```mermaid
flowchart TD
    RM2["PS2AnyTwinsanityRM2 (chunk .rm2)"] --> G["10..11: code and graphics sections"]
    RM2 --> L["0..7: eight layout sections (PS2AnyLayoutSection)"]
    RM2 --> P["8: particle data"]
    RM2 --> C["9: collision data"]
    L --> LS["templates, AI positions, AI paths, positions, paths, surfaces, instances, triggers, cameras"]
    G --> Code["PS2AnyCodeSection: objects, behaviours, animations, OGIs, command sequences, sounds and 6 languages' sounds"]
    G --> Gfx["PS2AnyGraphicsSection: textures, materials, models, rigid models, skins, blend skins, meshes, LODs, skydomes"]
    SM2["PS2AnyTwinsanitySM2 (chunk .sm2)"] --> S0["0: scenery"]
    SM2 --> S4["4: dynamic scenery"]
    SM2 --> S5["5: chunk links"]
    SM2 --> S6["6: graphics section"]
```

The IDs of each level are constants in
[`Constants`](../../TwinTech/TwinsanityInterchange/Enumerations/Constants.cs) (`LEVEL_CODE_SECTION`, `CODE_BEHAVIOURS_SECTION`,
`LAYOUT_TRIGGERS_SECTION`, `GRAPHICS_TEXTURES_SECTION`, `SCENERY_LINK_ITEM`, ...). The file layout itself is described in
[../game-reference/files-and-chunks.md](../game-reference/files-and-chunks.md).

Sections put their children in a fixed order before writing (`PreprocessWrite`, called for every nested section by the root's
`PrepareWrite`): the code and layout sections sort their subsections' items by ascending ID, the graphics section by descending
ID. The game numbers some elements by the order it reads them, which is why the build gives layout elements their IDs from their
places (see [../core/ids.md](../core/ids.md)).

### File roots

| Class | File |
|---|---|
| [`PS2AnyTwinsanityRM2`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2AnyTwinsanityRM2.cs), `XboxAnyTwinsanityRMX` | A chunk's resources (`.rm2`, `.rmx`). |
| [`PS2AnyTwinsanitySM2`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2AnyTwinsanitySM2.cs), `XboxAnyTwinsanitySMX` | A chunk's scenery (`.sm2`, `.smx`). |
| [`PS2Default`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2Default.cs), `XboxDefault` | The default chunk (`Startup\Default.rm2`): an RM2 whose particle item is the default particle data (with the decals) and whose item 9 is a section. |
| [`PS2Frontend`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2Frontend.cs), `XboxFrontend` | The front end's sounds, a sounds section. |
| [`PS2PSF`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2PSF.cs), [`PS2PSM`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2PSM.cs), [`PS2PTC`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2PTC.cs) and the Xbox ones | Fonts, tiled pictures and their pieces (a texture and a material). |
| [`PS2SaveIcon`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2SaveIcon.cs) | The memory card icon `Startup\Crash.ico`. |
| [`PS2BD`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/PS2BD.cs), `PS2BH` | The PS2 archive (`Crash6\Crash.BD` and its header `Crash.BH`). |
| [`PS2MH`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/PS2MH.cs), [`PS2MB`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/PS2MB.cs), [`MusicBank`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/MusicBank.cs) | Music banks (`.mh` header, `.mb` samples). `MusicBank` reads a bank a track at a time, never the whole file. |
| [`TwinCutscene`](../../TwinTech/TwinsanityInterchange/Common/Cutscenes/TwinCutscene.cs) | A recorded cutscene part, `CutScene\_nnn_ppp.cts`. See [../game-reference/cutscenes.md](../game-reference/cutscenes.md). |

TT Lab picks the root class by file name (`Project.ReadChunk` in
[`Project.cs`](../../TT%20Lab.Core/Project/Project.cs): `default.rm2` is a `PS2Default`, another `.rm2` an RM2, else an SM2).

## PS2 and Xbox classes

`Interfaces/Items/**` declares what an item is, independent of the version: `ITwinTrigger`, `ITwinTexture`, `ITwinBehaviourGraph`,
`ITwinScenery` and so on, grouped like the files (`Graphics/`, `RM/Code`, `RM/Layout`, `SM/`, `SubItems/`). TT Lab only talks to
these interfaces.

- `Implementations/PS2/**` implements them for the PS2. `PS2Any*` means "any PS2 release": PAL 1.01 and NTSC 1.00 and 2.00 share
  the formats.
- `Implementations/Xbox/**` implements them for the Xbox. Most Xbox items subclass the PS2 ones and override what differs (the
  instances, triggers, cameras, objects, OGIs, materials, sceneries, links, particles...). The ones whose bytes are entirely
  different derive from `BaseTwinItem` directly: `XboxAnyModel`, `XboxAnySkin`, `XboxAnyBlendSkin`, `XboxAnyTexture`,
  `XboxAnySound`, `XboxPSF`, `XboxPSM`, `XboxPTC`.
- The PS2 classes have virtual hooks for the Xbox's subclasses. The behaviour classes only swap the command table: the Xbox's
  `XboxBehaviourGraph.GetAgentLabDefs()` reads `AgentLabDefsXbox.json`, `XboxBehaviourCommand` overrides `Defs` and `GetSize`
  (some commands take more arguments on the Xbox), and the `Create*` hooks (`CreateState`, `CreateStateBody`, `CreateCommand`,
  `CreatePack`, `CreateNext`) make Xbox objects of the parts.
- TT Lab's [`XboxItemFactory`](../../TT%20Lab.Core/Assets/Factory/XboxItemFactory.cs) extends `PS2ItemFactory` the same way: its
  `Create<T>()` and `CreateSection<T>()` map each PS2 type to its Xbox class, and it overrides the generators of the items that
  differ (models, skins, blend skins, sounds, textures, fonts, PTCs, PSMs, the front end).

What differs on the Xbox:

| Item | Xbox format |
|---|---|
| Models, skins, blend skins | Plain vertexes drawn as triangle strips, one strip per group (`XboxSubModel`, `XboxSubSkin`, `XboxBlendSkinModel`, `XboxSkinnedGeometry`). Normals are packed 11:11:10 signed fractions. A skinned vertex refers to up to 3 joints of its strip's palette by vertex shader register (16 + 4 per palette slot). Unused slots hold leftovers of the tools' memory (registers past the palette, weights near 0): they are kept for writing, and read as joint 0 with no weight like the PS2's. [`ITwinStripGroups`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/SubItems/ITwinStripGroups.cs) marks Xbox geometry (`JointPalettes`, `Normals`). |
| Strips' facing | The Xbox's tools joined strips without keeping their triangles facing one way. The game draws them without culling. |
| Textures | DXT5 with only the largest level (level textures) or plain BGRA (menus, fonts). The first header word is the length of the PS2 texture they were made from, which textures inside PTC files work their length out from. See [../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md). |
| Fonts | Every character's box as fractions of its page. |
| Sounds | 16 bit PCM, no loops. |
| Behaviour commands | 9 commands have other words than the PS2's. See [agentlab-compiler.md](agentlab-compiler.md#the-xbox-commands). |
| Header bits | Unknown bits (dynamic scenery, trigger behaviours, the order of a scenery's lights) are kept as read; several only the Xbox sets. |

Every file of the Xbox disc that TwinTech knows reads and writes back byte-identical. `XboxFormatTests` covers each quirk above
with made-up data.

## Common, Enumerations and names

- [`Common/`](../../TwinTech/TwinsanityInterchange/Common/) holds `ITwinSerializable` structures used by several items:
  `Vector2/3/4`, `Matrix4`, `Color`, `TwinTrigger`, `TwinShader`, `TwinJoint`, `TwinExitPoint`, `TwinChunkLink`,
  `TwinCollisionHull`, `TwinContactMessage`, `TwinTextureLeftovers`, `TwinSkinCompression`, the archive records (`BDRecord`,
  `BHRecord`, `MBRecord`, `MHRecord`) and folders of related structures: `AgentLab/` (the bytecode's starters, assigners,
  conditions, control packets, tagged values, `AgentLabDefs`), `Animation/`, `CameraSubtypes/`, `Collision/`, `Cutscenes/`,
  `DynamicScenery/`, `Lights/`, `Particles/`, `ScenerySubtypes/`, `ShaderAnimation/`.
- [`Enums`](../../TwinTech/TwinsanityInterchange/Enumerations/Enums.cs) holds the game's flags and enums (`InstanceState`,
  `TriggerFlags`, `TriggerActivatorObjects`, `AppliedShaders`, `AiPositionFlags`, `AiPathFlags`, `SurfaceCollisionFlags`,
  `ContactKinds`, `SurfaceType`, `LodType`, `Layouts`).
- [`DefaultHashes`](../../TwinTech/TwinsanityInterchange/Enumerations/DefaultHashes.cs) holds twinsanity-editor's names of retail
  assets by ID (skydomes, instance templates, OGIs, sounds, command sequences, textures, animations), with folders like
  `Crates/` grouping them. Unpacking names assets after them.

**Naming rule.** Names and descriptions follow what the decompilation (`twinsanity-reversed`, its `include/game/*.h`) found a
value does. Values the decompilation shows are never read keep `Unused*` or `Leftover*` names. When you learn what a value does,
rename it after that (inside a major version, TT Lab captions the old name in the inspector instead, see
[../editor/inspector.md](../editor/inspector.md)).

## Rules and pitfalls

- **C# 11.** TwinTech's `LangVersion` is 11: no collection expressions (`[]`), no primary constructors on classes. Nullable
  reference types are off. TT Lab's projects use the latest C# and nullable, don't copy their idioms into TwinTech.
- **Byte-exactness.** Every retail item reads and writes back byte-identical. When a format holds values nothing computes (the
  tools' memory, padding, leftover bits), keep them in a property and write them back as read. New items made by TT Lab get the
  values the game's own items have. Tests check round trips with made-up data, never game data.
- **`GetLength()` matches `Write`.** Compute the length from the same fields `Write` uses, including padding and optional
  blocks.
- **Names are a byte per character.** Every item name, chunk link path and archive record path goes through
  [`GameText`](../../TwinTech/Libraries/GameText.cs) (see [libraries.md](libraries.md#gametext)); never use the reader's or
  writer's encoding for game text.
- **Hashes.** `ComputeHash` hashes an item's bytes and then its ID together (SHA-256, through `Hasher`), so two items of the same
  content and different IDs have different hashes. Unpacking uses hashes to tell variants of an ID apart. Some items' hashes
  don't cover everything (a sound's samples are in the section's extra data).
- **Embedded definitions.** The `.lab` files, both `AgentLabDefs*.json` and `TextureDescriptionHelper.json` are embedded
  resources named by their file name and read through `EmbeddedFiles.ReadText`. Programs using TwinTech need nothing next to
  them. TT Lab is published as a single file, so never read anything by an assembly's `Location`
  (`EnableSingleFileAnalyzer` warns).
- **XML docs.** The project generates documentation: public interfaces in TwinTech get `///` comments, unlike most of TT Lab.

## Extending it

To support a new item kind:

1. Declare its interface under `Interfaces/Items/...` (`ITwinX : ITwinItem`), with properties named after what the game does.
2. Implement `PS2AnyX : BaseTwinItem, ITwinX` (`Read`, `Write`, `GetLength`, optionally `Compile`), keeping every byte you don't
   understand.
3. Map its ID in the section that holds it (`idToClassDictionary.Add(Constants.X, typeof(PS2AnyX))`), adding a constant if
   needed.
4. For the Xbox: a subclass of the PS2 class that overrides what differs, or a class of its own, mapped in the Xbox section, and
   in `XboxItemFactory`'s type map.
5. Add a factory method to `ITwinItemFactory`/`PS2ItemFactory` for TT Lab's build, and the asset side (see
   [../core/assets.md](../core/assets.md)).
6. Add a test in `TT Lab.Core.Tests/TwinTech/` that writes made-up data, reads it back and compares the bytes.

## Tests

The TwinTech tests live in [`TT Lab.Core.Tests/TwinTech/`](../../TT%20Lab.Core.Tests/TwinTech/). The format ones:
`XboxFormatTests`, `TextureTests`, `VifCodecTests`, `PacketLimitTests`, `SoundSectionTests`, `AdpcmTests`, `ArchiveFormatTests`,
`MusicBankTests`, `GameTextTests`, `HasherTests`, `SaveIconFormatTests`, `AnimationFormatTests`, `CutsceneFormatTests`,
`CutsceneWordTests`, `ParticleFormatTests`, `CameraSubtypeTests`, `CollisionHullTests`, `CollisionSurfaceTests`, `LightTests`,
`LayoutItemTests`, `ObjectTemplateBlockTests`, `ShaderTypeTests`, `GameValueTests`. The AgentLab ones are listed in
[agentlab-compiler.md](agentlab-compiler.md#tests).

## See also

- [ps2-hardware.md](ps2-hardware.md), [libraries.md](libraries.md), [agentlab.md](agentlab.md),
  [agentlab-compiler.md](agentlab-compiler.md)
- [../game-reference/README.md](../game-reference/README.md): what the game does with the data
- [../core/assets.md](../core/assets.md): how TT Lab turns items into assets
- [../core/building.md](../core/building.md): how builds write items
- [../models/README.md](../models/README.md): models, skins and their strips in TT Lab

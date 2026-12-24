# PS2 hardware packets

The PS2 version keeps its model geometry and its textures as data ready to send to the console's hardware: DMA tags, VIF codes
that unpack vertexes into the VU1's memory and start a program on them, and GIF transfers that upload pixels into the GS's memory.
This page explains the packet code in [`TwinTech/PS2Hardware/`](../../TwinTech/PS2Hardware/): what a packet looks like, how
TwinTech reads models, skins and blend skins out of one and compiles them back exactly the way the game's tools did, and the
limits a packet has. You need it when you change how PS2 models or textures are read or built.

The Xbox version keeps plain vertex lists and has none of this (see [README.md](README.md#ps2-and-xbox-classes)). What the VU1
programs do with the data (lighting, shader types) is in
[../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md).

## Where in the code

| File | What it does |
|---|---|
| [`DMATag.cs`](../../TwinTech/PS2Hardware/DMATag.cs) | A DMA tag: `QWC` (quad words to send), `ID` (`IdType`), `ADDR`, and the 8 bytes after it, which go to the VIF as codes. |
| [`VIFCode.cs`](../../TwinTech/PS2Hardware/VIFCode.cs) | A VIF code (`VIFCodeEnum`: `NOP`, `STCYCL`, `STMOD`, `STROW`, `STMASK`, `MARK`, `MSCAL`, `UNPACK`, `DIRECT`, ...), its `Amount` and `Immediate`. |
| [`GIFTag.cs`](../../TwinTech/PS2Hardware/GIFTag.cs) | A GIF tag (`GIFModeEnum`, `REGSEnum`) and the register data that follows it. |
| [`VIFInterpreter.cs`](../../TwinTech/PS2Hardware/VIFInterpreter.cs) | Runs a packet the way the VIF would, keeping VU memory and the GIF data it sends. Textures are decoded through it (`InterpretCode`, `GetGifMem`). |
| [`TwinVifPacket.cs`](../../TwinTech/PS2Hardware/TwinVifPacket.cs) | Reads a model packet into batches of unpacks (`ReadBatches`, `TwinVifUnpack`), tells how it was padded (`DetectPadding`, `TwinVifPadding`) and writes packets the way the tools did (`Writer`, `Pack8`, `Pack16`). |
| [`TwinVIFCompiler.cs`](../../TwinTech/PS2Hardware/TwinVIFCompiler.cs) | Compiles rigid batches (`CompileRigid`), skin batches (`CompileSkin`) and blend shape offsets (`CompileBlendFace`). Holds the limits (`MaxBatchVertexes`, `MaxPacketBytes`) and the batch sizes (`RigidBatchBytes`, `SkinBatchBytes`). |
| [`TwinSkinPacketDecoder.cs`](../../TwinTech/PS2Hardware/TwinSkinPacketDecoder.cs) | Reads skin and blend skin packets back into vertexes (`Decode`) and splits vertex lists into the compiler's batches (`ToBatches`). |
| [`TwinSkinCompression`](../../TwinTech/TwinsanityInterchange/Common/TwinSkinCompression.cs) | How a skin packs positions and UVs into 16 bit integers: scales and row offsets. |
| [`VertexJointInfo`](../../TwinTech/TwinsanityInterchange/Common/VertexJointInfo.cs) | A skinned vertex's joints and weights, packed into the words the game reads (`FromPackedWords`, `GetPackedWords`). |

The items using them are `PS2SubModel` (rigid models), `PS2SubSkin`, `PS2BlendSkinModel` and `PS2BlendSkinFace` in
[`Implementations/PS2/Items/SubItems/`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Items/SubItems/), and
`PS2AnyTexture` in [`Items/Graphics/`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Items/Graphics/PS2AnyTexture.cs).
TT Lab's build makes them in [`PS2ItemFactory`](../../TT%20Lab.Core/Assets/Factory/PS2ItemFactory.cs) from the strip layouts
of [`MeshProcessor/`](../../TT%20Lab.Core/MeshProcessor/) (see [../models/README.md](../models/README.md)).

## A model packet

```mermaid
flowchart LR
    DMA["DMA tag<br/>QWC, ID RET<br/>+ MARK 0xFA, NOP"] --> B1["Batch 1"]
    B1 --> B2["Batch 2"] --> Bn["..."] --> Pad["NOP padding"]
    subgraph Batch
        direction TB
        U0["UNPACK to 0: GIF tag"] --> U1["UNPACK to 1: descriptor"]
        U1 --> UD["UNPACKs to 2..6: attributes<br/>(stride 4 quad words)"]
        UD --> M["MSCAL: run the VU1 program"]
    end
```

A packet starts with one DMA tag of type `RET` whose `QWC` is the number of quad words after it, followed by `MARK 0xFA` and a
`NOP` in the tag's upper half (`DmaTagExtra`). Then come batches. A batch is a run of `UNPACK` codes that write into VU1 memory,
starting with the unpack to address 0, which is how `ReadBatches` splits them:

| VU address | Rigid batch (`CompileRigid`) | Skin batch (`CompileSkin`) |
|---|---|---|
| 0 | GIF tag: a triangle strip in PACKED mode with ST, RGBAQ and XYZ2, `NLOOP` the vertex count | same |
| 1 | Descriptor: vertex count × 4, and 0x8000 \| count | same |
| 2 | | Position scale and UV scale (`V2_32`) |
| 3 | Positions, `V3_32` floats | Positions, `V4_16` in offset mode (`STMOD 1`, the row registers holding the position offset); W is the normal's X |
| 4 | UVs and the color, `V4_32`: each of U, V, Q keeps its float with the low 8 bits replaced by R, G, B; the fourth word is the alpha and the ADC bit | UVs, `V4_16` with the UV offset in the rows; Z and W are the normal's Y and Z |
| 5 | Normals, `V3_32` (optional) | Joints, `V4_32` (see below) |
| 6 | Emit colors, `V4_8` unsigned (optional) | Colors, `V4_8` |

Attributes are interleaved: `STCYCL 0x0104` makes each unpack write a quad word and skip three, so a vertex's attributes are 4
quad words apart. `STCYCL 0x0101` after `MSCAL` puts the cycle back. `MSCAL` runs the VU1 program on the batch. Blend skin models'
packets have no `MSCAL` (`CompileSkin` with `isBlendSkin`).

**Strip restarts.** A vertex whose ADC bit is set (0x8000 in the rigid alpha word, the skin joint word) doesn't draw the triangle
it ends. That's how one batch holds several strips, and how a strip swaps its winding. TwinTech keeps it as the vertexes'
`Connection` list (rigid) or `VertexJointInfo.Connection` (skins, the inverse of the bit).

**Rigid colors.** A rigid vertex has two colors: the one packed into its UV words' low bytes, which the unlit programs draw, and
the optional emit color at address 6, which the lit programs light. A part drawn with a lit shader needs emit colors, see
[../game-reference/lights-and-shadows.md](../game-reference/lights-and-shadows.md).

**Skin joints.** A skinned vertex's joint quad word holds up to three weights as floats whose lowest 9 bits are replaced by the
joint's index times 4, and a fourth word with the number of weights in its low byte and the ADC bit (`VertexJointInfo`).

**Skin compression.** Skins pack positions and UVs into 16 bit integers. The VIF adds the row registers (`STROW`, offset mode) to
the integers and the VU program multiplies by the scales unpacked at address 2. `TwinSkinCompression` keeps `PositionScale`,
`PositionOffset`, `UvScale` (the game's is `TwinVIFCompiler.SkinUvScale`, 1/2048) and `UvOffset`. Because a position's W holds the
normal's X, the position scale can't go below 1/16384 (`MinPositionScale`) or the normal doesn't fit. `FitTo` makes settings that
fit a set of positions; `Fits` says whether stored settings still hold the vertexes. The build keeps a part's stored settings while
they fit and gives the parts that don't one shared setting, so vertexes the game's models share stay in the same place.

**Blend shapes.** A blend skin model's shapes (`PS2BlendSkinFace`) are each vertex's offset as signed bytes, padded to whole quad
words (`CompileBlendFace`), scaled by the model's `BlendShape` factors.

### Padding

The packet ends padded to a whole quad word, in one of two ways the two releases' tools used (`TwinVifPadding`):

- `QuadWord`: NOPs up to the next quad word (PAL).
- `NopPerByte`: a NOP for every byte of padding (NTSC). The DMA tag only counts the quad words up to the first boundary.

`DetectPadding` tells them apart from the NOPs at the packet's end, every sub model, sub skin and blend skin model keeps it in
`Padding`, and compiling writes it back the same way. That's part of what keeps retail models byte-identical.

## Textures

A PS2 texture's `TextureData` is a DMA tag and VIF codes whose `DIRECT` transfers send GIF image data to the GS. TwinTech decodes it by
running it through `VIFInterpreter.InterpretCode(...).GetGifMem()`:

- Every texture is uploaded as 32 bit pixels (`PSMCT32`). A true color texture's pixels are the transfer's colors.
- A palette texture (`PSMT8`) uploads its indexes as if they were 32 bit pixels: `EzSwizzle.writeTexPSMCT32` lays the transfer
  into a GS memory image, `readTexPSMT8` reads the indexes back out of it, and the palette (16×16 entries at
  `ClutBufferBasePointer`) is read the same way. The palette's entries are in the GS's CSM1 order, where 8 entry runs are swapped
  in every 32; `ReadPaletteTexture` puts them in order.
- The GS takes 128 as 1 in colors and alpha alike; `Color.ScaleAlphaUp` doubles all four channels, so the decoded picture is
  twice what the GS gets (`ScaleAlphaDown` halves them back when building).
- Mips are at the base pointers and buffer widths the header gives (`MipLevelsTBP`, `MipLevelsTBW`), `DecodeLevels` reads each.

Building a texture (`PS2AnyTexture.FromBitmap`) does it in reverse with the layouts of `TextureDescriptionHelper.json`; the
header and its sizes are described in
[../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md#ps2-textures) and the swizzling in
[libraries.md](libraries.md#ezswizzle).

## Limits

| Limit | Value | Why |
|---|---|---|
| Vertexes per batch | `TwinVIFCompiler.MaxBatchVertexes` = 38 | The most a batch holds; the game's own models never go over it. TT Lab's stripifier cuts batches at it. |
| Bytes per packet | `TwinVIFCompiler.MaxPacketBytes` = 65535 × 16 | The DMA tag's `QWC` is 16 bits. `TwinVifPacket.Writer.Finish` throws on a packet of more quad words. A bigger size would overflow into the tag's other fields: the game sends only part of the packet and hangs waiting for the rest. |
| Rigid batch size | `RigidBatchBytes(vertexes, normals, emits)` = 56 + 28 per vertex, plus 4 + 12 per vertex with normals and 4 + 4 per vertex with emit colors | What `CompileRigid` writes per batch. |
| Skin batch size | `SkinBatchBytes(vertexes)` = 124 + 36 per vertex | What `CompileSkin` writes per batch. |

`PS2ItemFactory` spreads a part's batches over several sub models (rigid) or sub skins of the same material when the next batch
would take the packet past `MaxPacketBytes` (it counts 80 bytes for a packet's start). Meshes made in Blender can have many times
the vertexes of the game's, and this is what lets them build.

**Blend skins.** The game draws every model of a blend skin's sub blend with the first model's shape factors (`FUN_001c1ac0` in
the PAL executable, the scale of the shapes' byte offsets); every retail sub blend's models share them. So
`PS2ItemFactory.GetFittingBlendShape` works out one scale per axis over all of a part's batches: the stored scale while every
offset still fits a signed byte with it, else the largest offset over 127.

## Rules and pitfalls

- **Compile exactly like the tools.** The order of codes, the `STCYCL` values, where the GIF tag and descriptor go, the padding
  style: all of it is what the retail packets have, so unedited models come back byte for byte. `VifCodecTests` decodes what it
  compiled and checks it.
- **Read by address, not by position.** `ReadBatches` groups unpacks into batches and the readers pick attributes by VU address
  (`u.Address == 3`); keep it that way, retail packets don't always have every unpack.
- **Keep the stored compression and padding** on items you rebuild, or vertexes shift by rounding and the bytes change.
- **Never let a packet past one DMA tag.** If you add a new kind of PS2 geometry, split it the way `PS2ItemFactory` splits rigid
  models and skins.

## Tests

In [`TT Lab.Core.Tests/TwinTech/`](../../TT%20Lab.Core.Tests/TwinTech/): `VifCodecTests` (sub models, skins and blend skin models
read back what they were compiled from, padding is tellable, compression fits, joints pack into the words the game reads),
`PacketLimitTests` (batch sizes are what the compiler writes, parts past one packet become several sub skins or sub models, a
packet past a DMA tag is refused), `TextureTests` (palette and true color layouts, quantized pictures, levels).

## See also

- [README.md](README.md): items and sections
- [libraries.md](libraries.md): swizzling, quantization
- [../models/README.md](../models/README.md): strips, batches and parts in TT Lab
- [../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md): the VU1 programs
- [../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md): textures

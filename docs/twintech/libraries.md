# TwinTech libraries

[`TwinTech/Libraries/`](../../TwinTech/Libraries/) holds the codecs and helpers the game's formats need: the SPU2's ADPCM, the
GS's swizzled memory, palette quantization, the Xbox's DXT5, WAV files, byte-per-character text, hashing and the embedded
definition files. Read this page before you change how sounds, textures or names are encoded, or when you need one of these
helpers elsewhere.

## Where in the code

| File | Type | What it does | Used by |
|---|---|---|---|
| [`ADPCM.cs`](../../TwinTech/Libraries/ADPCM.cs) | `ADPCM`, `SampleLineFlags` | The SPU2's ADPCM: decoding, encoding and loops. | `PS2AnySound`, `MusicBank`, TT Lab's sound editor |
| [`EzSwizzle.cs`](../../TwinTech/Libraries/EzSwizzle.cs) | `EzSwizzle` | Reads and writes GS memory in its swizzled layouts (`PSMCT32`, `PSMCT16`, `PSMT8`), GIF tags to colors and back. | `PS2AnyTexture` |
| [`ImageQuantizer.cs`](../../TwinTech/Libraries/ImageQuantizer.cs) | `ImageQuantizer` (internal) | Palettes for pictures of more than 256 colors, and their pixels and mips. | `PS2AnyTexture.FromBitmap` |
| [`Dxt5.cs`](../../TwinTech/Libraries/Dxt5.cs) | `Dxt5` | BC3/DXT5 block compression of the Xbox's textures. | `XboxAnyTexture` |
| [`RIFF.cs`](../../TwinTech/Libraries/RIFF.cs) | `Riff` | Saves and loads WAV files, with a sampler chunk's loop. | TT Lab's sound import, export and editor |
| [`GameText.cs`](../../TwinTech/Libraries/GameText.cs) | `GameText` | Names and paths as the game keeps them, a byte per character. | Every item name, chunk link path, archive record |
| [`Hasher.cs`](../../TwinTech/Libraries/Hasher.cs) | `Hasher` | Upper case hex SHA-256 of bytes or a stream's range. | `BaseTwinItem.ComputeHash` and TT Lab |
| [`EmbeddedFiles.cs`](../../TwinTech/Libraries/EmbeddedFiles.cs) | `EmbeddedFiles` (internal) | Reads TwinTech's embedded files by name. | The AgentLab definitions, texture descriptors |
| [`BitConv.cs`](../../TwinTech/Libraries/BitConv.cs) | `BitConv` | Byte order flips and a little endian `Int16` store. | The music banks' big endian headers |
| [`StringUtils.cs`](../../TwinTech/Libraries/StringUtils.cs) | `StringUtils` | Substring helpers and tabulated writing. | The behaviour decompilers |

## ADPCM

The PS2 sounds and music are SPU2 ADPCM: blocks of 16 bytes holding 28 samples of one channel (`ADPCM.SamplesPerBlock`,
`BlockSize`). A block is a shift and filter byte, a flags byte (`SampleLineFlags`) and 14 bytes of 4 bit samples.

| Flag | Bit | Meaning on the SPU2 |
|---|---|---|
| `LoopEnd` | 0 | The last block played: the sound stops after it, or goes back to the loop's start with `Loop`. |
| `Loop` | 1 | On the last block, go back to the loop's start instead of stopping. The game's loops set it on every block from the loop's start on. |
| `LoopStart` | 2 | The block the SPU2 goes back to. |

The game lays sounds out two ways, and `Encode` writes both:

- **Played once**: the last block flagged `LoopEnd` (1), then a silent block flagged 7 that loops on itself.
- **Looping**: the loop's first block flagged 6 (`Loop | LoopStart`), the blocks after it 2, the loop's last block 3. The sound
  stops there: samples after the loop are never played and aren't kept.

API:

- `Decode(blocks)`: a channel's samples, up to and including the block that ends the sound or its loop (the blocks after it are
  never played).
- `FindLoop(blocks, out start, out end)`: the loop in samples, from the start of the block flagged `LoopStart` to the end of the
  repeating last block (flags 3, or 7 for a loop of one block); -1 for both when the sound plays once.
- `Encode(samples, loopStart, loopEnd)`: the blocks, laid out like the game's. Loop points (samples, -1 for none) round down to
  whole blocks of 28 samples, a loop is at least one block long.

A stereo PS2 sound is two channels, the left half of the bytes and the right half, each encoded on its own with the same loop
(`PS2AnySound`). The encoder is based on PS2SDK's `ps2adpcm`, the decoder on bITmASTER's and nextvolume's `vag2wav`. What the
game does with the loop and the sounds' other fields is in
[../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md#sounds).

## EzSwizzle

The GS keeps textures in memory in swizzled block and column layouts that differ by pixel format. `EzSwizzle` converts between
linear pixels and GS memory, given a base pointer (`dbp`), buffer width (`dbw`, in 64 pixel units), start (`dsax`, `dsay`) and
size (`rrw`, `rrh`):

- `writeTexPSMCT32`/`readTexPSMCT32`, `writeTexPSMCT16`/`readTexPSMCT16`, `writeTexPSMT8`/`readTexPSMT8`, with `...To` variants that
  write into an existing memory image.
- `MapCoords32`, `MapCoords16`, `MapCoords8`: where a pixel of each format goes.
- `TagToColors`, `ColorsToTag`, `TagToBytes`, `BytesToColors`, `ColorsToByte`, `BytesToColor`: GIF image data to colors and back.

PS2 textures always upload as 32 bit pixels: a palette texture's indexes are written into GS memory as `PSMCT32` and read out as
`PSMT8` (see [ps2-hardware.md](ps2-hardware.md#textures)).

## ImageQuantizer

A picture of more than 256 colors made into a palette texture gets its palette here (`Quantize`, `Map`, `HalfSize`):

1. **Palette**: a median cut of the colors that keeps splitting the group with the most error, where the error drops the most
   (along the channel holding most of the box's error), then k-means (8 passes, `RefinementPasses`) moves every entry to the
   average of the colors closest to it.
2. **Distance**: colors are told apart the way the eye does: weights 3 for red, 4 for green, 2 for blue, 4 for alpha.
3. **Pixels**: each pixel takes the closest entry, its color's error diffused to the pixels after it (Floyd-Steinberg at 0.8,
   `DitherStrength`, serpentine rows). Alpha is never diffused, so cut-outs keep their edges, and see-through pixels pass no error
   on.
4. **Mips**: `HalfSize` averages four pixels into one, each color weighted by its alpha so see-through pixels don't tint their
   neighbours. The palette is made of every level's colors, because the GS draws every level with the one palette.

Pictures of 256 colors or fewer keep their exact palette (a color's first occurrence decides its index) and their mips take every
other index, so retail textures still come back byte-identical. The texture's layout rules are in
[../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md#ps2-textures).

## Dxt5

`Dxt5.Decode(data, width, height)` and `Dxt5.Encode(colors, width, height)`: BC3 blocks of 4×4 pixels, rows from the top. The
encoder fits each block's colors and alphas between their extremes; pixels past the picture's edge repeat the last ones so they
don't pull the endpoints. Flat blocks come back exact. Only Xbox level textures are compressed, menus and fonts keep every pixel
as BGRA.

## Riff

`Riff.SaveRiff(writer, pcm, ref channels, ref sampleRate)` writes a 16 bit PCM WAV. `Riff.LoadRiff(...)` reads one; the overload
with `out loopStart, out loopEnd` also reads the first loop of a sampler chunk (`smpl`, written by audio tools) as its first
sample and the one after its last, -1 for both without one. Chunks are read by their headers, so files with other chunks (`LIST`,
`fact`, a longer `fmt`) read the same.

## GameText

The game's names and paths are a byte per character. `GameText.ReadChars`/`ReadString(reader, count)` read that many bytes as
characters; `GameText.Write(writer, text)` writes a byte per character, a character past 0xFF as `?`. Every item name, chunk
link path and archive record path goes through it.

Never read or write game text through `BinaryReader.ReadChars`, `ReadString` or `BinaryWriter.Write(string/char[])`: they use the
reader's or writer's encoding (UTF-8), so a name with a character past ASCII (a particle system named in Cyrillic) would take more
bytes than its item's length says and the rest of the item would be read from the wrong place. TT Lab also only accepts plain ASCII names
(see [../core/links-and-references.md](../core/links-and-references.md)).

## Hasher

`Hasher.ComputeHash(bytes)`, `ComputeHash(stream)` (from the stream's position to its end) and `ComputeHash(stream, length)` (that
many bytes, or the rest of the stream when it's shorter) return upper case hex SHA-256 and put the stream's position back.
`BaseTwinItem.ComputeHash` hashes the item's bytes, then the hash and the item's ID together.

## EmbeddedFiles

`EmbeddedFiles.ReadText(name)` reads an embedded resource by its file name: `AgentLabDefsPS2.json`, `AgentLabDefsXbox.json`,
`TextureDescriptionHelper.json` and every `AgentLab/*.lab` file (the csproj gives them `LogicalName="%(Filename)%(Extension)"`).
It throws `FileNotFoundException` for any other name. TT Lab is published as a single file, so nothing is read from next to the
executable.

## Rules and pitfalls

- Round trips of retail data must stay byte-identical: the ADPCM layouts, the exact palettes of 256 colors or fewer and the
  texture layouts are what keep them so. Don't "improve" an encoder in a way that changes what it writes for game data without
  checking every test in the list below.
- Sound loops are in whole blocks of 28 samples; the editor and the build round to them.
- Add new embedded files to the `EmbeddedResource` item in [`TwinTech.csproj`](../../TwinTech/TwinTech.csproj) and read them with
  `EmbeddedFiles.ReadText`.

## Tests

In [`TT Lab.Core.Tests/TwinTech/`](../../TT%20Lab.Core.Tests/TwinTech/): `AdpcmTests` (both layouts, loop rounding, the block
ending the sound decoded, stereo loops, the Xbox's sounds having no loop, WAV chunks and sampler loops), `TextureTests`
(quantized pictures stay close, their mips average, exact palettes round-trip), `XboxFormatTests.Dxt5KeepsFlatBlocksExact`,
`GameTextTests`, `HasherTests`, `MusicBankTests`, `SoundSectionTests`.

## See also

- [README.md](README.md), [ps2-hardware.md](ps2-hardware.md)
- [../game-reference/pictures-text-and-sounds.md](../game-reference/pictures-text-and-sounds.md)

# Pictures, text and sounds

What the retail game does with textures (PS2 and Xbox), tiled pictures (PSMs and their PTCs), fonts, text files, sounds and their
loops, music banks and the PS2 memory card icon. You need it when you change how these are read, built or edited, or why a texture
built by TT Lab draws wrong in the game. Facts were worked out from every texture, sound and font of the PAL, NTSC and Xbox discs
and verified in the PAL executable where a function is named; every one reads and writes back byte-identical.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| Texture | [`ITwinTexture`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/Graphics/ITwinTexture.cs), [`PS2AnyTexture`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Items/Graphics/PS2AnyTexture.cs), [`XboxAnyTexture`](../../TwinTech/TwinsanityInterchange/Implementations/Xbox/Items/Graphics/XboxAnyTexture.cs), [`TwinTextureLeftovers`](../../TwinTech/TwinsanityInterchange/Common/TwinTextureLeftovers.cs) | `Texture` asset, [`TextureData`](../../TT%20Lab.Core/AssetData/Graphics/TextureData.cs) |
| Tiled picture | [`ITwinPSM`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinPSM.cs), [`ITwinPTC`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinPTC.cs), `PS2PSM`, `PS2PTC` | [`PSMData`](../../TT%20Lab.Core/AssetData/Global/PSMData.cs), [`PTCData`](../../TT%20Lab.Core/AssetData/Global/PTCData.cs), [`PsmLayout`](../../TT%20Lab.Core/AssetData/Global/PsmLayout.cs), [`PsmParts`](../../TT%20Lab.Core/AssetData/Global/PsmParts.cs) |
| Font | [`ITwinPSF`](../../TwinTech/TwinsanityInterchange/Interfaces/ITwinPSF.cs), [`VectorCharacterData`](../../TwinTech/TwinsanityInterchange/Common/VectorCharacterData.cs), `PS2PSF`, `XboxPSF` | [`FontData`](../../TT%20Lab.Core/AssetData/Global/FontData.cs) |
| Text file | (plain bytes) | [`TextFileData`](../../TT%20Lab.Core/AssetData/Global/TextFileData.cs), TT Lab's [`PsfGlyphs`](../../TT%20Lab/Controls/PsfGlyphs.cs) |
| Sound | [`ITwinSound`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/Code/ITwinSound.cs), `PS2AnySound`, `XboxAnySound`, [`PS2AnySoundsSection`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Sections/RM2/Code/PS2AnySoundsSection.cs), [`ADPCM`](../../TwinTech/Libraries/ADPCM.cs) | `SoundEffect` asset, [`SoundEffectData`](../../TT%20Lab.Core/AssetData/Code/SoundEffectData.cs) |
| Music bank | [`PS2MH`, `PS2MB`, `MusicBank`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/) | disc files opened with the twinstudio tools |
| Save icon | [`PS2SaveIcon`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/PS2SaveIcon.cs) | `SaveIcon` asset, [`SaveIconData`](../../TT%20Lab.Core/AssetData/Global/SaveIconData.cs) |

## PS2 textures

A PS2 texture is a header and the GS upload of its pixels (see [../twintech/ps2-hardware.md](../twintech/ps2-hardware.md#textures)
for the packet). The header:

| Field | Meaning |
|---|---|
| `HeaderSignature` | 0xBBCC in the high half; the low half is the tools' uninitialized memory (0xCDCD where their debug heap filled it). |
| `ImageWidthPower`, `ImageHeightPower`, `MipLevels` | The size as powers of two, and the levels. |
| `TextureFormat`, `DestinationTextureFormat`, `ColorComponent` | `PSMT8` (a palette) or `PSMCT32`, RGB or RGBA. |
| `Reserved1`, `Reserved2` | 0, never read. |
| `TexFun` | The texture function. |
| `TextureBasePointer`, `MipLevelsTBP`, `TextureBufferWidth`, `MipLevelsTBW`, `ClutBufferBasePointer` | Where the levels and the palette go in GS memory. |
| `SizeWords` | 0xE0 then the texture's size in blocks of 64 of the 32 bit pixels it uploads: what the game reserves GS memory by. |
| `ReservedBlocks` | The size once more; 0 on the textures every chunk has (Crash's), which don't reserve memory (`Texture.ReservesMemory`). |
| the rest (`TwinTextureLeftovers`) | The tools' memory: the signature's low half, a slot number unique in each chunk (`ToolSlot`), reserved words and 32 bytes after the header. |

A wrong size makes textures overwrite each other or go missing in game. The leftovers change nothing in game and are written back
as read (`ITwinTexture.Leftovers`, kept in `Texture.Leftovers`); textures made in TT Lab get the chunks' values
(`TwinTextureLeftovers.ForChunks()`). The PSM files' icons have zeros where chunk textures have an address of the tools' memory.

**Layouts.** The game's tools gave palette textures the layouts in
[`TextureDescriptionHelper.json`](../../TwinTech/TextureDescriptionHelper.json), only for the sizes 16x16, 16x32, 32x8, 32x16,
32x32, 32x64, 64x16, 64x32, 64x64, 64x128, 128x16, 128x32, 128x64, 128x128 and 128x256 (`PS2AnyTexture.HasPaletteLayout`).
`PS2AnyTexture.FromBitmap` builds a texture the way they did:

- A palette texture of another size is built as a 32 bit texture without mips.
- 32 bit textures upload their whole image.
- Textures without mips have their palette where the game's have it, right after their pixels (`UnmippedClutPointers`).
- Mips: the sizes with a layout get the levels the descriptors have, but 256 wide ones, down to 8 pixels on the shorter side
  (`PS2AnyTexture.LevelsOf`). The PS2 draws them in the distance.
- A picture of more than 256 colors gets a palette made for it, and its mips average the picture
  ([../twintech/libraries.md](../twintech/libraries.md#imagequantizer)); the palette is made of every level's colors because the GS
  draws every level with the one palette. A picture of 256 colors or fewer keeps its exact palette (a color's first occurrence
  decides its index) and its mips take every other index, so retail textures come back byte-identical.

The GS takes 128 as 1 in colors and alpha (128 opaque); TwinTech decodes every channel doubled, 0 to 255. TT Lab keeps textures as PNGs and resizes images to the
game's sizes (powers of two of 16 to 256, `TextureData.ResizedForTheGame`). The game also reuses texture IDs for other pictures in
other chunks; see [../core/ids.md](../core/ids.md).

## Xbox textures

Level textures are DXT5 with only the largest level; menus and fonts are plain BGRA. The first header word is the length of the PS2
texture they were made from (32 bits per pixel with a header of 0x84 or 0xA0), and textures inside PTC files, which don't know
their length, work it out from it. `SizeWords` keeps 1 and that length. Uncompressed textures can have 28 bytes after their pixels,
which the PS2 length counts. The Xbox textures have no mips (`DecodeLevels` returns one level).

## PSMs and PTCs

A PTC is a texture and a material (`TexID`, `MatID`, `Texture`, `Material`). A PSM is a list of PTCs: the game's tile pictures.

- The legal, loading, game over and credits screens and the gallery are 8 tiles of 128x256 laid 4 across from the top left
  (512x512).
- The level titles are one 128x128 tile.
- `Startup/Icons.psm` is 40 icons (64x64, 32x64, 32x32) the game reads into the HUD's slots by their order and draws one at a time.
- Every part is kept upside down, like a font's pages.

A part's texture and material need IDs of their own: parts of one picture with the same IDs crash the game's HUD icons. TT Lab
gives them the hash of their data salted with their URI (`PTCData.Export`), so the IDs don't depend on the project's folder or the
system it's opened on. `PsmLayout` decides how the editor shows the parts (tiles when they're all the same size and 1 or a multiple
of 4 of them, never for Icons, whose icons go on a sheet).

## Fonts

A font (`ITwinPSF`) is its pages (PTCs, 3 at most: `ReadFont`) and a table of characters (`CharacterData`) from `FirstCharacter`
(the space, 32, in the game's fonts): a character's glyph is its code minus `FirstCharacter`; a character before it or past the
glyphs draws the first glyph (`GlyphIndex`). Each character's entry (`VectorCharacterData`) is its box on a page and the page it's on
(`FontPageSpecifier`):

- A character's box goes up from its bottom left corner, because the page is kept upside down.
- Page 0 and 1 are the first page, 2 the second and so on. The PS2's fonts number from 1 and give characters without a glyph 0; the
  Xbox's use 0 for the first page as well.
- The Xbox stores every character's box as fractions of its page.

## Text files

Text files (the game's texts, `LevelSelect.txt`) are Latin-1, a byte per character, written back byte for byte. `~` starts a new
line. The fonts draw some characters as controller buttons, the same ones in both versions (`PsfGlyphs.ButtonCharacters`:
`[ \ ] ^ { } ¦ ¬ < > # C E Î`), which is why the game's texts spell words in lower case: its fonts draw lower case as small
capitals, and the capital C, E and Î are buttons.

## Sounds

A sound item (`ITwinSound`) is a header and samples:

| Field | Meaning |
|---|---|
| `Header` | Bit 0 clear: stereo (its size counts sample pairs). 3 on nearly every retail sound. Read and dropped (`FUN_001e5580`). |
| `Pitch` | The SPU2 pitch the PS2 plays it at: the sample rate × 4096 / 48000, truncated (8000 Hz is 0x2AA, 22050 Hz 0x759, 32000 Hz 0xAAA, `ITwinSound.PitchOf`). `FUN_001dfa38` hands it to the sound driver, scaled by the play command's pitch factor. The Xbox keeps the sample rate and works the pitch out of it. |
| `Param1` | Handed to the sound driver with every play (`FUN_001e2078`), 32 on every retail sound. |
| `UnusedParam2`-`4` | Read and never used, 16, 8192 and 8192 on every retail sound. |
| `Sound` | PS2: SPU2 ADPCM; Xbox: 16 bit PCM. |

**Where the samples are.** A PS2 sound section keeps its samples after its records, in the section's extra data, and every sound's
header points at its own (`PS2AnySound.offset`); a stereo sound's right half comes after every sound's left samples, in the order of
their offsets. TwinTech reads them by offset (`PS2AnySoundsSection.Read`), since a build lays the samples out in the order it adds the
sounds and the code section then sorts the records by ID. The front end's sounds (`PS2Frontend`) are a sounds section of their own.

**Languages.** A chunk's code section has the sounds section and one per language (English, French, German, Spanish, Italian,
Japanese). TT Lab keeps one asset per language and content (a sound item's hash doesn't cover its samples); objects keep one sound
per slot and chunks get every language's version of it. The startup chunk's sounds no object references, which the game plays
itself, are its chunk resources.

### Loops

A PS2 sound loops through its ADPCM blocks' flags (blocks of 28 samples; bit 0 the last block played, bit 1 go back to the loop's
start after it, bit 2 the loop's first block, see [../twintech/libraries.md](../twintech/libraries.md#adpcm)):

- Of the NTSC version's 812 sounds, 717 play once: the last block flagged 1, then a silent block looping on itself (flags 7); 166 of
  them have flags 0 on that last block.
- 95 loop from their second block to their last: the second flagged 6, the next ones 2, the last 3, nothing after it.
- The Xbox's PCM sounds keep no loop.

TT Lab keeps the loop as the `SoundEffect` asset's `LoopStart`/`LoopEnd` (samples, the end exclusive, -1 without one), read from
`ITwinSound.LoopStart`/`LoopEnd` on import and handed to `SetDataFromPCM` on build; loop points round down to blocks. Every retail
sound comes back with its blocks' flags.

## Music banks

The PS2 disc's music and voices are in `Crash6`'s MH/MB pairs: a `.mh` header and its `.mb` samples, hundreds of megabytes each.
`MusicBank` reads a bank a track at a time (`MusicBankEntry`: its index, kind, offset, size, sample rate, and a mono track's name;
`ReadTrack` decodes it, `MusicTrackSamples` with its loop). An entry of kind `InVoiceBank` is the same index of the language's bank
and has no samples of its own. Cutscenes play music tracks by bank index, see [cutscenes.md](cutscenes.md).

## The save icon

`Startup\Crash.ico` (Uka Uka's mask; the Xbox disc has none) is the PS2 memory card icon saves get, in ps2iconsys' layout, which
accounts for every byte of the game's (`PS2SaveIcon`):

- A header: `FileId` (0x10000), `ShapeCount`, `TextureType` (bit 3 run length encodes the texture; 6 in the game's), a value (the
  bits of 1.0f).
- Triangles of 3 corners each (`SaveIconVertex`): a position per shape, a normal (X, Y, Z in 4096ths with Y going down, and a word the
  tools wrote 0 into), a UV in 4096ths and an RGBA color.
- The animation: a header (`AnimationTag`, `FrameLength`, ...), then every shape's keys of a time and a weight.
- A 128x128 texture of 16 bit texels (5 bits each of red, green, blue from the lowest, and the alpha bit), run length encoded when
  bit 3 is set: a count below 0xFF00 repeats the next texel, a larger one is 65536 minus it texels as they are. The encoding read is
  written back while it still decodes to the same texels.

The console's browser blends the shapes by their weights at 60 frames a second times the animation speed, looping over
`FrameLength`. TT Lab's icon preview plays it the same way (see [../models/README.md](../models/README.md)).

## Limits

| What | Limit |
|---|---|
| A font's pages | 3 (`ReadFont`) |
| Texture sizes TT Lab builds | powers of two, 16 to 256 a side |
| Sound loop points | whole blocks of 28 samples |

## Tests

`TextureTests`, `SoundSectionTests`, `AdpcmTests`, `MusicBankTests`, `SaveIconFormatTests`, `XboxFormatTests`
(`TT Lab.Core.Tests/TwinTech`), `PsmLayoutTests`, `SoundEffectCreationTests` (`TT Lab.Core.Tests/Assets`), `TextureDataTests`,
`SaveIconTlmTests` (`TT Lab.Tests/Assets`), `FontEditorTests`, `PsmEditorTests`, `TextFileEditorTests`, `TextureEditorTests`,
`SoundLoopEditorTests` (`TT Lab.Tests/Editor`), `MovedProjectTests` (`TT Lab.Tests/Projects`).

## See also

- [../twintech/libraries.md](../twintech/libraries.md): ADPCM, quantization, DXT5, WAV
- [../twintech/ps2-hardware.md](../twintech/ps2-hardware.md): texture uploads
- [materials-and-rendering.md](materials-and-rendering.md): how the game samples textures
- [../core/assets.md](../core/assets.md): textures' pixels in TT Lab

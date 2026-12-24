# Files and chunks

How the retail game's data is laid out: the PS2 disc and its archive, the Xbox disc's loose files, the files a chunk is made of and
the sections and item IDs inside them, the default chunk every level shares, how linked chunks load, and what a chunk has to hold.
Read it first when you work on unpacking, building or any TwinTech format. Each format's details are on the other
[game reference](README.md) pages; the code that reads them is described in [../twintech/README.md](../twintech/README.md).

## Where in the code

| What | TwinTech | TT Lab |
|---|---|---|
| PS2 archive | [`PS2BD`](../../TwinTech/TwinsanityInterchange/Implementations/PS2/Archives/PS2BD.cs), `PS2BH`, [`BHRecord`](../../TwinTech/TwinsanityInterchange/Common/BHRecord.cs), `BDRecord` | `Project.UnpackAssetsPS2`, [`Project/Build/DiscArchive`](../../TT%20Lab.Core/Project/Build/) |
| Xbox files | (loose files) | `Project.GetXboxDiscFiles` in [`Project.cs`](../../TT%20Lab.Core/Project/Project.cs) |
| Chunk roots | `PS2AnyTwinsanityRM2`, `PS2AnyTwinsanitySM2`, `PS2Default`, and the Xbox ones | `Project.ReadChunk`, [`AssetResolvers/`](../../TT%20Lab.Core/AssetResolvers/) |
| Sections and IDs | [`Constants`](../../TwinTech/TwinsanityInterchange/Enumerations/Constants.cs), [`BaseTwinSection`](../../TwinTech/TwinsanityInterchange/Implementations/Base/BaseTwinSection.cs) | |
| A chunk in TT Lab | | `LevelChunk`, see [../core/chunks.md](../core/chunks.md) |
| Building files back | factories' `Generate*` | [../core/building.md](../core/building.md) |

## The discs

```mermaid
flowchart TD
    PS2[PS2 disc] --> CNF[SYSTEM.CNF: boot file and version]
    PS2 --> ELF["SLES_525.68 / SLUS_209.09 (the executable)"]
    PS2 --> C6[Crash6/]
    C6 --> BH[Crash.BH: header]
    C6 --> BD[Crash.BD: every file's bytes]
    C6 --> MHMB["*.mh + *.mb: music and speech banks"]
    PS2 --> PSS["*.pss videos"]
    BD --> Files["Startup\, Levels\, Extras\, Language\ files"]
    XB[Xbox disc] --> XBE[default.xbe]
    XB --> XFiles["Startup, Levels, Extras, Language folders (loose)"]
```

**PS2.** The PS2 version (PAL 1.01, NTSC 1.00 and NTSC 2.00, told apart by `SYSTEM.CNF`'s boot file and version and the executable's
CRC: `GameRelease`) keeps its data in one archive, `Crash6\Crash.BD` with its header `Crash6\Crash.BH`. The header is a word (0x501 in the files TwinTech writes)
then one record per file (`BHRecord`): the path's length, the path (a byte per character, backslashes), the offset in the BD and the
length. The archive's files are the folders `Startup`, `Levels`, `Extras` and `Language`. Next to the archive, `Crash6` has the music
and speech banks (`.mh` headers and `.mb` samples, streamed through the same loader), and the videos (`.pss`) are on the disc, which
the game streams with `sceCdSearchFile`. The executable's built-in launch arguments include `batch=Crash6\Crash`, which makes it use
the archive (see [../core/play-in-pcsx2.md](../core/play-in-pcsx2.md)).

**Xbox.** The Xbox version (PAL and NTSC, `default.xbe`) keeps the same four folders' files loose on the disc. Its file system ignores
case. TT Lab reads them in the archive's order, the startup's files first, so items found first in the default chunk get their
assets there (`GetXboxDiscFiles`).

## The files

| File | Where | What |
|---|---|---|
| `*.rm2` / `*.rmx` | `Levels\...`, `Startup\Default.rm2` | A chunk's resources: code (objects, behaviours, animations, OGIs, sounds), graphics, layouts, particles, collision. |
| `*.sm2` / `*.smx` | next to the RM | A chunk's scenery: the scenery tree, lights, sky, dynamic scenery, chunk links, the scenery's graphics. |
| `Startup\Default.rm2` | | The default chunk, below. |
| `Startup\Frontend.bin` | | The front end's sounds (a sounds section). |
| `*.psf` | global folders | Fonts. |
| `*.psm` | global folders | Tiled pictures: screens, the gallery, the level titles, `Startup\Icons.psm` (the HUD's icons). |
| `*.ptc` | `Startup\Decal.ptc`, global folders | A single texture and material. |
| `*.txt` | global folders, `Startup\LevelSelect.txt` | Text files (Latin-1). |
| `Startup\Crash.ico` | PS2 only | The memory card icon. |
| `CutScene\_nnn_ppp.cts` | `CutScene` folder | Recorded cutscene parts, see [cutscenes.md](cutscenes.md). |

The global folders are `Startup`, `Extras` and `Language`; `Levels` holds the level chunks, a folder per world and level.

The game reads the startup's files (the default chunk and its decals, the icons, the font, the front end's sounds, the level select)
and the language's texts only as it boots (the decomp's `GameController::Starting`); it reads the others when it needs them.

## Sections and item IDs

Every chunk file is a tree of sections (the format is in [../twintech/README.md](../twintech/README.md#the-section-format)): a section
is a list of records, each an item's offset, size and ID, then the items. A section's items are found by ID, so the IDs below are
fixed (`Constants`):

**RM2/RMX (chunk resources)**

| ID | Item |
|---|---|
| 0-7 | Layouts 0 to 7 (`LEVEL_LAYOUT_1_SECTION`...), each a section of: 0 templates, 1 AI positions, 2 AI paths, 3 positions, 4 paths, 5 collision surfaces, 6 instances, 7 triggers, 8 cameras. |
| 8 | Particle data (`LEVEL_PARTICLES_ITEM`). |
| 9 | Collision data (`LEVEL_COLLISION_ITEM`). |
| 10 | Code section (`LEVEL_CODE_SECTION`): 0 game objects, 1 behaviours (starters at even IDs, graphs at odd), 2 animations, 3 OGIs, 4 behaviour command sequences, 5 a resource kind the game never loads or lets go of, 6 sounds, 7-12 the English, French, German, Spanish, Italian and Japanese sounds. |
| 11 | Graphics section (`LEVEL_GRAPHICS_SECTION`): 0 textures, 1 materials, 2 models, 3 rigid models, 4 skins, 5 blend skins, 6 meshes, 7 LODs, 8 skydomes. |

**SM2/SMX (chunk scenery)**

| ID | Item |
|---|---|
| 0 | The scenery (`SCENERY_SCENERY_ITEM`). |
| 1-3 | Items the game never reads. |
| 4 | Dynamic scenery. |
| 5 | Chunk links. |
| 6 | Graphics section. |

Items inside a section are numbered by the game's tools; in the graphics sections IDs are the tools' and in layouts they're places
(the game numbers layout elements in the order it reads them, see
[objects-and-instances.md](objects-and-instances.md#layouts-and-how-elements-find-each-other)). TT Lab writes the code and layout
sections' items in ascending ID order and the graphics sections' in descending order, like the game's files.

## The default chunk

`Startup\Default.rm2` is the startup chunk every level shares. It's an RM whose particle item holds the default particle systems
(every chunk's emitters can play them), the three texture pages particles draw with and the decal system, and whose layout 7 holds
the game's collision surfaces.

- The game reads it once, as it boots, and keeps it loaded (`UnloadAllChunks` leaves it alone).
- A level's copy of a resource of an ID the default chunk has is skipped (`ResourceReaderFor`): global objects, their models and
  behaviours (crates, wumpa fruit) always come from the default chunk.
- Its collision surfaces are copied into one table of 128 that every chunk's collision finds them in by ID (see
  [collision.md](collision.md)).
- Its particle systems fill the start of the game's table of systems; scripts and surfaces refer to them by index (see
  [particles.md](particles.md)).
- The game's copies of the default chunk's objects in levels list no resources (`ReferencesResources` off).

## Linked chunks and loading

A chunk's scenery has links to other chunks ([triggers-links-and-navigation.md](triggers-links-and-navigation.md#chunk-links)). The
game keeps the player's chunk and its linked chunks loaded (`LoadLinkedChunks` 0x2aa118):

- A plain link loads the linked chunk's scenery; a keep link (nonzero `Keep`) also its RM, its objects.
- A link with loading hulls only loads its chunk while the player is inside one of them (or, with `LoadsWithoutPlayer`, while there's
  no player yet).
- A link drawn through its load wall (visibility 2) culls the linked chunk's scenery like a portal.
- The game's chunk manager (`G_ChunkManager`) keeps a count and the loaded chunks' metas.
- The game keeps resources of every loaded chunk in shared tables: animations in one table of 2500 by their ID's low 15 bits
  (`resourcetables.cpp`, see [models-and-animation.md](models-and-animation.md)), particle systems and emitters in tables of 300 and
  768 ([particles.md](particles.md)).

## What a chunk holds

Checked on every chunk of the game:

- The behaviours its objects list, and the OGIs, animations and sounds the objects list or name in their slots.
- A graph's starter only in the chunks whose objects list the graph: the starter makes the game run the graph on its own, so a chunk
  with another chunk's starter runs that graph on its objects.
- The default chunk's objects a level has no version of its own of, and the level's copies of them (which list nothing), bring no
  behaviours into it, only their slots' OGIs, animations and sounds and the objects they or their behaviours make instances of (a
  crate's extra life).
- The objects scripts make instances of (`SpawnResidentAgent`, `AttachSpring`'s end, `CreateCrateContents`, `Shoot`) are in the
  chunk where the script runs.
- Every language's version of a sound an object uses.

How TT Lab resolves this when it builds a chunk is in [../core/chunks.md](../core/chunks.md) and [../core/building.md](../core/building.md).

## Rules and pitfalls

- Names and paths are a byte per character; the archive's paths use backslashes.
- The archive's header keeps offsets and lengths as 32 bit integers: an archive past 2 GB can't be written (`PS2BD.WriteArchive`
  refuses it naming the file).
- Chunk paths in levels are lower case on the Xbox; its file system ignores case.
- The game reads the startup's files only at boot, so a change to one needs the game started again.

## Tests

`ArchiveFormatTests`, `MusicBankTests` (`TT Lab.Core.Tests/TwinTech`), `DiscArchiveTests`, `ChunkListingTests`, `DiscImageTests`,
`XboxImageTests` (`TT Lab.Core.Tests/Build`), `DiscReaderTests`, `DiscReleaseTests` (`TT Lab.Core.Tests/Discs`), `RetailUnpackTests`
(`TT Lab.Core.Tests/Projects`).

## See also

- [../twintech/README.md](../twintech/README.md): items, sections, file roots
- [../core/projects.md](../core/projects.md): unpacking a disc into a project
- [../core/building.md](../core/building.md): writing the files and images back
- [../core/discs-and-patching.md](../core/discs-and-patching.md): reading the player's disc

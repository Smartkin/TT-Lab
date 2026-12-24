# Game reference

What the retail Crash Twinsanity does with its data. TT Lab is built around these facts: they decide what an editor shows, what the
build writes, what it refuses, and which values can be left as the game's tools wrote them. Read the page of a subject before you
change how TT Lab reads, edits or builds it. Each page points to the TwinTech type that reads and writes the structure and to the
TT Lab data class or editor that shows it, so you can go from a game fact to the code.

These pages describe the game. The library's code is described in [../twintech/README.md](../twintech/README.md), TT Lab's in
[../core/README.md](../core/README.md) and [../editor/README.md](../editor/README.md).

## How the facts were found

- **The PAL executable** (PAL 1.01, `SLES_525.68`), read in a disassembler. Functions are named by the names the analysis gave them
  or by their address (`FUN_001f5428`, `ReadSceneryBase` 0x1e9c78). Addresses are the PAL release's; the NTSC releases' functions were
  matched to them.
- **The decompilation**, `twinsanity-reversed`: its `include/game/*.h` headers and sources (`instancefactory.cpp`,
  `cutscenereader.cpp`, `commands.h`, `conditions.h`...). TwinTech's names and descriptions follow what it found a value does; values it
  shows are never read keep `Unused*` or `Leftover*` names.
- **The retail discs**: PS2 PAL 1.01, NTSC 1.00 and NTSC 2.00, Xbox PAL and NTSC. Statements like "every retail scenery has..." or
  "629 retail systems" were counted over every item of the discs, and TwinTech reads and writes every item it knows back
  byte-identical.
- **Running the game** in PCSX2 (and xemu for the Xbox), with builds made by TT Lab.

When a page says a value is never read, the code that reads the structure skips or overwrites it. When it says what the tools did,
that's what every retail file has, which TT Lab keeps for unedited data and gives new data. Tests never use game data: they build
made-up data that has the property in question.

## Pages

| Page | Covers |
|---|---|
| [files-and-chunks.md](files-and-chunks.md) | The discs, the PS2 archive, chunk files (RM/SM), sections and item IDs, the default chunk, how linked chunks load, what a chunk holds. Start here. |
| [behaviour-scripts.md](behaviour-scripts.md) | The behaviour bytecode: graphs, states, bodies and how one is picked, starters, runners, control packets, commands, tagged values, designators, what's never read. |
| [objects-and-instances.md](objects-and-instances.md) | Object types and what each needs, property lists, state flags, behaviour slots and their events, layouts and how elements refer to each other, templates, list limits. |
| [cameras.md](cameras.md) | Camera triggers, the look-at and positioning subtypes, spline samples, zones, boss cameras, the camera flags and blending. |
| [triggers-links-and-navigation.md](triggers-links-and-navigation.md) | Triggers and their messages, sound boxes, chunk links (drawing, loading, load walls, loading hulls), positions and paths, AI positions and AI paths. |
| [scenery.md](scenery.md) | The scenery tree, the root cell that holds a chunk's objects, fog tables, dynamic scenery, LODs. |
| [particles.md](particles.md) | Particle systems and emitters, generators, curves, texture rectangles, blend modes and draw lists, names, decals, limits. |
| [pictures-text-and-sounds.md](pictures-text-and-sounds.md) | PS2 and Xbox textures, PSMs and PTCs, fonts, text files, sounds and their loops, music banks, the save icon. |
| [cutscenes.md](cutscenes.md) | Recorded cutscenes: the part files, tracks, the camera, the video controller's commands, QueueObjectVideo's word, the retail problems the patches fix. |
| [materials-and-rendering.md](materials-and-rendering.md) | Shader types, render buckets, the VU1 programs, scrolls, environment maps, billboards, the sky, fog, the game's look. |
| [lights-and-shadows.md](lights-and-shadows.md) | Scenery lights, how objects are lit, characters' shadows. |
| [collision.md](collision.md) | Collision trees, collision surfaces and contacts, collision hulls, why collision must be coarse. |
| [models-and-animation.md](models-and-animation.md) | OGIs, skeletons, joint IDs, exit points, bounds, animations and their IDs. |

## Conventions

- Angles the game keeps as integers are 65536ths of a turn; TT Lab edits them in degrees.
- Positions are in the game's space; TT Lab's viewport draws the game's space as it is and mirrors the frame it shows.
- Frame rates: particles run in frames of 1/60 s; retail animations and recorded cutscenes have 25 frames a second.
- "The tools" are the game's own development tools, which wrote the retail files.

## See also

- [../twintech/README.md](../twintech/README.md): the library that reads and writes the formats
- [../core/README.md](../core/README.md): TT Lab's project, assets and build

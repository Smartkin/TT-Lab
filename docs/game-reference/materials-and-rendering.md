# Materials and rendering

What the retail game's renderer does with a material: its shaders and their types, the values the game reads and the ones it never
does, the 28 render buckets and the order things are drawn in, the VU1 programs' tricks (environment maps, billboards, cloth), the
sky, texture sampling, the alpha test, scrolls, shader animations and fog. Read this before you change how TT Lab stores, builds or
draws materials; [../rendering/drawing-the-game.md](../rendering/drawing-the-game.md) says how TT Lab reproduces each of these.

The facts here were verified in the PAL executable (function names and addresses are the Ghidra project's, `FUN_` names are
unnamed functions) and in the decompilation (`twinsanity-reversed`, its file names given), and checked against the retail discs where
counts are given. The game's renderer runs on the PS2's Emotion Engine (EE), which builds DMA packets; VU1 programs transform and light
the vertexes; the Graphics Synthesizer (GS) rasterizes, textures, tests and blends.

## Materials and shaders

A material is a list of shaders drawn one after another, each a full pass over the part's triangles with its own type, texture and GS
settings. A material has 4 shader slots at most (`ReadMaterialShader` 0x1bbea0 reads the pointers into 4 places followed by the count:
a fifth pointer overwrites the count and the reader runs into the next material). Retail materials have one or two shaders.

### Shader types

The type picks the VU1 program and what the EE puts next to the vertexes. TwinTech's `TwinShader.Type` names them; each member's
`[Description]` is what the inspector shows. The PS2 materials of the game only use types 1, 2, 4, 10-13, 15, 16, 18, 19, 21-23, 26
and 27.

| Type | Name | What it draws |
|---|---|---|
| 1 | StandardUnlit | The texture times the vertexes' colours. Most scenery and objects |
| 2 | StandardLit | The texture times the vertexes' emit colours times the light at the instance (see [lights-and-shadows.md](lights-and-shadows.md)) |
| 4 | LitSkinnedModel | Lit like StandardLit, for skins and blend skins. The only program that takes a skin's packets |
| 10 (0x0A) | UnlitSkydome | The sky, see [The sky](#the-sky) |
| 11 (0x0B) | ColorOnly | The characters' shadow volumes: positions in a constant colour of the shader record, no texture. Two records draw either winding |
| 12 (0x0C) | LitEnvironmentMap | StandardLit's colour with the environment map lookup of type 22 (program 0x14). 97 retail materials, always a second shader over a lit or unlit one |
| 13 (0x0D) | UiShader | Sprites of a font page's glyphs |
| 15 (0x0F) | LitMetallic | LitSkinnedModel's lighting with a reflection lookup (program 0x17) |
| 16 (0x10) | LitReflectionSurface | StandardLit's colour over a copy of the frame (program 0x18) |
| 18 | Particle | The particle pages' materials; the particle code makes its own shaders for them |
| 19 | Decal | The default chunk's decals (footfalls, ripples) |
| 21 (0x15) | UnlitGlossy | Draws exactly like StandardUnlit. The gloss of its 65 retail materials is the type 22 shader after it |
| 22 (0x16) | UnlitEnvironmentMap | The environment map, unlit (program 0x1D): the game's gloss |
| 23 (0x17) | UnlitClothDeformation | Unlit, vertexes moved by waves (program 0x21) |
| 24 (0x18) | ScreenCopy | The Distortion particles' copy of the screen. No material can have it |
| 26 (0x1A) | UnlitClothDeformation2 | Cloth with an amplitude per axis (program 0x1E) |
| 27 (0x1B) | UnlitBillboard | StandardUnlit's program, the model turned to face the camera |
| 28 (0x1C) | WaveDeformation | A speed and an amplitude (the decomp's WaveShader). No material can have it |

The material reader's factory (the decomp's `MakeShader`) makes no shader of types 0x18 and 0x1C, and `ReadMaterialShaders` then
reads through nothing: **a material with either crashes the game**. The particle code makes its own screen copies. TwinTech still
reads both the way the game's shader classes do (the decomp's `shaderclasses.cpp`: one float for 0x18, a speed and an amplitude for
0x1C), so their bytes round-trip; no retail material has them.

### What the game reads of a shader

| Value (TT Lab's `LabShader`) | What the game does with it |
|---|---|
| `LeftoverVector` | Bits of the tools' strings. Only compared when equal shaders are merged at load |
| `ShaderColor` | Only `ShaderColor.X`'s integer part reaches the VU1 program (0, the UI's materials 1). Its W isn't used for ordering |
| `UnusedValue` | The byte after the depth test (4, or the UI's 6): never read |
| `UnusedFlag` | Never read |
| `ReceivesShadows` | The settings' "no FBA" bit (56, `SettingNoFba`); the GS gets FBA = bit XOR 1. On, the pixels keep their alpha; off, their alpha's top bit is set, which keeps the characters' shadows off them ([lights-and-shadows.md](lights-and-shadows.md#character-shadows)) |
| `AntiAliasing` | The GS's PRMODE AA1 bit |
| `AnimationDrivesColor` | The shader animation's colour track sets `ShaderColor` every frame |
| `UvScroll` | The scrolls' phases (X, Y) and speeds in turns a second (Z, W), see [Scrolls](#scrolls) |
| `IntParam`, `FloatParam` | Only read by the types that have parameters: the cloth shaders' mode, speed and amplitudes, the reflection surface's offset |

Many of these vectors hold leftover bytes that are NaN as floats (every UI shader has them), so they're stored as bits, never as
floats.

### The material's other values

- **Render bucket** (`RenderBucket`, the decomp's DMA chain manager index): which of the 28 buckets the material's draws go into.
  See [Render buckets](#render-buckets-and-draw-order).
- **Activated shaders** (`ActivatedShaders`, the material's first 8 bytes, a bit per shader type): the key of the VU1 programs a
  bucket has loaded (`RenderMaterial`). A material with the same key as the last one drawn in the bucket skips loading its shaders'
  programs, and a key of 1 never loads them. Every retail material (all 10487 of the Xbox's and every PS2 one) has the bits of its
  shaders' types, which is what TT Lab's build writes. Types 0x18 and 0x1C have bits no other type has (0x20000, 0x100000); the game
  only compares the keys.

### GS state comes with every draw

A bucket has no GS state of its own: every material sends its shaders' PRMODE, FBA, ZBUF (with the depth mask), ALPHA, TEST (the
depth test is always on), TEX1 and CLAMP with every draw (`SetShaderSettings`). So one material's settings never leak into the
next.

### Alpha blending presets

The GS blends ((A − B) · C >> 7) + D. The game's presets (`TwinShader.AlphaBlendPresets`; `G_AlphaRegPresets`, filled by
`FUN_001daa68`) are:

| Preset | Formula | Name |
|---|---|---|
| 0 | (Cs − Cd) · As + Cd | Mix |
| 1 | Cs · As + Cd | Add |
| 2 | Cd − Cs · As | Subtract |
| 3 | Cd · As + Cd | Brighten |
| 4 | Cd − Cd · As | Darken |
| 5 | Cd · As | Scale |
| past 5 | zeros on PS2: (Cs − Cs) · As + Cs | Replace (the source as it is) |

The blended retail materials only use 0 to 2. A shader may also give its own formula in place of a preset.

## Render buckets and draw order

The game draws 28 buckets one after the other. Buckets 0-4 are DMA chain 0, 5-20 chain 1 and 21-27 chain 2. TT Lab names them in
[`RenderBuckets`](../../TT%20Lab.Core/Assets/Graphics/RenderBuckets.cs) after what the game's materials and code put in them:

| Bucket | Use |
|---|---|
| 0 | Skydomes. Ahead of them the game sets up the frame and depth buffers and clears the screen (`FUN_0019f958`) |
| 2 | Opaque scenery and objects, most materials |
| 3 | Opaque materials of the default (startup) chunk's objects |
| 4 | The engine's debug drawing (off in retail); the PS2's fog filter runs here before its materials |
| 6-19 | Alpha-blended materials, later buckets over earlier ones |
| 20 | Decals and a few levels' layered materials |
| 21 | The characters' shadows (`FUN_001f1a10`) |
| 22 | Particles: the particle pages' shaders, which the particle code makes itself whatever the page material says |
| 23 | The Distortion particles |
| 24 | The UI |
| 26 | Fonts |
| 27 | Movies |

Within the frame:

- **Nothing is sorted by depth.** Every shader type is mixed in a bucket, blended or not.
- In a bucket, **skins and blend skins come first**, as they're submitted (drawn straight into the bucket).
- Then **every other material in the order of its first draw**, all of its draws together: model after model by their first draws,
  each with every shader of the material in turn (`buckets.cpp`, `materials.cpp`).
- The game submits the sky, then the camera chunk's scenery in its tree's order (a node's meshes, LODs and dynamic scenery, then its
  children), the linked chunks' sceneries, then the instances.
- A model's instances go into a block that opens at its first draw (`models.cpp`'s `WriteSubModels`); a block holds the placements
  in view, 8 to 18 of them, and the next one opens another block. The build makes one model of all placements of the same parts and
  materials.
- The particle pages draw in bucket 22 after the level's own materials of that bucket: `UpdateAndDrawParticles` runs after the scene
  is submitted.

## The VU1 programs' tricks

### The object block

`SetRigidModelRenderDMA` (0x19bd38) writes an object block for every object drawn: a header (13 basic quad words), the screen matrix
(quad words 1-4), the lights transposed (5-7), their colours (9-11) and the ambient (12), then, from the header's basic size, the
object's clip matrix (written for every shader that needs the eye), the guard band, the eye and an "up" point. The programs normalize
vectors with the 0x5F400000 fast inverse square root without a Newton step, so normalized vectors are 1.0 to 1.089 long.

### Environment maps

Types 22 and 12 (programs 0x1D and 0x14) are not sphere maps. Per vertex:

- H = normalize(eye − P) + N
- d = normalize(C · H), with C the 3×3 of the object's clip matrix (model × view × projection)
- the texture is read at (0.5 + 0.5 d.x, 0.5 − 0.5 d.y), clamped, plus the material's scroll. The mesh's UVs aren't used.

C is the view's axes scaled by cot(fov/2)/aspect, cot(fov/2) and about 1. The follow camera's lens is `g_DefaultFov`, 45°, which most
of the game's cameras keep, on the PAL screen's 4:3. The result is a "matcap" that turns with the view. What program 0x1D reads at the
header's offset is the clip matrix, not the lights (a VU1 emulation matched the clip matrix to 1e-7).

### Lit Metallic

Type 15 (program 0x17) is LitSkinnedModel's lighting reading the skin buffer, with its picture at (0.5 + 0.5 r.x, 0.5 + 0.5 r.y) of
r = C · (2(V·N)N − V), not normalized, V being the way to the eye. Only ordinary skins give it its eye and matrices.

### Lit Reflection Surface

Type 16 (program 0x18) is StandardLit's colour drawn over the frame: the EE copies the frame drawn so far into a 256×256 buffer
before the material's draw (`WriteScreenCopy`, once per material at its place in its bucket; `MakeScreenCopySettings`: clamped, no
blending), and the program reads it at the pixel's place moved by `FloatParam[0]` × C(N). It never reads its own texture.

### Billboards

Type 27 is StandardUnlit's program with the EE turning the model about its up axis to face the camera (the decomp's `Billboard` in
`SetPlacedModelRenderDMA`):

- Only **placed models** turn: scenery meshes, LOD levels, dynamic scenery. An object's parts never do.
- The whole model turns when any shader of its parts' materials is a billboard's.
- It turns toward the camera's place in the model's space (taken there with the rigid inverse of the model's matrix). The turn's rows
  are its side and back of up and the way from the camera, applied before the placement's matrix. This is a reflection, which keeps
  the model's local +X on the right of the screen.
- Only the matrices the model is drawn with turn. Its eye and, while it's wholly in view, its clip matrix stay the model's: shaders
  reading them look up on a turned billboard as if it hadn't turned.

### Cloth deformation

Types 23 (`IntParam` the mode, `FloatParam` the speed and one amplitude) and 26 (the mode, the speed and an amplitude per axis), read
by `ReadPrecompShaderType_0x17`/`_0x1A`:

- The game keeps 16 rows of 3 phases, each starting at a random angle in [0, π).
- Every frame (`FUN_001d1cf0`) it moves them by speed × time × 2π (mode 2: × time, wrapped past 10π) and hands VU1 the sine of each
  (modes 1 and 2 the cosine; mode 2 times the cosine of a second random set sped up 2, 2.3 and 2 times) as 16 quad words next to the
  amplitudes (`FUN_001d1948`).
- The programs (0x21 and 0x1E) move every vertex by the amplitudes times a wave per axis whose row is the low 4 bits of the float
  bits of the coordinate × 0.000373 (`MTIR` of the scaled position). That's a hash of the position, so vertexes at the same spot move
  together and nothing tears.

## The sky

A chunk with a sky draws it first instead of clearing the frame (`FUN_001ba350`):

1. The parts of its meshes are drawn in their order, at the camera's position (the model matrix is only that translation), into a
   buffer of half the screen's size (`FUN_001ba488`).
2. The buffer is copied over the whole screen, two pixels for one, with the depth reset (`FUN_001ba6c0`), so the level always draws
   over the sky.

Every retail sky material is type 10 in bucket 0, testing no depth, some blended. The type 10 program (VU1 code 0x2e3ec0) takes its
matrices from the 9 quad words 78 past the buffer's base (`3(vi00)`), which only the sky's drawer uploads (`FUN_001c1f90`), never from
the model's own block (`2(vi00)`, which the level's drawers write). So a type 10 material on anything else draws with the last sky's
matrix, around the camera at half size in the middle of the screen, and a sky part of another type draws with whatever object block
was left.

## Textures and sampling

- **Brightness.** The GS multiplies a texel by a vertex colour as Ct · Cv >> 7: a vertex colour of 128 leaves the texture as it is,
  255 doubles it. TwinTech decodes textures at twice what the GS gets, so a picture's PNG is the brightest a vertex colour of 255 can
  make it.
- **Filtering** (the decomp's `MakeSettings`): the magnifying filter is the shader's filter bit. The types that minify through mips
  pick the level by the distance alone: LOD = log2(clip w) · 2^L + K (TEX1's L and K, which the game ORs in sign-extended, so a
  negative L sets every bit of K's field), and the nearest level is filtered bilinearly. Retail K is −69/16 with L 0: the largest level
  is sharp up to 28 units, the next from there, then a level every time the distance doubles.
- The sky, LitEnvironmentMap, the metallic, reflection surface, particle and decal types always draw the largest level (UnlitEnvironmentMap
  and the UI's go through mips, `GsTextureFiltering.MinifiesThroughMips`). The metallic and UI types and the screen copies clamp their
  coordinates; everything else repeats.

## Alpha test

The GS's alpha test (TEST's ATE, ATST, AREF and AFAIL, set by the shader) compares the fragment's alpha (128 being 1) with the reference
byte by the method. A fragment that fails writes what AFAIL keeps:

| AFAIL | A failing fragment writes |
|---|---|
| KEEP | Nothing |
| FB_ONLY | Its colour (with alpha), never depth |
| ZB_ONLY | Only its depth, while the shader writes depth |
| RGB_ONLY | Its colour without alpha |

The depth test applies whether depth is written or not. Retail materials test GEQUAL and keep nothing, but 11 keep the colour
(FB_ONLY): the school's landscape billboards (roof01, roof03, roof05, buschase, crgpa04) write depth where they pass and never where
they're see-through, so a billboard drawn before another in front of it doesn't hide it.

## Scrolls

Each of a shader's two scrolls (U and V, the decomp's `UpdateShader`, `UpdateShaderScrollAndColor`) has a formula
(`TwinShader.XScrollFormula`/`YScrollFormula`):

- `Scroll`: the phase starts at `UvScroll` X (U) or Y (V) and moves on by Z or W turns a second, wrapped into 0 to 1.
- `SineSway`: the sine of that phase's turn.
- `CosineSway`: its cosine. U's cosine goes into V's offset, which V's own scroll takes over when it has one.
- `FromAnimation`: the shader animation's U or V track.

The offsets are added to the UVs and to the environment maps' lookups.

## Shader animations

A shader animation (`TwinShaderAnimation`, run by `AnimateShader` 0x297260) has six tracks, U, V, R, G, B and A, in 1/4096ths, each
static or per frame, looping at the header's frames per second. They still run in retail:

- The `FromAnimation` scroll formulas take the U and V tracks as the UV offset.
- `AnimationDrivesColor` makes the colour tracks set `ShaderColor` every frame. No VU1 program but the shadows' volumes' reads the
  shader's colour (the shader record's second quad word), so the colour tracks change nothing a material draws.

No retail material has an animation.

## Fog

A scenery's fog picks one of the executable's 8 tables of 256 colours (`SceneryFog`, 0x2f6ff8, `FUN_001aeab8`, the same in every PS2
release). Retail uses tables 0 to 5; table 6 has alpha 128 everywhere and changes nothing. The game switches to the player's chunk's
fog when the player enters it (`FUN_0013be10`). The scenery's own data is in [scenery.md](scenery.md).

**PS2.** Once buckets 0 to 3 are drawn, the game draws the frame over itself through the table (`FilterColours`, `FUN_001aee28`, in
bucket 4 before its materials):

- Bits 8 to 15 of a pixel's depth pick the entry, only where the depth is below 65536, and the entry's alpha blends its colour in,
  (Cd − Cs) · As + Cs.
- The depth is the game lens's (near 0.1, far 1500) 2^23 − 1 times one minus the clip depth. So nothing nearer than about 25.6 units
  is fogged, then 12% at 50 units, 23% at a hundred, 40% at a thousand of the table's colour.
- The sky and the cleared background have depth 0 and get 30% of entry 0's colour.
- The copy of the depth through 16 bit formats (`CopyDepthBuffer`, read back as PSMT8H) moves those bits where the palette lookup reads
  them.
- What draws after it (the blended buckets, decals, particles) isn't fogged.

**Xbox.** The Xbox version (`DrawToTexture` 0x103f50, texture stage 1, `FUN_00103f10`) blends a 256 texel ramp made of the same tables
(in the PS2's palette order, with entry 0's alpha 77) over every fragment of the 3D materials: the clip depth times 0.02 picks the
texel, its alpha a running mean of 16 entries' (0.5 − a/256). That's half as strong, all of it from 50 units on, and the sky at the
ramp's end.

The game clears a chunk's frame to black (`SetUpFrame`).

## Rules for tools

What follows from all this for anything that writes materials:

- Write the activated shaders as the bits of the shaders' types; a stale key makes the bucket skip loading programs.
- Never write a material with a shader of type 0x18 or 0x1C.
- Never write more than 4 shaders.
- A skin's or blend skin's material must have LitSkinnedModel as its first shader. Every PAL and Xbox skin's material does; a skin
  drawn with a StandardUnlit material hangs the game. See [models-and-animation.md](models-and-animation.md#skins).
- Lit shaders need vertex emit colours on rigid parts, see [lights-and-shadows.md](lights-and-shadows.md#emit-colours).
- A type 10 shader only works on a sky.

## See also

- [../rendering/drawing-the-game.md](../rendering/drawing-the-game.md): how TT Lab draws all of this
- [lights-and-shadows.md](lights-and-shadows.md): lighting, emit colours and the characters' shadows
- [particles.md](particles.md): the particle pages, blend modes and the Distortion particles
- [scenery.md](scenery.md): scenery trees, LODs, the fog setting
- [pictures-text-and-sounds.md](pictures-text-and-sounds.md): texture formats and layouts

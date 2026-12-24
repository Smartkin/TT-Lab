# Lights and shadows

How the retail game lights its objects with a scenery's lights, what a vertex needs to be lit (emit colours), and how the characters'
shadows are cast and which pixels they fall on. Read this before you change how TT Lab stores, builds or draws lights, how it writes
lit models' vertexes, or the shadow-related shader bit. TT Lab's drawing of lights is in
[../rendering/drawing-the-game.md](../rendering/drawing-the-game.md#lights).

Verified in the PAL executable (addresses and `FUN_` names are the Ghidra project's) and the decompilation (`twinsanity-reversed`),
checked against the retail discs where counts are given.

## Scenery lights

A chunk's scenery file holds its lights (TwinTech's [`Common/Lights/`](../../TwinTech/TwinsanityInterchange/Common/Lights/)): ambient,
directional, point and spot lights.

| Field | What the game does with it |
|---|---|
| Header, low byte | The type the game lights by (`LightType`), which TwinTech writes from the light's class |
| Header, bit 8 (`Enabled`) | Never read |
| `Color`, `Intensity` | The light's colour and strength. Retail colours add up to 1, the brightness is in the intensity |
| `Position` | Where a point or spot light is |
| `Direction` | A directional light's unit vector pointing at where the light comes from; a spot light shines along it |
| `AttenuationPower` | How many times a point or spot light's falloff is applied |
| `ConeAngle`, `FalloffAngle` | A spot light's cone and how far it fades out past it, in 65536ths of a turn: the tools' values. The game lights with the cosines below |
| `InnerConeCosine`, `OuterConeCosine` | What the game lights a spot light by |
| `SpotExponent` | Its low byte is the spot light's exponent |
| `BoundsMin`, `BoundsMax` | The tools' boxes. The game works them out again at load (`ComputeBounds`) and never reads them |

The spot light is the tools' "negative light". Every retail scenery has one ambient light of a third grey with an intensity of 3 to 6.

### Which lights are used

The scenery root's tree node has a bit per light (`LightsEnabler`), and only the lights whose bit is set light anything. Every retail
scenery has lights and its root has the bits of all of them and no others. **Without lighting (no lights, or a root without their
bits) lit objects are drawn black.** The scenery's other tree nodes' light bits are never read
([scenery.md](scenery.md)).

The order of the lights matters for ties: the scenery keeps the order its lights were written in (`LightOrder`, else kind by kind).

## How objects are lit

The game lights an object once per instance, at the instance's position (`GatherStrongestLights` 0x1c7f50, called from
`FUN_001fe290` with the instance's matrix), the same lights for every part of the object:

1. **Ambient lights** add `Color` × `Intensity` to the ambient.
2. **Every other light** gives a direction and an intensity at the position:
   - directional: `Direction` and `Intensity` as they are;
   - point: the way to the light times the falloff 25 / (d² + 25) (not a unit vector), and the intensity times the falloff
     `AttenuationPower` times;
   - spot: as a point light, but nothing while the dot product of that way with −`Direction` is below `OuterConeCosine`, fading in up
     to `InnerConeCosine`, and times that dot product to the power of `SpotExponent`'s low byte.
3. The **3 of the highest intensity** are kept, in the scenery's order of lights; a light only takes the place of one it's stronger
   than.
4. Their colours become `Color` × intensity × 0.5, and the ambient is halved (`FUN_001c7d50`).

The lit VU1 programs (shader types 2, 4, 12, 15 and 16; programs at 0x2dbeb0 and 0x2e3b40) then give each vertex

    min(255, colour bytes × (ambient + Σ light colour × max(0, direction · normal)))

with neither vector normalized. The GS takes the result as a vertex colour, so the brightest a lit vertex makes its texture is twice
the texture as stored ([materials-and-rendering.md](materials-and-rendering.md#textures-and-sampling)).

**Scenery materials are never lit**: only objects' (instances') models are.

### Emit colours

A rigid part's vertex has two colours:

- one in its UV's low bytes, which the unlit programs draw;
- the **emit colour** in its fourth quad word, which StandardLit and the shaders drawing StandardLit's colour (LitEnvironmentMap,
  LitReflectionSurface) light: the program loads it after the vertex pointer moved on (`LQ -1(vi06)`), converts it (`ITOF0`),
  multiplies it by the lighting and clamps it to 255 (`MINIi`).

Every rigid part of the NTSC disc (16829 of them) has both, of the same RGB (the alphas differ: the tools wrote them so). **A part
without emit colours has no fourth quad word in its packets, and a lit shader lights whatever the model drawn before left there.** A
mesh made in Blender drawn with StandardLit came out with magenta sleeves this way. Emit colours are a rigid part's; skins don't have
them.

## Character shadows

### Casting

An instance's shadow node (`FUN_001caba0`) casts while all of these hold:

- the instance has its shadow (`InstanceState.ShadowActive`; every Crash instance has it),
- the instance is visible and is in a scenery cell drawn this frame (instance flags 0x1000, 0x400 and 0x200).

It casts its shapes, capsules between two joints, spheres and a plain one (`FUN_001c9130`/`FUN_001c9328`), from a point along a fixed
direction above it, into its chunk's list of up to 100 (`FUN_001cc460`). The scripts give each character its shapes.

A chunk draws its list (`FUN_001f1a10`; `FUN_001ed468` for it and its linked chunks) only while its flag 0x800000 is set. The scenery's
draw sets it when the cells in view hold instances or dynamic scenery (`FUN_001ed2e8`). Every SM2 file has 0x20000 or 0x30000 there:
the scenery reader takes its first word as the chunk's flags.

### Where shadows fall

Bucket 21's pass (`StartShadows`/`ApplyShadows` in the decomp's `shadows.cpp`):

1. copies the screen's alpha top bit and its depth into a half size buffer;
2. draws the shapes' volumes into it (ColorOnly shaders, two records drawing either winding) where that bit is clear (the GS's
   destination alpha test, DATE) and in front of the depth;
3. takes a quarter of it away from the screen.

So a shadow falls on what a material **without FBA** drew. FBA is the GS's "set the alpha's top bit" switch, which a shader controls
through its "no FBA" bit (TT Lab's `LabShader.ReceivesShadows`, see
[materials-and-rendering.md](materials-and-rendering.md#what-the-game-reads-of-a-shader)):

- every retail scenery material, and most objects' and creatures', have no FBA and receive shadows;
- the characters casting shadows keep FBA, so their own shadows don't darken them.

A material with any blended shader draws through the colour-only frame (`ReadMaterialShader`'s `MaterialBlends`, the FRAME register's
alpha masked) and never writes alpha, FBA or not: its pixels keep the bit of whatever was behind them. Mecha-Bandicoot's metal (an
opaque pass and an additive one) is therefore darkened by his own shadow in front of scenery, which looks see-through where the volumes
cross him (checked in PCSX2's hardware and software renderers).

## Rules for tools

- Give a scenery's root the bits of all its lights and no others; a scenery without lights draws its lit objects black.
- Recompute a spot light's cone cosines when its angles change; the game never reads the angles.
- A directional light's `Direction` points at the light, not along its rays.
- Write emit colours on every rigid part drawn with a lit shader (StandardLit, LitEnvironmentMap, LitReflectionSurface).
- New shaders that should receive shadows need "no FBA" on; a material made to cast shadows should keep FBA off it.

TT Lab follows these: the build gives the root its lights' bits (`SceneryData.RootLights`), `SpotLight.ConeCosines` recomputes the
cosines when a file's angles changed, new shaders receive shadows, skins made in Blender keep FBA, and TT Lab warns about PS2 parts
lit without emit colours (see [../models/README.md](../models/README.md#emit-colours)).

## See also

- [../rendering/drawing-the-game.md](../rendering/drawing-the-game.md#lights): how TT Lab lights its viewports
- [materials-and-rendering.md](materials-and-rendering.md): shader types and settings
- [scenery.md](scenery.md): the scenery file, its tree and its root
- [objects-and-instances.md](objects-and-instances.md): instance state flags

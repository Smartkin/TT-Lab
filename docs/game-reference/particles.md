# Particles

What the retail game does with particle systems and emitters: when an emitter makes particles, how a particle moves, what its
curves and texture rectangles mean, the blend modes and draw lists, names, the decal system kept with the default chunk's particles,
and the limits. You need it when you change particle data, its editors, or TT Lab's particle preview. Facts were worked out from the
PAL executable (`ReadParticleSystem` 0x1b8670, the generator table at 0x2e7890, the per-frame update 0x1b7818, the render table
0x1b0d28, `ReadMainParticleSection`, the page loader `FUN_0019d9d8`); every particle item of both discs reads and writes back
byte-identical.

## Where in the code

| Game structure | TwinTech type | TT Lab |
|---|---|---|
| A chunk's particle data | [`ITwinParticle`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/ITwinParticle.cs), `PS2AnyParticleData` (the RM's item 8) | [`ParticleData`](../../TT%20Lab.Core/AssetData/Instance/ParticleData.cs) |
| The default chunk's (systems, pages, decals) | [`ITwinDefaultParticle`](../../TwinTech/TwinsanityInterchange/Interfaces/Items/RM/ITwinDefaultParticle.cs), `PS2DefaultParticleData` | [`DefaultParticleData`](../../TT%20Lab.Core/AssetData/Instance/DefaultParticleData.cs), [`DefaultParticles`](../../TT%20Lab.Core/Assets/Instance/DefaultParticles.cs) |
| Particle system | [`TwinParticleSystem`](../../TwinTech/TwinsanityInterchange/Common/Particles/TwinParticleSystem.cs) | [`Particle/ParticleSystem`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleSystem.cs) |
| Emitter | [`TwinParticleEmitter`](../../TwinTech/TwinsanityInterchange/Common/Particles/TwinParticleEmitter.cs) | [`Particle/ParticleSystemInstance`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleSystemInstance.cs) |
| Decal type | [`TwinDecalType`](../../TwinTech/TwinsanityInterchange/Common/Particles/TwinDecalType.cs) | [`Particle/DecalType`](../../TT%20Lab.Core/AssetData/Instance/Particle/DecalType.cs) |
| Blend modes and draw lists | `BlendMode`, `DrawList` | [`Particle/ParticleBlendModes`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleBlendModes.cs) |
| Names | `Name` (16 or 8 characters) | [`Particle/ParticleNames`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleNames.cs), [`ParticleSystemNames`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleSystemNames.cs) |
| Texture rectangle | `TexturePage`, `TextureStart`, `TextureEnd` | [`Particle/ParticleTextureRect`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleTextureRect.cs) |
| Curves | gradient arrays | [`Particle/ParticleCurveKeys`](../../TT%20Lab.Core/AssetData/Instance/Particle/ParticleCurveKeys.cs) |
| Simulation in the viewport | | [`TT Lab/Rendering/Particles/ParticleSimulation`](../../TT%20Lab/Rendering/Particles/ParticleSimulation.cs) |

## Systems and emitters

An emitter (`ParticleSystemInstance` in TT Lab) is placed in a chunk and plays the system it names: its own chunk's system of that
name first, else the default chunk's (`ParticleData.GetUsableSystems`, `FindSystem`; one set of default particles per version). A
level's system of a default system's name is the level's own version of it, played there in its place (a PS2 project's levels have
5). Emitters' names have to match their system's.

Everything runs in frames of 1/60 s.

### When particles are made

An emitter that is on makes `GenRate` particles a frame (one every `-GenRate` frames when negative, none at 0) for `OnTime` frames,
then waits `OffTime` (plus 1 to the random extras `OnTimeRandom`/`OffTimeRandom`), the cycle shifted by the timing offsets
(the system's and the emitter's) against the frame counter. It only runs while the camera is between `CutOnRadius` and
`CutOffRadius`, and its particles are drawn within `DrawCutOff`.

`MaxParticleCount` is what one lifetime makes times the ghosts (`TwinParticleSystem.ComputeMaxParticleCount`): the game
recomputes it at load and TT Lab on write. It's the ring of slots new particles write over, 1024 at most.

### How a particle moves

A particle is a start, a velocity and a spawn time. Its position at age t is `start + velocity·t + (0, Gravity, 0)·t²` in the
emitter's gravity space (the acceleration is twice `Gravity`: drips and splashes have negative gravity, fire and steam positive),
and the gravity rotation (`GravityTilt`, `GravityYaw`) turns that space into the world. Rotations are 65536ths of a turn applied tilt
(about Z, the up leaning towards −X), yaw (about Y), roll (about X); the emit rotation (`EmitTilt`, `EmitYaw`, `EmitRoll`) turns the
start and velocity within the gravity space.

`GenSort` picks the generator (`GenSortType`, the index into the game's table):

| Value | Generator |
|---|---|
| 0 `Box`, 1 `Box2` | Within a box of `RandomStart`, along the emitter's up at `Velocity` plus a random `RandomEmit` per axis. |
| 2 `Ranges` | Start and velocity random × scale + base per axis, unrotated (`StartRandomScale`, `StartBase`, `VelocityRandomScale`, `VelocityBase`). |
| 3 `Line`, 4 `Reuse` | Leftovers. |
| 5 `RangesRandomLife` | `Ranges` with the lifetime scaled by a random 1 to 2.43. |
| 6 `Radial` | A ring or cone around the up: `RandomStart` = radius, yaw, tilt; `RandomEmit` = speed, yaw and tilt spreads; the radius growing over `RampTime`. |
| 7 `RadialRotor` | `Radial` with the angles sweeping. |
| 8 `Spheroid` | Within an ellipsoid of `RandomStart` radii. |
| 9 `Bounce`, 10 `BounceXZ` | Plane bouncers, with the emitter's `PlaneOffset`, `BounceFactor` and `BouncePlaneAngle`. |
| 11 `Sphere` | An area-even sphere. |
| 12 `Star` | A star (`StarRadialPoints`, `StarRadiusRatio`). |

`GenCode` is a fixed velocity-from-start rule (always 0 in the data). Ghosts are copies spawning `GhostSeparation` apart
(`ParticleGhostsNum`). The retail data only uses generators 0, 6, 7, 8, 9 and 11, version 0x1E, and no gravity rotation, roll, plane
offset or plane on any emitter.

### What a particle looks like

- Sizes and jibber amplitudes are ten thousandths of a unit, jibber frequencies cycles per life.
- Colors are bytes, 128 leaving the texture as it is.
- Curves (color, alpha, sizes, rotation, collision radius) are keys of a life fraction and a value, sampled at 64 steps: the first
  pair of keys enclosing the step, 0 outside.
- The picture is a rectangle of one of the default chunk's three texture pages (`TexturePage`): `TextureStart` and `TextureEnd` are
  pixels plus 2^19 (2^18 in a few systems); the game adds 2^19 and keeps the low 10 bits (`ParticleTextureRect.GameOffset`). A start
  after the end mirrors the picture.

### Blend modes and draw lists

Loading a texture page makes its shaders in render bucket 22, all dropping alpha under 5/128 and testing depth (`ParticleBlendModes`):

| Mode | Name | Drawing |
|---|---|---|
| 0 | Additive | GS alpha preset 1 (adds color × alpha). 629 retail systems: fire, sparks, glows. |
| 1 | Subtractive | Preset 2. The skid marks and the warp splash. |
| 2 | Page material | The page material's own first shader with those bits forced; normal blending in retail: smoke, dirt, feathers. |
| 3 | Cutout | No blending, writes depth. Unused. |
| 4-6 | | Read the next page's IDs as the shader. |
| 7 | Distortion | Hexagons in bucket 23 through shader type 0x18, which copies the frame first (`FUN_001d6aa8`). Unused. |

Modes 0-2 don't write depth. Mode 7's VU1 program makes six triangles inside the particle's quad pointing along its height: the
middle shows the copy where it is with the particle's alpha, the rim (alpha 0) shows it moved by the corner's offset times
(`Distortion.X` / 16384, −`Distortion.Y` / 4096), fading out with depth to nothing at 40 units; at most 384 at a time.

`DrawList` is which list the system's particles go in: the game draws list 0 every frame (the modes in the order 3, 2, 1, 0), then
list 2 (only mode 7; every mode 7 system is put there at load whatever it says), and never list 1.

### What the game never reads

The `Unused*` fields (`UnusedByte`, `UnusedFloat1`, `UnusedFloat5`, `UnusedFloat6`, `UnusedGradient1/2`, the emitter's
`UnusedShort`), the tools' size and rotation ranges (`MinSize`, `MaxSize`, `MinRotation`, `MaxRotation`), and the emitters' switches
and group (`SwitchType`, `SwitchId`, `SwitchValue`, `GroupId`). `TextureFrame*` are recomputed and then never read (probably a
texture animation). TT Lab hides them in the inspector.

## Names

Systems', emitters' and decal variants' names are read up to their NUL (`ParticleNames`); what the tools left in the 16 (8)
character buffer after it (the default chunk's systems, some level emitters) is kept as `NameLeftover` and written back.

A system's name is its own within its chunk (`ParticleSystemNames`): two systems of a name in one chunk are only the default chunk's
four `XXX` and l10chasb's two `IIG_SMOKE` in retail. Since a level's system of a default system's name takes that system's place,
TT Lab gives a system made in a level a name none of the default chunk's has (`NEW_SYSTEM`, `NEW_SYSTEM_2`, ...), and renaming a
system takes its emitters (and, for the default chunk, every chunk's emitters and scripts naming it) along. Scripts name the default
chunk's systems by name; they compile to the system's index (see [behaviour-scripts.md](behaviour-scripts.md#references-in-arguments)).

## Collision surfaces' particles

A collision surface names default chunk particle systems for its contacts (impact, steps, hard impact): the game plays entry
index + 1 of its table of systems, which the default chunk's fill first; 0xFFFF is none. See [collision.md](collision.md).

## Decals

The default chunk's particle data also holds the decal system (footfalls, ripples): `UnusedDecalInt`, the `DecalUvPacket` (a VU1
packet of UV rectangles the game writes its GIF tag over), 16 `DecalTypeMarkers` (the tools' pointers, nonzero means a type follows)
and the `DecalTypes`. A decal type (`TwinDecalType`) is a 0x890 byte block: a DMA tag, 15 variants of 4 color keys (alpha in W) and 4
size keys (the time in W, the lifetime in the first one's), the variant count and the variants' names. The game DMAs a type into VU0
memory and runs a microprogram per decal, so what the variants' vectors do beyond the lifetime is read off their values. The retail
data has one type, with the variants "Ripple" and "FootFall".

## Limits

| What | Limit | Why |
|---|---|---|
| Particle systems of every loaded chunk together | 300 (`ParticleData.MaxLoadedSystems`) | The game's table; `ReadMainParticleSection` reads and drops systems past it. The default chunk's come first (255 on the PS2), and building a chunk warns when its systems and the default chunk's go past 300. |
| Emitters of every loaded chunk together | 768 (`MaxLoadedEmitters`) | Emitters past it aren't read. |
| Particles of a system | 1024 | `MaxParticleCount`'s ring. |
| Decal types | 16 | The default chunk's markers. |

## Tests

`ParticleFormatTests` (`TT Lab.Core.Tests/TwinTech`), `ParticleNamesTests` (`TT Lab.Core.Tests/Assets`),
`ParticleSimulationTests` (`TT Lab.Tests/Rendering`), `ParticleBlendModeTests`, `ParticleCurveEditorTests`,
`ParticleSystemFieldTests`, `ParticleSystemNameTests`, `ParticleTextureEditorTests`, `SurfaceParticleFieldTests`
(`TT Lab.Tests/Editor`).

## See also

- [materials-and-rendering.md](materials-and-rendering.md): render buckets, alpha presets, screen copies
- [../rendering/drawing-the-game.md](../rendering/drawing-the-game.md): how TT Lab draws particles
- [collision.md](collision.md): surfaces' particles

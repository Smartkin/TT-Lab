# Drawing the game

TT Lab's viewports try to show a chunk the way the PS2 game draws it: the same brightness, the same draw order, the same lookups of
the VU1 programs, the same texture levels, alpha test, scrolls, fog and level of detail. This page explains how each of those is
reproduced and where the code is. The game's behaviour itself is in
[../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md) and
[../game-reference/lights-and-shadows.md](../game-reference/lights-and-shadows.md); this page only repeats what's needed to follow
the code. For the passes and the draw order see [renderer.md](renderer.md).

## Where in the code

| File or type | What it reproduces |
|---|---|
| [`Factories/MaterialFactory.cs`](../../TT%20Lab/Rendering/Factories/MaterialFactory.cs) | Turns a `LabShader` into a `TwinMaterialDesc`: what the shader type means for drawing |
| [`UniformDescs/TwinMaterialDesc.cs`](../../TT%20Lab/Rendering/UniformDescs/TwinMaterialDesc.cs) | A shader's drawing values, what the material table's entry is made of |
| [`Media/Shaders/MainPass.vert`](../../TT%20Lab/Media/Shaders/MainPass.vert) | Lighting (`LitColor`), environment lookups (`EnvironmentUv`), billboards (`BillboardTurn`), cloth (`ClothOffset`), the sky's matrix |
| [`Media/Shaders/MainPass.frag`](../../TT%20Lab/Media/Shaders/MainPass.frag) | Texture times colour, the reflection surface, the alpha test, fog, editor shading |
| [`Media/Shaders/Includes/TwinMaterial.glsl`](../../TT%20Lab/Media/Shaders/Includes/TwinMaterial.glsl) | The material table entry (`twin_material`) |
| [`GsBlending.cs`](../../TT%20Lab/Rendering/GsBlending.cs) | The GS's blend presets and custom formulas as GL blend state |
| [`GsAlphaTest.cs`](../../TT%20Lab/Rendering/GsAlphaTest.cs) | The GS's alpha test and what failing fragments write (`AlphaFailDraw`) |
| [`GsTextureFiltering.cs`](../../TT%20Lab/Rendering/GsTextureFiltering.cs), [`TextureSamplers.cs`](../../TT%20Lab/Rendering/TextureSamplers.cs) | Mip level choice, filters and clamping |
| [`Materials/ShaderScroll.cs`](../../TT%20Lab/Rendering/Materials/ShaderScroll.cs), [`Materials/ShaderAnimationSampler.cs`](../../TT%20Lab/Rendering/Materials/ShaderAnimationSampler.cs) | Scrolls and shader animations |
| [`EnvironmentMapping.cs`](../../TT%20Lab/Rendering/EnvironmentMapping.cs) | The game's clip scale and the environment and metallic lookups in C# (for tests) |
| [`BillboardTurn.cs`](../../TT%20Lab/Rendering/BillboardTurn.cs) | The billboard turn in C# (for tests) |
| [`Lighting/`](../../TT%20Lab/Rendering/Lighting/) | `SceneLights` (gathering), `LightSet` (what a lit object gets), `LightAnchor` |
| [`GameFog.cs`](../../TT%20Lab/Rendering/GameFog.cs) | The fog tables, the PS2's and the Xbox's way |
| [`Passes/ScreenCopy.cs`](../../TT%20Lab/Rendering/Passes/ScreenCopy.cs) | The reflection surface's copy of the frame |
| [`Objects/LodVisual.cs`](../../TT%20Lab/Rendering/Objects/LodVisual.cs) | The level of detail the game draws |
| [`Particles/ParticleSimulation.cs`](../../TT%20Lab/Rendering/Particles/ParticleSimulation.cs), [`Objects/ParticleEmitter.cs`](../../TT%20Lab/Rendering/Objects/ParticleEmitter.cs), [`Passes/ParticlePass.cs`](../../TT%20Lab/Rendering/Passes/ParticlePass.cs) | Particles |
| [`Objects/Skydome.cs`](../../TT%20Lab/Rendering/Objects/Skydome.cs), [`Passes/SkydomePass.cs`](../../TT%20Lab/Rendering/Passes/SkydomePass.cs) | The sky |

## Brightness and colour

The GS multiplies a texel by a vertex colour as Ct · Cv >> 7, so a vertex colour of 128 leaves a texture as it is stored. TwinTech
decodes textures at twice what the GS gets, so their PNGs are the stored texture doubled. TT Lab therefore:

- uploads textures as their PNG pixels, unpremultiplied (`TextureService` from `TextureData.GetPixels`), with straight alpha like the
  GS: premultiplied pixels would darken every partly transparent texel and the edges filtering blends into see-through ones. The
  particle pages are uploaded the same way;
- multiplies the PNG by the vertex colour's bytes over 255 (an unlit vertex's colour, a lit one's `LitColor`). 255 then draws the
  PNG as it is, which is the GS's 2 × stored texture.

Checked against PCSX2 pictures taken from the game's own camera, Crash's fur against the unlit sand comes out at 0.575 of the sand's
brightness against the game's 0.60.

## Lights

Lit materials are the types `MaterialFactory.IsLit` names: StandardLit, LitSkinnedModel, LitEnvironmentMap, LitMetallic and
LitReflectionSurface. They're lit the way the game lights objects
([lights-and-shadows.md](../game-reference/lights-and-shadows.md#how-objects-are-lit)):

- `RenderContext.Lights` is a `SceneLights`: a chunk's viewport sets `SceneLights.Of(scenery)` (`SceneryDataObjects`, made again
  whenever a light changes), single models and the material preview keep `SceneLights.Default` (the `DefaultLights` a new chunk
  gets: a third grey ambient light at 4.5 and a third grey directional light at 3 from above).
- `SceneLights.At(position)` gathers a `LightSet`: the ambient plus the three strongest lights at the position, colours already
  times intensity times 0.5, exactly like `GatherStrongestLights`.
- The position is the object's: `LightAnchor.Of` finds the nearest `ILightAnchor` up the scene (an `OGI`) or the topmost parent, and
  `InstanceBuffer.LightSetOf` writes one set per object and frame (binding 5) for its instances to index. An object keeps its set
  while the lights and its position stay.
- `MainPass.vert`'s `LitColor` gives the vertex min(255, colour × (ambient + Σ colour × max(0, direction · normal))), neither vector
  normalized, skinned normals included. The clamped colour multiplies the texture's PNG like an unlit vertex's colour does
  (`LightSet.Shade` is the same in C#).

Without lighting (no lights, or a root without their bits) the game draws lit objects black; `SceneLights.From` gives
`SceneLights.None` then, and TT Lab draws them black too. A chunk keeps at most `SceneryData.MaxLights` lights.

The viewport also shows and edits the lights themselves: the Lights layer's `SceneryLightVisual`s (a sun icon, a directional light's
arrow the way its light goes, a point light's reach where its falloff halves the intensity, a spot light's cones), turned by the gizmo
through `LightDirectionRotation`, and the create menu's `CreateLight`. See [viewport-editing.md](viewport-editing.md).

The chunk's inspector edits the scenery's lighting. TwinTech's light classes are foreign types, so their editor attributes come from
`ForeignPropertyAttributes`: hints; `Enabled`, the bounds and leftovers hidden (the game never reads them); a spot light's angles in
degrees with its cone cosines following (`SpotConeCosineChange`, through `SpotLight.ConeCosines`); a light's colour picked as a colour
(`LightColorFieldViewModel`: the hue at full brightness, a picked colour stored adding up to what the light's did, the brightness left
to the intensity, the way the game's tools kept them). New lights start as `DefaultLights` (`DocumentMetadata.RegisterFactory`).

The characters' shadows aren't drawn: in the game the scripts give each character its shapes.

## Shader types

`MaterialFactory.GetTwinMaterialFromShader` turns each shader into the values `MainPass` draws by. What each type does in TT Lab:

| Type | In TT Lab |
|---|---|
| StandardUnlit, UnlitGlossy, Decal, UiShader | The texture times the vertex colour. UnlitGlossy draws exactly like StandardUnlit, as in the game: its gloss is the environment map after it. The UI magnifies linearly |
| StandardLit, LitSkinnedModel | Texture times `LitColor` |
| UnlitSkydome | Around the camera in the sky's pass ([below](#the-sky)) |
| LitEnvironmentMap, UnlitEnvironmentMap | `twin_material.env_map` 1: the picture read at the environment lookup instead of the UVs |
| LitMetallic | `env_map` 2: the metallic lookup |
| LitReflectionSurface | The copy of the frame at the pixel moved by the normal (`ReflectDist`, [below](#the-reflection-surface)) |
| UnlitClothDeformation, UnlitClothDeformation2 | Vertexes moved by `ClothOffset` (`deform_mode`, `deform_speed`, `deform_amplitude`) |
| UnlitBillboard | Turned to the camera when the model is placed ([below](#billboards)) |
| ColorOnly | TT Lab's own volumes use it (unfogged); the game's shadow volumes aren't drawn |

### Environment maps and metallic shaders

The game's lookups go through the object's clip matrix, which scales the camera's axes by the game's lens (45° on 4:3), not by TT
Lab's editor lens (60°). So:

- `EnvironmentMapping.ClipScale` is the game lens's scale, handed to the shaders as `GameClipScale`.
- `MainPass.vert`'s `EnvironmentUv` works the lookups out on the view's axes as the game's camera has them, with GL's view x turned
  around because TT Lab's frame is shown mirrored, then scales them by `GameClipScale`. The picture is read there instead of at the
  UVs and scrolled like them. A sphere looks the same from every side.
- `EnvironmentMapping`'s methods are the same lookups in C#, which `EnvironmentMappingTests` checks.
- For a turned billboard the lookups use the model's matrix, not the turned one (`lookupMatrix`): the game turns only the matrices a
  placed model is drawn with, its eye and clip matrix stay the model's.

The Blender add-on's materials do the same lookups ([../blender-addon/materials.md](../blender-addon/materials.md)).

### The reflection surface

LitReflectionSurface draws a 256 by 256 copy of the frame drawn so far (`Passes/ScreenCopy`), never its own texture. The copy is taken
once per material, as its first draw comes in the scene's order (`PassEntry.CopiesScreen`, like the game's `WriteScreenCopy`), so it
holds whatever buckets and materials came before. `MainPass.frag` reads it at the pixel's place moved by `FloatParam[0]` × C(N)
(`ReflectOffset`, on the game's screen axes), times the lit colours with 128 as 1 (the copy isn't halved like a texture).

### Billboards

The game only turns placed models (scenery meshes, LOD levels, dynamic scenery) with a billboard shader, about their up axis, as a
reflection that keeps their local +X on the right of the screen. TT Lab does the same:

- Where scenery placements, LOD levels and dynamic scenery make their meshes, a mesh that `Mesh.IsPlaced` with a billboard shader
  gets the turn mode `InstanceBuffer.BillboardTurn`.
- `MainPass.vert`'s `BillboardTurn` builds the turn from the camera's place in the model's space (the rigid inverse of the model's
  matrix) and applies it before the placement's matrix. `Rendering/BillboardTurn.cs` is the same in C# for `BillboardTurnTests`.
- Objects' parts never turn, whatever their shader.

The editor's icons (`BillboardSet`) are another thing: they face the view (`InstanceBuffer.FacesView`).

### Cloth

`MainPass.vert`'s `ClothOffset` moves each vertex like the VU1 programs 0x21 and 0x1E: a wave per axis whose row is the low 4 bits
of the float bits of the scaled coordinate (`floatBitsToInt`), so vertexes at the same spot move together. The game's phases start at
random angles; TT Lab uses fixed pseudo-random ones.

## Blending

`GsBlending` turns the game's blend presets (`TwinShader.AlphaBlendPresets`) into GL's equation and factors for materials and particles:
Mix, Add, Subtract, Brighten, Darken, Scale, and the PS2's zeros past them (the source as it is). Brighten (Cd · As + Cd) multiplies
what's behind by one plus the source alpha, which GL only has as the destination colour times the source, so the fragment hands its
alpha over as its colour for it. A shader's custom formula (A − B) · C + D goes through `GsBlending.ApplyFormula`: every formula whose
factors come out as 0, 1, C, 1 − C (or −C) is exact, the others (Cs · (C + 1)) are drawn with 1 in place of C + 1.

## Alpha test

`GsAlphaTest` reproduces the GS's test:

- The GS's alpha of a fragment is TT Lab's alpha times 127 rounded down, 128 being 1, compared with the reference byte by the method
  (`GsAlphaTest.MethodOf`; `MainPass.frag`'s `AlphaPasses`).
- `GsAlphaTest.FailDrawOf` decides what a failing fragment does, by what it writes next to the passing ones (`AlphaFailDraw`):
  - **Left out**: KEEP, or ZB_ONLY without depth writes.
  - **Drawn with the passing ones**: FB_ONLY without depth writes.
  - **Apart**: FB_ONLY and RGB_ONLY while the shader writes depth, RGB_ONLY without alpha, ZB_ONLY writing only depth.

GL can't leave a write alone for some fragments of one draw, so a part whose failing fragments go apart is drawn twice, a triangle at
a time like the GS writes them: the triangle's passing fragments with the material's writes, then its failing ones with their AFAIL's
(`RenderBatch.DrawApart`, `TwinMaterial.BeginPassing`/`BeginFailing`, `ModelLayout.frag`'s `AlphaSubpass` 1 and 2). A flat part
(`MeshBuilder.IsFlat`, no triangle over another, like the school's billboards) or one of more than 256 triangles is drawn an instance
at a time instead. Such batches stay out of indirect draws.

Drawn instance by instance instead of triangle by triangle, an earlier triangle's failing texels would cover later triangles behind
them, which shows through objects such as the nitro crate's broken pieces.

## Texture sampling

`GsTextureFiltering` and `TextureSamplers` give each shader the GS's sampling:

- The magnifying filter is the shader's filter bit (the UI's always linear).
- Types that minify through mips (`GsTextureFiltering.MinifiesThroughMips`) pick the level by distance alone,
  LOD = log2(clip w) · 2^L + K (`GsTextureFiltering.Lod` reads L and K the way the game ORs them in), the nearest level filtered
  bilinearly, from as many levels as the PS2 build gives the texture (`PS2AnyTexture.LevelsOf`, down to 8 pixels). GL averages
  levels; this doesn't.
- The other types (the sky, LitEnvironmentMap, the metallic, reflection surface, particle and decal types) draw the largest level.
  UnlitEnvironmentMap and the UI's go through mips.
- The metallic and UI types and the screen copies clamp (`GsTextureFiltering.ClampsCoordinates`).

## Scrolls and shader animations

`ShaderScroll` gives a shader's UV offset at a time, like the decomp's `UpdateShader`: `Scroll` wraps the phase, `SineSway` is its
sine, `CosineSway` its cosine into V's offset (V's own scroll takes over). The material table works the offsets out once a frame for
the scrolling materials (`MaterialTable.Prepare`), and `TwinMaterial` adds them to the UVs and the environment lookups (`uv_offset`).

Shader animations' U and V tracks play through `ShaderAnimationSampler`, sampled at `RenderContext.Time` for the `FromAnimation`
scrolls. The colour tracks only set the shader's colour in the game, which no program reads, so TT Lab doesn't tint by them. The
material's inspector edits animations on a timeline (`ShaderAnimationEditorViewModel`, `Controls/ShaderAnimationTimeline`); see
[../editor/inspector.md](../editor/inspector.md).

## The sky

Every type 10 shader is drawn in the sky's pass around the camera (`FollowsCamera` in `MainPass.vert`, which keeps only the camera's
translation in the model matrix), in the order of the sky's meshes and parts, into a half size buffer copied over the frame
(`Renderer.RenderSkydome`), before the level, whose depth stays clear. That's the game's sky, half resolution included. A type 10
material on anything else in the game draws with the last sky's matrix; TT Lab draws it around the camera too. The final copy
drops the frame's alpha (`ScreenHorizontalFlip.frag`), which a subtracting sky would otherwise make see-through.

## Fog

`GameFog` is a chunk's fog: one of the executable's 8 tables (the scenery's `Fog`, see `SceneryFog`) and whether the chunk is the
Xbox version's. `SceneryDataFog.GetFog` (an extension of `SceneryData`, next to its provider) makes it by the chunk's version, and the
chunk's provider sets it as `RenderContext.Fog`. Only a chunk's viewport has fog; it also clears the frame black like the game, the
others clear grey.

- `Renderer.BindFogTable` uploads the table's texels (`GameFog.Texels`) at unit 7 (`FogTable`).
- **PS2** (`FogMode` 1): `MainPass.frag` works out the game's depth of the fragment (the game lens's near 0.1 and far 1500) and
  fogs the fragments of materials in buckets 0 to 3 (`GameFog.LastFoggedBucket`; `twin_material.fog` is 2 for them), nothing nearer
  than about 25.6 units. The sky and the cleared background get entry 0's colour in a pass of their own
  (`Renderer.RenderBackgroundFog`, `ScreenFog.frag`).
- **Xbox** (`FogMode` 2): every 3D material's fragments blend the ramp by the clip depth times 0.02; the sky reads the ramp's end.
- TT Lab's own visuals (volumes, icons, built-in shapes: shaders with a `ForcedShaderName`) and ColorOnly aren't fogged.

Checked by distant trees on the beach: (64, 56, 37) against the game's (64, 53, 33).

## Levels of detail

A chunk's LODs (its scenery's and its links') are `LodVisual`s with a child per level. Before the batches gather their instances,
`Renderer.PrepareInstances` has each choose its level on the render thread (`LodVisual.ChooseLevel`): the camera's squared distance to
the middle of the box the LOD is culled by picks the first mesh up to the first switch distance and the next one past each switch
(`LodVisual.LevelAt`, the game's `LodMeshAt`, compared as the game's unsigned integer).

The game also draws nothing nearer than the nearest or farther than the farthest distance (-1 none). The viewport only does that
while its toolbar's LOD culling button is on (`ViewportViewModel.CullsLods` → `RenderContext.CullsLods`, the
`UiPreferences.ViewportLodCulling` preference every viewport follows, off by default): an editor that hides most of a level seen from
afar isn't helpful. Prefab pictures and previews draw the closest level.

## Particles

Chunk viewports run their emitters' systems and draw them like the game (the particle facts are in
[../game-reference/particles.md](../game-reference/particles.md)):

- `ParticleSimulation` runs every system in frames of 1/60 s. It reads the systems and emitters every frame (their curves sampled at
  the game's 64 steps once a frame, `ParticleSimulation.PrepareSteps`) and lines its cycle up again when the timing changes
  (`ParticleSimulation.Rephase`), so every edit shows at once.
- The emitters (`Objects/ParticleEmitter`) queue their particles. `ParticlePass`, between the scene's two passes (bucket 22, after the
  level's own materials of it), draws them at its end in the game's order of blend modes, each with its blending
  (`ParticleEmitter.DrawQueued`, `Particle.vert`/`.frag`; mode 2 takes the page material's preset, `ParticleData.GetPageBlends`).
- The Distortion particles' hexagons are drawn over a copy of the frame (`ParticleDistortion.vert`/`.frag`).
- What the game never draws is left out (`ParticleBlendModes.IsDrawn`: only modes 0 to 3 of draw list 0, and the Distortion particles,
  mode 7, are drawn).
- The pages are the default chunk's three texture pages.
- The default chunk's viewport plays every default system on a grid, ignoring the camera's distance
  (`Rendering/Providers/DefaultParticleDataObjects`); chunks' emitters come from `ParticleDataObjects`.

## What isn't like the game

- The characters' shadows (the scripts give each character its shapes).
- The 16 bit dithered output and the PS2's frame size.
- The Xbox version's colours: drawn the PS2's way but for the fog.
- The draw order's small differences listed in [renderer.md](renderer.md#the-scenes-order).
- A scene doesn't follow a material edited in another editor until its batches are made again.
- The editor's camera has its own 60 degree lens.

## Rules and pitfalls

- Keep the C# twins of shader math (`EnvironmentMapping`, `BillboardTurn`, `LightSet`, `GameFog`, `ShaderScroll`, `GsAlphaTest`,
  `GsTextureFiltering`) and the GLSL in step: the tests only check the C#.
- Anything screen-related in the shaders must remember that TT Lab's frame is mirrored before it's shown: GL's view x is the game
  screen's left.
- Don't premultiply textures. Alpha is straight, like the GS's.
- A new lit shader type goes into `MaterialFactory.IsLit`, the Blender add-on's lit types (`gs_material`), and the emit colour checks
  ([../models/README.md](../models/README.md#emit-colours)).
- The vertex colour scale is 255 for "the PNG as it is". Don't scale lit colours by 255/128 again.

## Tests

In [`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/): `GsDrawingTests` (blending, alpha test, what's drawn apart, texture
levels, scrolls), `EnvironmentMappingTests`, `BillboardTurnTests`, `SceneLightsTests`, `GameFogTests`, `LodVisualTests`,
`ShaderAnimationSamplerTests`, `MaterialTableTests`, `ParticleSimulationTests`. In [`TT Lab.Tests/Editor/`](../../TT%20Lab.Tests/Editor/):
`SceneryFogTests`, `SceneryLightEditingTests`, `ParticleBlendModeTests`.

## See also

- [../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md), [../game-reference/lights-and-shadows.md](../game-reference/lights-and-shadows.md),
  [../game-reference/particles.md](../game-reference/particles.md), [../game-reference/scenery.md](../game-reference/scenery.md)
- [renderer.md](renderer.md): passes and the draw order
- [../blender-addon/materials.md](../blender-addon/materials.md): the same drawing in Blender's node trees

# The renderer

This page explains how a frame's draws are organised: instances, batches, passes and the order they're drawn in, the GL state cache
and the material table, the shared vertex pool and indirect draws, how meshes made again are let go of, and the special passes (sky,
volumes, previews, particles, editor primitives). Read it when you add something that draws, change how a pass works, or chase a
performance or leak problem in a viewport. For the context, threads and the frame's outline see [README.md](README.md); for what the
materials look like see [drawing-the-game.md](drawing-the-game.md).

## Where in the code

| File or type | What it does |
|---|---|
| [`Renderer.cs`](../../TT%20Lab/Rendering/Renderer.cs) | The frame: `PrepareInstances`, `RenderSkydome`, `RenderBackgroundFog`, `PerformPass`, `RenderPrimitives`, releasing forgotten meshes |
| [`RenderBatch.cs`](../../TT%20Lab/Rendering/RenderBatch.cs) | Every mesh of one model, drawn with one instanced draw per shader of its material |
| [`Buffers/InstanceBuffer.cs`](../../TT%20Lab/Rendering/Buffers/InstanceBuffer.cs) | The frame's instances (model matrix, colour, light set, turn mode) in a storage buffer |
| [`Buffers/ModelBuffer.cs`](../../TT%20Lab/Rendering/Buffers/ModelBuffer.cs) | A model's vertexes and its material's looks, the pass each shader goes in |
| [`Buffers/VertexPool.cs`](../../TT%20Lab/Rendering/Buffers/VertexPool.cs), [`Buffers/RangeAllocator.cs`](../../TT%20Lab/Rendering/Buffers/RangeAllocator.cs) | One vertex buffer for every model of a context |
| [`Services/PassService.cs`](../../TT%20Lab/Rendering/Services/PassService.cs) | The passes, what each draws and in which order (`PassEntry`) |
| [`Services/SceneOrder.cs`](../../TT%20Lab/Rendering/Services/SceneOrder.cs) | Sorts the scene's draws in the game's order |
| [`Services/BatchService.cs`](../../TT%20Lab/Rendering/Services/BatchService.cs) | `BatchStorage`: the batches of a scene, keyed by model and preview |
| [`Services/MeshService.cs`](../../TT%20Lab/Rendering/Services/MeshService.cs), [`Services/RenderCache.cs`](../../TT%20Lab/Rendering/Services/RenderCache.cs) | Meshes by URI, forgotten and released once undrawn |
| [`Services/TextureService.cs`](../../TT%20Lab/Rendering/Services/TextureService.cs), [`Services/MaterialService.cs`](../../TT%20Lab/Rendering/Services/MaterialService.cs) | Textures and materials by URI |
| [`Factories/MeshFactory.cs`](../../TT%20Lab/Rendering/Factories/MeshFactory.cs), [`Factories/MaterialFactory.cs`](../../TT%20Lab/Rendering/Factories/MaterialFactory.cs) | Make meshes and materials of assets' data |
| [`MeshBuilder.cs`](../../TT%20Lab/Rendering/MeshBuilder.cs) | Vertex layouts and buffers of models |
| [`GlStateCache.cs`](../../TT%20Lab/Rendering/GlStateCache.cs) | Every piece of GL state the renderer sets, never read back from GL |
| [`Materials/TwinMaterial.cs`](../../TT%20Lab/Rendering/Materials/TwinMaterial.cs), [`Materials/MaterialTable.cs`](../../TT%20Lab/Rendering/Materials/MaterialTable.cs) | A material's GL state and its entry in the material table |
| [`IndirectDraws.cs`](../../TT%20Lab/Rendering/IndirectDraws.cs), [`BindlessTextures.cs`](../../TT%20Lab/Rendering/BindlessTextures.cs) | Many batches in one `glMultiDrawArraysIndirect` call |
| [`Shaders/KnownUniform.cs`](../../TT%20Lab/Rendering/Shaders/KnownUniform.cs) | Uniforms whose locations are resolved when a program links |
| [`Passes/`](../../TT%20Lab/Rendering/Passes/) | `GenericPass`, `SkydomePass`, `ParticlePass`, `VolumePass`, `PreviewPass`, `BillboardPass`, `ScreenCopy` |
| [`PrimitiveRenderer.cs`](../../TT%20Lab/Rendering/PrimitiveRenderer.cs) | The editor's immediate visuals |
| [`Media/Shaders/MainPass.vert`](../../TT%20Lab/Media/Shaders/MainPass.vert), [`MainPass.frag`](../../TT%20Lab/Media/Shaders/MainPass.frag), [`Includes/`](../../TT%20Lab/Media/Shaders/Includes/) | The scene's program (`Generic`) |

## Instancing

Every draw of the scene is instanced. Before any pass runs, `Renderer.PrepareInstances` has every `IInstancedRenderable` (each
`RenderBatch`, each `BillboardSet`) write its instances into `RenderContext.Instances`, a storage buffer at binding 0
(`Includes/ModelLayout.vert`). An instance is a model matrix, a colour, the index of its light set and a turn mode
(`InstanceBuffer.NoTurn`, `BillboardTurn` for placed models drawn with a billboard shader, `FacesView` for the editor's icons). The
shaders find their instance at `gl_BaseInstance + gl_InstanceID`.

Lit materials also need the lights at their object. Light sets (an ambient colour and three directions with colours) go into a
second storage buffer at binding 5. `InstanceBuffer.LightSetOf(renderable)` gathers one per object and frame, at the nearest light
anchor up the scene (an `OGI`) or the topmost parent, and an object keeps its set while the scene's lights and its position stay
(`Renderable.AnchorLight`). See [drawing-the-game.md](drawing-the-game.md#lights) for the lighting itself.

### Batches

A `RenderBatch` holds every mesh of the scene that draws the same model (`ModelBuffer`) and draws them with one instanced draw per
shader of the model's material. Meshes that need uniforms of their own (`Mesh.RequiresIndividualDraw`: skins and blend skins, whose
bones and weights are uniforms) get a draw each.

Gathering every mesh of a big scene every frame took longer than drawing it, so batches keep their instances between frames:

- A batch of unlit meshes keeps its instances where it wrote them (`InstanceBuffer.Keep`, `RenderBatch.PrepareKeptInstances`)
  until one of its meshes changes what it draws: moved, shown or hidden, recoloured, joined or left the batch. The mesh tells it
  (`Mesh.OnDrawnChanged` → `RenderBatch.MarkChanged`, which queues the batch on the context), and the next frame writes its
  instances again.
- Lit batches (their light sets are the frame's), batches with meshes drawn on their own and billboards write theirs every frame,
  after the kept ones (`RenderBatch.IsFrameBatch`).
- An emptied batch gives its kept range back. `BatchStorage` keeps every batch, so a model that's drawn again reuses it.

What the UI thread sets on renderables (transforms, a skin's bones, a blend skin's weights) reaches the render thread through the
context's queue: `Renderable.QueueRenderTransform` from any thread, applied by `RenderContext.FlushRenderTransforms` after every
frame and before a picture is taken. Only the renderables that changed are applied.

## Passes and the draw order

The game draws its 28 render buckets one after the other, every shader type mixed, blended or not, and sorts nothing by depth (see
[../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md#render-buckets-and-draw-order)). TT Lab
draws the scene the same way. `PassService` makes these passes, run in this order by `Renderer.DoRender`:

| Pass (`PassService` name) | Priority | Draws |
|---|---|---|
| `UnlitSkydome` (`SkydomePasses`) | -10 | Every shader of type 10 (the sky), into a half size buffer |
| `SCENE` (`ScenePass`) | 1 | The scene's draws of buckets 0 to 22, in the game's order |
| `PARTICLES` (`ParticlePass`) | 2 | The particle emitters, in the game's order of blend modes |
| `LATE_SCENE` (`LateScenePass`) | 3 | Buckets 23 to 27, then TT Lab's own see-through visuals (`RenderBuckets.EditorVisuals`, bucket 28) |
| `VOLUME_INSIDES`, `VOLUME_OUTSIDES` | 40000, 40001 | Triggers' and cameras' boxes |
| `PREVIEW`, `PREVIEW_SILHOUETTE` | 60000, 60001 | What's about to be placed |
| `CUSTOM_BILLBOARDS` | 100000 | The editor's icons |

Then `RenderPrimitives` draws the editor's primitives.

A pass's draws are `PassEntry`s: a renderable drawing itself (`Shader` -1, like the camera, which is in every pass) or one shader of
a batch's material (`RenderBatch.RenderShader`, which binds that shader's state with `ModelBuffer.Bind(shader)`).
`PassService.RegisterBatch` puts each shader of a batch where it goes: the sky's pass for type 10 shaders
(`ModelBuffer.NamedPassOf`, ordered by `ModelBuffer.SkyPriorityOf`), the scene's first pass for buckets up to 22, the late pass for
the rest. A preview batch goes into the two preview passes instead.

### The scene's order

`SceneOrder.Order` sorts a pass's scene draws by the key the game's own submission gives them:

```mermaid
flowchart TD
    A[Draw: bucket, direct?, material, model rank, shader, game model, part] --> B{Bucket}
    B --> C[Skins and blend skins first,<br/>as submitted]
    B --> D[Other materials in the order of<br/>their first draw]
    D --> E[All draws of a material together:<br/>game model after game model by first draw]
    E --> F[A model's parts one after the other,<br/>each with every shader in turn]
```

- **Bucket** first, lowest first.
- Within a bucket, **skins and blend skins** come first in the order they were submitted (the game draws them straight into the
  bucket).
- Then every other **material in the order of its first draw**, all of its draws together.
- A material's draws go **model after model** by their first draws. The model rank is `RenderBatch.Sequence`, the order the batch was
  made in, which stands for the game's submission order.
- The game builds one model of all placements of the same parts and materials, while TT Lab makes each placement a model of its own.
  So draws are grouped by the game's model: `ModelBuffer.GameModel`, a hash of the parts' vertexes and materials given by
  `MeshFactory.GiveGameModel`, with each part's place in it (`PartIndex`).
- Each draw has every **shader of the material in turn**.

The model rank only stands for the game's order if objects are made in the game's order: the game submits the sky, the camera
chunk's scenery in its tree's order, the linked chunks' sceneries, then the instances. `LevelChunkObjects` makes a chunk's scenery
and links first whatever order the chunk lists its resources in (an Xbox chunk lists its instances first).

Known differences from the game, all of which leave retail frames looking the same:

- The game opens a new block of a model's instances every 8 to 18 placements in view; TT Lab draws all of a model's placements
  together.
- The game lists only the materials it draws in a frame; TT Lab goes by every batch, including LOD levels not drawn and what the game
  would cull.
- A dynamic model is drawn at its tree cell in the game, after the placements in TT Lab (the retail blended ones are additive, whose
  order doesn't show).
- A scene doesn't follow a material edited in another editor: its passes, order and looks are fixed when its batches are made.

## GL state

Go through `RenderContext.State` (`GlStateCache`) for blending, depth, culling, polygon mode, colour mask, stencil, programs,
textures (`TextureBuffer.Bind`), samplers and vertex arrays. The cache skips calls that change nothing, and nothing in the render path
may read GL state back: `glGet*` stalls the driver.

- `ForgetBindings` runs at the start of every pass, so a pass's first texture, sampler and vertex array bind is always made (code
  outside the cache may have bound something).
- Materials set their state and leave it. `Renderer.PerformPass` puts blending, the depth mask, the colour mask, the depth function
  and unit 0's sampler back at the end of a pass, only when a material was bound during it (`GlStateCache.MaterialBinds` counts
  them). Putting the state back after every draw would turn blending off and on around every opaque draw.
- `ForgetTexture` and `ForgetVertexArray` must be called before deleting one: GL unbinds it, and its name can come back for a new
  object.
- The stencil is only used by the preview passes; outside them it always passes and writes nothing (`GlStateCache.SetStencil`).

Uniforms set every frame or every draw are `KnownUniform`s, whose locations are resolved once when the program links.

### The material table

The `Generic` program reads a material's values from the context's material table (`Materials/MaterialTable`, a storage buffer at
binding 6, `TwinMaterialEntry` in [`Includes/TwinMaterial.glsl`](../../TT%20Lab/Media/Shaders/Includes/TwinMaterial.glsl)); a draw only
sets the entry's index (`MaterialEntry`). As uniforms, a material's values were 17 calls for every batch drawn.

- Materials of the same values share an entry (`MaterialTable.Key`; the scroll values only count for materials that scroll).
- Scrolling materials get the UV offset of the frame's time before the frame is drawn (`MaterialTable.Prepare`).
- Editing a material makes an entry of every value it goes through, so past `MaterialTable.MostEntries` (16384) the table starts over
  before a frame. Its `Generation` goes up, and every `TwinMaterial` looks its entry up again (`TwinMaterial.Resolve`).

## The vertex pool and indirect draws

Every model's vertexes are in one buffer per context (`VertexPool`): one vertex array of the rigid vertex layout, every model drawn
from its `FirstVertex`, ranges handed out and taken back by `RangeAllocator`. A vertex array per model made every draw switch arrays,
which cost the driver more than the draw. Models made again in place (the collision, the material preview, blend skins) keep a
buffer of their own (`MeshBuilder`'s `ownBuffer`), so `ModelBuffer.IsPooled` is false for them.

With bindless textures (`BindlessTextures.Of`: `GL_ARB_bindless_texture`, plus `GL_NV_gpu_shader5` for texture handles that differ
between the draws of one call, which NVIDIA's drivers have), `RenderContext.DrawsIndirect` is on and the passes' batches are drawn
with `glMultiDrawArraysIndirect` (`IndirectDraws`):

- Batches in a row of a pass whose materials set the same GL state (`TwinMaterial.DrawsLike`) are one call. Every draw of it reads its
  material entry and texture handle at `DrawBase + gl_DrawID` (a storage buffer at binding 7).
- What can't be drawn that way is drawn as before, in its place: the camera, billboards, skins, previews, models with a buffer of
  their own, materials without a texture, materials that draw the fragments failing their alpha test apart
  ([drawing-the-game.md](drawing-the-game.md#alpha-test)), and the first draw of a material taking a copy of the frame.
- The calls are made again when the passes' renderables, the material table, a texture's handles or which batches draw meshes on
  their own change (`PassService.Version`, `RenderBatch.DrawnAloneVersion`). Otherwise only the draws of the batches written this
  frame change.

Without bindless textures every batch is a draw of its own. On a large chunk (about 3400 draws in 55 calls) this took the render
thread from over 18 ms a frame to about 2 ms in Release builds.

## How meshes are let go of

A context's meshes are kept by URI (`MeshService`, a `RenderCache<Mesh>`) and handed out until they're forgotten:

- `MeshService.Forget(uris)`: the next request makes the mesh again (an OGI's material slots changed, data replaced whole).
- `MeshService.ForgetWhenUndrawn(uris)`: the mesh stays while something still draws it and goes once nothing does.

`MeshService.ReleaseUndrawn` runs on the render thread once the render queue is done (`RenderContext.RenderQueueProcessed`, which
hidden tabs raise too), and only after a mesh left the scene or more got forgotten (`BatchStorage.Removals`,
`MeshService.ForgottenVersion`). It releases what the forgotten, undrawn meshes were drawn from: their models' vertex pool ranges or
own buffers (`ModelBuffer.Release`), a blend skin's offsets texture (`Mesh.ReleaseBuffers`). Their batches are dropped from
`BatchStorage` (`BatchStorage.Drop`), from the frame's batches and from the passes (`PassService.UnregisterBatches`, which takes a
whole set at once: a scenery's thousands one by one would go through every pass's draws for each).

Meshes join their batches as they're added to the scene, and a rebuild takes the old objects out and puts the new ones in within one
render action, so nothing released is drawn again. `BatchStorage` asserts it.

When data is replaced whole (a model Blender wrote, or undoing or redoing that), `ViewportViewModel.ForgetMeshesOf` forgets the
meshes of the asset's own URI. Its parts are internal assets whose URIs are made of their content (`SerializableAsset.SetData`
appends the data's hash to an internal asset's name), so the parts the new data still has keep their meshes and the others go once
nothing draws them. Without this, every save from Blender would add another copy of a scenery's vertexes to the GPU and another set of
empty batches to the passes until the tab closed. A kept part keeps the material looks it was made with.

### Data replaced while a scene is built

Replacements that arrive while a scene is being built (the context exists but `_renderInit` isn't set) aren't dropped
(`ViewportViewModel.RememberReplacedWhileBuilding`). A picture's refresh is queued, so it runs after the render action building the
scene. A model another document replaced (found by `ViewportObject.Draws`) or the scene's own document replaced (by its node) is
remembered, and once `FinalizeSceneInit` has run its objects are forgotten and made again
(`RebuildWhatWasReplacedWhileBuilding`, after what's inspected got selected).

## Special passes

### The sky

Every type 10 shader is drawn in the sky's pass, around the camera (`FollowsCamera` in `MainPass.vert` keeps only the camera's
translation), in the order of the sky's meshes and parts (`ModelBuffer.DrawOrder`), into a half size framebuffer that
`Renderer.RenderSkydome` copies over the whole frame with nearest filtering. The level's depth stays clear, so it always draws over
the sky. The final copy ignores the frame's alpha (`ScreenHorizontalFlip.frag`): GL blends alpha along with colour, and a sky
subtracting its sun left pixels the window showed through. See [drawing-the-game.md](drawing-the-game.md#the-sky).

### Particles

`ParticlePass` draws what the emitters queued, at its end, in the game's order of blend modes, between the scene's two passes. See
[drawing-the-game.md](drawing-the-game.md#particles).

### Volumes

Triggers' and cameras' boxes are volumes (`LabURI.Volume`), seen through. `VolumePass` draws them after the scene and its particles
without writing depth, first their insides (culling front faces) and then their outsides (culling back faces), so every pixel blends
the same faces whatever order the triangles are in. Their faces are wound counter-clockwise seen from outside, like `PrimitiveMeshes`,
which GL takes as front faces; only `FrameCamera` mirrors.

### Previews

What's about to be placed (a prefab or game object dragged over a scene) is under a renderable that `DrawsAsPreview`. Its meshes
get batches of their own: `BatchStorage` keys batches by model and `Renderable.IsInPreview`, because a batch draws every mesh of its
model in one draw, the scene's included. `PreviewPass` draws them in two passes once the depth is complete:

1. `PREVIEW`: with their materials' shaders (`ModelBuffer.Bind(shader)`; the pass has no shader of its own), marking the pixels they
   show on in the stencil.
2. `PREVIEW_SILHOUETTE`: again without the depth test, where the stencil isn't marked, in the instances' colour (`DiffuseOnly`, a
   see-through tint), incrementing the stencil so every hidden pixel is blended once however many triangles cover it.

This is why the output framebuffer has a stencil (`Depth24Stencil8`).

### Billboards

`BillboardSet` batches the editor's icons, which face the view (`InstanceBuffer.FacesView`), in `CUSTOM_BILLBOARDS`. They aren't the
game's billboard shader, which turns placed models the game's way
([drawing-the-game.md](drawing-the-game.md#billboards)).

### Editor primitives

`PrimitiveRenderer` draws editor visuals immediately, every frame: thick anti-aliased lines and polylines, boxes, spheres, cones,
cylinders, quads, discs and grids (one quad each, the lines worked out per pixel). Each goes into a layer (`PrimitiveLayer`):
`World` (depth tested), `WorldXRay` (faint where hidden) or `Overlay` (always on top). Submit from
`IPrimitiveRenderable.DrawPrimitives` (picked up when the renderable is registered for rendering) or from a handler of
`Renderer.DrawPrimitives`, both on the render thread. `Renderer.DrawEditorPrimitives` turns the editor's own (cursor, selection,
grids) off for pictures.

### Editor shading of the collision

Collision has nothing to light it by: its material is unlit and its colours are the surfaces'. Its buffers draw with the editor's
flat shading (`ModelBuffer.EditorShading`, `TwinMaterialDesc.EditorShading`, `twin_material.editor_shading`): `MainPass.frag` takes
the triangle's normal from the position's derivatives, before the alpha test can discard any fragment, and lights it from above and
from the eye, whichever way it faces.

### Material previews

Materials have a viewport (`[SupportsViewport]`, provider `Rendering/Providers/MaterialDataObjects`): a sphere standing on the floor
drawn with the material (`Rendering/Objects/MaterialPreview`, `MeshFactory.CreateMaterialPreview`). Its vertexes have the colours the
game's models of the kind mostly have: 128 for the lit types (lit by the default lights), 255 for the rest. When the material's data
changes it's updated in place on the render thread (`ModelBuffer.ReplaceMaterial` makes its looks again and moves the batch to the
passes its shaders now draw in); a new sphere is only made when the material turns lit or unlit.

## Rules and pitfalls

- Draw through batches and passes; don't issue GL draws from a renderable's `Render` unless it really is a one-off. Anything drawn
  outside the pass system is drawn outside the game's order.
- A new `IInstancedRenderable` writes its instances in `PrepareInstances`; anything that changes what a kept batch draws must call
  `MarkChanged`, or the batch keeps drawing last frame's instances.
- A mesh must leave the scene before its model is released. Rebuilds do the removal and the addition in one render action.
- Never put game materials in `RenderBuckets.EditorVisuals`; it exists so TT Lab's own see-through markers draw after everything of
  the game.
- Use `ForgetTexture`/`ForgetVertexArray` before deleting GL objects bound through the cache.
- The triangle winding of the editor's own volumes and primitive meshes is counter-clockwise from outside; mirrored output is the
  `FrameCamera`'s business, never the meshes'.

## Extending it

- **A new kind of drawn object**: make its meshes through `MeshFactory`/`MeshService` so they're batched and released, put it under a
  viewport object made by a provider ([viewport-editing.md](viewport-editing.md#providers)), and let its material decide its pass.
- **A new pass**: add it to `PassService`'s constructor with a `PassPriority`, put it into one of the pass lists the renderer draws,
  and register renderables with `RegisterRenderableInPasses`. Keep TT Lab's own passes after the game's.
- **A new per-draw uniform**: add a `KnownUniform`; for per-material values add a field to the material table's entry (both the C#
  entry and `TwinMaterial.glsl`) and to `MaterialTable.Key`.

## Tests

In [`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/):

- `SceneOrderTests`: the game's draw order.
- `SkydomePassTests`: which pass a shader goes into and the sky's order.
- `RenderCacheTests`: meshes forgotten, kept while drawn and released.
- `MaterialTableTests`: shared entries, keys, starting over.
- `RangeAllocatorTests`: the vertex pool's ranges.
- `GsDrawingTests`: blending, alpha test and what's drawn apart.
- `DynamicSceneryBoundsTests`: the dynamic scenery's boxes.

## See also

- [README.md](README.md): contexts, threads, the frame
- [drawing-the-game.md](drawing-the-game.md): what the materials, lights, sky, fog and particles do
- [../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md): the game's buckets and order

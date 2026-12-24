# Rendering overview

TT Lab draws its 3D views with its own OpenGL 4.6 renderer, built on Silk.NET and shown inside Avalonia. This page covers how a
viewport is put together: who owns the GL context, which thread does what, how frames reach the screen and what you may touch from
where. Read it before you change anything under [`Rendering/`](../../TT%20Lab/Rendering/) or a viewport's view model.

The other pages of this section go deeper:

- [renderer.md](renderer.md): instancing, batches, passes and the draw order, the GL state cache, the vertex pool and indirect
  draws, how meshes are let go of, the preview, volume and sky passes.
- [drawing-the-game.md](drawing-the-game.md): how TT Lab reproduces the game's look (materials, lights, sky, fog, LODs, particles).
- [viewport-editing.md](viewport-editing.md): viewport objects and their providers, selection, the gizmo, cameras, scenery mode,
  collision editing.

## Where in the code

| File or type | What it does |
|---|---|
| [`Controls/ViewportHost.cs`](../../TT%20Lab/Controls/ViewportHost.cs) | Owns a viewport's GL context, its render thread and its last frame for as long as the editor is open |
| [`Controls/Viewport.cs`](../../TT%20Lab/Controls/Viewport.cs) | The Avalonia control: shows the host's frames and passes it the input while it is attached |
| [`ViewModels/ViewportViewModel.cs`](../../TT%20Lab/ViewModels/ViewportViewModel.cs) and its partial files | One per viewport: makes the host, the `Renderer`, the scene and the `EditingContext`, builds the viewport objects, handles input and tools |
| [`Rendering/RenderContext.cs`](../../TT%20Lab/Rendering/RenderContext.cs) | Everything one context has: the `GL` API, the state cache, the render queue, the services, the scene's lights and fog |
| [`Rendering/Renderer.cs`](../../TT%20Lab/Rendering/Renderer.cs) | Draws a frame: gathers instances, runs the passes in order, draws the editor's primitives, flips the image |
| [`Rendering/Renderable.cs`](../../TT%20Lab/Rendering/Renderable.cs) | The scene graph's node type: transform, visibility, color, children |
| [`Rendering/Scene/`](../../TT%20Lab/Rendering/Scene/) | The root `Scene`, its `Camera`, `Billboard` and `BillboardSet` |
| [`Rendering/FrameCamera.cs`](../../TT%20Lab/Rendering/FrameCamera.cs) | A frame's camera: projection, `WorldToScreen` and `ScreenRay` for picking |
| [`Rendering/EditingContext.cs`](../../TT%20Lab/Rendering/EditingContext.cs) | Selection, the transform gizmo, the cursor |
| [`Rendering/PrimitiveRenderer.cs`](../../TT%20Lab/Rendering/PrimitiveRenderer.cs) | Immediate editor visuals: lines, boxes, spheres, grids |
| [`Rendering/Providers/`](../../TT%20Lab/Rendering/Providers/) | What a viewport shows of each kind of document model (see [viewport-editing.md](viewport-editing.md)) |
| [`Rendering/PreviewRender.cs`](../../TT%20Lab/Rendering/PreviewRender.cs), [`Rendering/PreviewStage.cs`](../../TT%20Lab/Rendering/PreviewStage.cs) | Pictures of a selection or a model, for prefabs (see [../core/prefabs.md](../core/prefabs.md)) |
| [`Media/Shaders/`](../../TT%20Lab/Media/Shaders/) | The GLSL programs, embedded in the executable and loaded by path |
| [`TT Lab.Core/Extensions/GlmExtensions.cs`](../../TT%20Lab.Core/Extensions/GlmExtensions.cs) | Conversions between GlmSharp (`vec3`, `mat4`, `quat`) and TwinTech's vectors and matrices, Euler angles |

Math uses GlmSharp throughout the renderer. The game's data uses TwinTech's own `Vector3`/`Vector4`/`Matrix4`, and
`GlmExtensions` converts between them.

## The pieces of a viewport

```mermaid
flowchart LR
    VM[ViewportViewModel] -->|owns| Host[ViewportHost]
    Host -->|render thread| Ctx[RenderContext]
    Ctx --> R[Renderer]
    R --> Scene[Scene graph<br/>Renderables]
    VM -->|providers| VO[ViewportObjects]
    VO -->|Render| Scene
    Host -->|frames| Ctl[Viewport control]
    Ctl -->|input| Host
    VM --> EC[EditingContext<br/>selection, gizmo]
```

Each `ViewportViewModel` makes one `ViewportHost` when it is constructed and disposes it when its editor closes. The host is
deliberately not owned by the `Viewport` control: Avalonia controls come and go while the editor stays open (switching tabs, floating
a tab into a window of its own), and if the context belonged to the control the whole scene would be rebuilt every time. A control
only shows the host's frames and passes it mouse and keyboard input while it is attached (`ViewportHost.Attach`/`Detach`), and a
control reused for another editor's viewport detaches from the old host first.

### The GL context

SDL makes GL contexts for windows, so each host has a hidden 1x1 SDL window only to make its context current. Frames never go to that
window: the host renders into a framebuffer of its own (`RenderContext.OutputBuffer`, RGBA8 colour and a `Depth24Stencil8`
depth-stencil buffer) and reads the pixels back.

`RenderContext`'s constructor checks for OpenGL 4.6 and throws otherwise, enables depth, stencil and scissor tests and blending, and
compiles the programs: `Generic` (`MainPass.vert`/`.frag`, the scene's materials), `PrimitiveLine`, `PrimitiveShape`, `PrimitiveGrid`,
`Particle`, `ParticleDistortion`, `ScreenFlipX` and `ScreenFog`. It then makes the services every viewport has: the instance buffer,
samplers, material table, vertex pool, indirect draws, screen copy, primitive renderer, skeleton manager, mesh builder and the
batch, texture, material, mesh and pass services. Contexts share no GL objects, so every viewport has its own copy of everything.

Three process-wide rules come from driver behaviour:

- **SDL's GL library stays loaded for the whole run** (`ViewportHost.PinGlLibrary`). SDL unloads the driver with its last GL
  window, and closing the last viewport then ran the driver's teardown while Avalonia and other viewports' threads still used it,
  which crashed the application.
- **A context stays current on a thread of its own for the whole run**, the "GL Anchor Thread". With NVIDIA's EGL on Wayland, once no
  thread had a current context, no new context could be made until TT Lab restarted (`eglMakeCurrent` failing with
  `EGL_SUCCESS`). `App` starts `ViewportHost.MakeGlAnchor` as TT Lab starts, before anything unpacks the game's assets, because
  making it later can fail the same way.
- **SDL calls are serialized** by a static lock: SDL isn't thread safe and every viewport creates its window and context on its own
  render thread. Creating a context right as a new top level window appears can fail transiently, so creation is retried
  (`GlContextCreationAttempts`).

Exceptions on a render thread and GL errors are logged instead of ending the application: an exception leaving a thread ends the
process, and an exception thrown through the driver's debug callback can't unwind through native frames. A frame failing the same way
every frame is logged once (`ViewportHost.ReportError`).

### The render loop

The host's render thread loops until the editor closes:

- While the control has drawn a frame in the last half second (`DisplayTimeout`), the thread renders at 60 FPS
  (`RenderContext.PerformRender`: the render queue, then a frame) and reads it back.
- Otherwise (a hidden tab) it only processes its render queue, ten times a second, so work such as building a scene still
  finishes. It keeps invalidating the control meanwhile: Dock keeps the content of tabs that aren't shown and only hides it, and a
  control shown again doesn't draw until something invalidates it.
- Pixels are read back through two pixel buffer objects a frame late, so reading them never waits for the GPU to finish the frame.
  The control draws the last finished frame into a `WriteableBitmap`.

An offscreen host (`ViewportHost.StartOffscreen`) has no control at all. Work given to `RunAsync` runs as soon as it is given; it
sets the GL viewport and scissor itself, because a new context's are its hidden window's single pixel. `PreviewStage` uses this for
prefab pictures.

When the host closes, `RenderContext.Dispose` raises `RenderContext.Destroy` on the render thread with the context current, after the
host has deleted its output framebuffer (`OutputBuffer` is 0 then, which is what anything released afterwards binds). Every GL object
kept for the life of a viewport (the renderer's buffers, the vertex pool, the material table, the indirect draws' buffers,
`ScreenCopy`'s copy, the particles' batch) is deleted there.

### A frame

`Renderer.DoRender` draws one frame:

1. Reset the state cache, set the frame's time, clear (black for a chunk with fog, like the game; grey for every other viewer).
2. Take the frame's camera (`RenderContext.FrameCamera`), bind the fog table.
3. Gather every instance into the instance buffer (`PrepareInstances`), prepare the material table, build the indirect draws.
4. Draw the sky into a half size buffer and copy it over the frame, then the background fog.
5. Draw the scene in the game's order (`ScenePass`, `ParticlePass`, `LateScenePass`).
6. Draw TT Lab's own passes: volumes, previews, billboards (icons), then the primitives.
7. Copy the frame through `ScreenHorizontalFlip.frag`, which mirrors it horizontally and drops its alpha.

See [renderer.md](renderer.md) for steps 3 to 6.

The displayed image is **mirrored horizontally**: TT Lab works in the game's coordinates and flips the finished frame. Anything that
goes from the screen to the world or back (picking, drawing overlays) must go through `FrameCamera.WorldToScreen` and
`FrameCamera.ScreenRay`, never through its own projection.

### Building a scene

`ViewportViewModel.PrepareRender` runs once the host's context exists. It queues the creation of the `Renderer`, the root `Scene`,
the camera and the `EditingContext` onto the render thread, and once the document is ready queues `InitScene`, which asks the
providers for the document model's viewport objects (`ViewportObjectProviders.Of`, see [viewport-editing.md](viewport-editing.md))
and adds them to the scene. `FinalizeSceneInit` registers the scene for rendering, places the camera (a chunk's camera kept from
before its editor was made again, else in front of the origin; an orbit around a single model) and sets `CanRender`.

Until then the viewport shows what it is loading, written in the game's own font (`ViewportViewModel.Loading.cs`,
`Controls/GameText`, the glyphs of the package's font with the most glyphs, `PsfGlyphs.OfDefaultFont`): reading assets (every asset
the document's property graph reads, counted), starting the renderer, building the scene (each chunk resource with a progress bar,
`ViewportContext.Progress`). Reports come from any thread; `ReportLoading` keeps the newest and posts one UI update at a time.

Viewports have no ImGui: its single global context was corrupted by several render threads using it at once. Overlays (the rubber
band, the loading text, toolbars) are Avalonia controls over the `Viewport` in `Views/ViewportView.axaml`.

## What runs where

| Work | Thread | How |
|---|---|---|
| Any GL call, creating or deleting GL objects | The viewport's render thread | `RenderContext.QueueRenderAction(action)` |
| Making viewport objects (providers' `GetViewportObjects`), adding and removing scene graph children | Render thread | Queue it; `InitScene`, rebuilds, `AddViewportObjects`/`RemoveViewportObjects` run there |
| Transforms, colours, visibility of renderables | UI thread (or render thread) | Set them directly; transforms reach the render thread through `Renderable.QueueRenderTransform`, colour and visibility changes mark the mesh's batch (`Mesh.OnDrawnChanged`) |
| Skin bones, blend skin weights | UI thread | Same queue, applied by `RenderContext.FlushRenderTransforms` after every frame and before pictures |
| Anything touching Avalonia, view models, the document | UI thread | `Dispatcher.UIThread.Post` |
| Reading a document's property graph | UI thread, or retried | See below |

The render thread may read what the UI thread is changing, and the code is written around that:

- The selection the render thread draws is an array replaced whole (`EditingContext`), never a list changed in place.
- A resource's objects are made again for the asset its node had **when the rebuild was queued**, not for whatever a later undo
  put at the node's index (which made another resource's objects twice), and only while the node is still in the graph.
- A rebuild that reads the graph while the UI thread changes it (undoing many steps in a row) is tried again
  (`ViewportViewModel.RebuildAttempts`).
- Removals of resources that are gone are worked out when the removal runs on the render thread, not when it is queued.
- `Renderable.RemoveChild` removes exactly the child it is given, never another child of the same name.
- `RenderContext.Lights` and `RenderContext.Fog` are replaced whole; the render thread reads them every frame.

For the application's other threads (the task pool, schedulers, the CWD rule) see
[../architecture/threading.md](../architecture/threading.md).

## Rules and pitfalls

- Never call GL from the UI thread or the task pool. Queue it. The context is only current on its render thread
  (`RenderContext.SetGlAccessibility`).
- Never read GL state back in the render path (`glGet*`): it stalls the driver. Use `RenderContext.State`
  ([renderer.md](renderer.md#gl-state)).
- Don't hold on to a `RenderContext` after its host is disposed; anything it made is deleted with it.
- Don't add ImGui or another library with global state that several render threads would share.
- Data replaced while a scene is still being built isn't dropped: see
  [renderer.md](renderer.md#data-replaced-while-a-scene-is-built).
- The editor's camera has its own 60 degree lens, not the game's; the game's lens only matters to the environment map lookups
  ([drawing-the-game.md](drawing-the-game.md#environment-maps-and-metallic-shaders)).

## Tests

Rendering that needs a GL context isn't tested; its math and the code around it is, in
[`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/) and [`TT Lab.Tests/Editor/`](../../TT%20Lab.Tests/Editor/):

- `ViewportLoadingTests`: the loading report.
- `ViewportMathTests`, `TransformGizmoTests`, `FlyCameraTests`, `OrbitCameraTests`: projection, picking, cameras.
- `ShaderSourceTests`: the embedded shaders and their includes resolve.
- `ViewportCoverageTests`: every kind of model shown has a provider of its own.

The other pages list the tests of their subjects.

## See also

- [renderer.md](renderer.md), [drawing-the-game.md](drawing-the-game.md), [viewport-editing.md](viewport-editing.md)
- [../architecture/threading.md](../architecture/threading.md): threads and schedulers across the application
- [../editor/avalonia-notes.md](../editor/avalonia-notes.md): Avalonia and Dock behaviour the viewport works around
- [../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md): what the game's renderer does

# TT Lab's documentation

These pages explain TT Lab's code for contributors: how the solution is organised, how each subsystem works and why,
the rules that aren't obvious from the code, and how to extend it. The [game reference](game-reference/README.md)
explains what Crash Twinsanity does with its data, which much of the code is built around.

The project's front page is the repository's [README](../README.md). Other documents stay next to what they describe:

| Document | What it is |
|---|---|
| [PC_FORMAT.md](../PC_FORMAT.md) | The PC port's resource package and level files. |
| [Plugins/README.md](../Plugins/README.md), [Plugins/API.md](../Plugins/API.md) | The plugin authors' guide and the plugin API's reference. |
| [TT Lab/BlenderTools/TLM.md](../TT%20Lab/BlenderTools/TLM.md) | TT Lab's model file format (`.tlm`). |
| [TT Lab/BlenderTools/LINK.md](../TT%20Lab/BlenderTools/LINK.md) | The protocol between TT Lab and Blender. |
| [TT Lab/BlenderTools/README.md](../TT%20Lab/BlenderTools/README.md) | Setting up and working on the Blender add-on. |

## Where to start

1. [getting-started/building-and-running.md](getting-started/building-and-running.md): build and run the programs.
2. [architecture/overview.md](architecture/overview.md): the projects and how they fit together.
3. [glossary.md](glossary.md): the words the code and these pages use (chunk, layout, OGI, starter, override...).
4. [getting-started/testing.md](getting-started/testing.md): the test projects, before your first change.
5. Then the area you're working on, below.

Some common tasks and where they start:

| You want to... | Read |
|---|---|
| Understand how a project is made from the discs and opened | [core/projects.md](core/projects.md) |
| Add a new kind of asset | [core/assets.md](core/assets.md#adding-a-new-asset-type) |
| Add an editor for a property type | [editor/documents-and-property-graph.md](editor/documents-and-property-graph.md) |
| Add a menu command | [editor/commands-and-menus.md](editor/commands-and-menus.md) |
| Change how a game file is read or written | [twintech/README.md](twintech/README.md) |
| Change how the game is built or played | [core/building.md](core/building.md), [core/play-in-pcsx2.md](core/play-in-pcsx2.md) |
| Work on the 3D viewport | [rendering/README.md](rendering/README.md) |
| Work on models or the Blender add-on | [models/README.md](models/README.md), [blender-addon/README.md](blender-addon/README.md) |
| Find out what the game does with a value | [game-reference/README.md](game-reference/README.md) |

## All pages

### Getting started

- [building-and-running.md](getting-started/building-and-running.md): requirements, building, running, the extra tools, where files go.
- [testing.md](getting-started/testing.md): the test projects, test helpers, UI tests, snapshots, CI-only failures.
- [ci-and-publishing.md](getting-started/ci-and-publishing.md): the workflow, publishing the programs, single-file rules.
- [code-style.md](getting-started/code-style.md): the code style and where code goes.

### Architecture

- [overview.md](architecture/overview.md): the projects, their dependencies, the core/UI boundary, DI and the service locator.
- [threading.md](architecture/threading.md): the UI thread, render threads and the task pool, and what may run where.

### TwinTech, the game's formats

- [README.md](twintech/README.md): items and sections, the PS2 and Xbox classes, byte-exactness.
- [ps2-hardware.md](twintech/ps2-hardware.md): VIF, GIF and DMA packets of models and skins.
- [libraries.md](twintech/libraries.md): ADPCM, swizzling, hashing, quantization, DXT5, the game's text encoding.
- [agentlab.md](twintech/agentlab.md): the AgentLab behaviour language.
- [agentlab-compiler.md](twintech/agentlab-compiler.md): its compiler, decompiler, completion and definitions.

### TT Lab.Core

- [README.md](core/README.md): the core's overview and an index of its pages.
- [projects.md](core/projects.md), [assets.md](core/assets.md), [chunks.md](core/chunks.md),
  [overrides-and-mod-layers.md](core/overrides-and-mod-layers.md), [ids.md](core/ids.md),
  [links-and-references.md](core/links-and-references.md), [prefabs.md](core/prefabs.md),
  [user-folders.md](core/user-folders.md)
- [building.md](core/building.md), [play-in-pcsx2.md](core/play-in-pcsx2.md),
  [discs-and-patching.md](core/discs-and-patching.md), [mods.md](core/mods.md), [engine.md](core/engine.md),
  [plugins.md](core/plugins.md), [preferences-and-logging.md](core/preferences-and-logging.md),
  [pc-package.md](core/pc-package.md), [cutscenes.md](core/cutscenes.md)

### The editor

- [README.md](editor/README.md): TT Lab's overview and an index of its pages.
- [shell-and-docking.md](editor/shell-and-docking.md), [commands-and-menus.md](editor/commands-and-menus.md),
  [documents-and-property-graph.md](editor/documents-and-property-graph.md), [inspector.md](editor/inspector.md),
  [undo-copy-and-paste.md](editor/undo-copy-and-paste.md), [project-tree.md](editor/project-tree.md),
  [hot-reload.md](editor/hot-reload.md), [blueprints.md](editor/blueprints.md),
  [cutscene-editor.md](editor/cutscene-editor.md), [avalonia-notes.md](editor/avalonia-notes.md)

### Rendering

- [README.md](rendering/README.md): the viewport host, GL contexts and the render thread.
- [renderer.md](rendering/renderer.md), [drawing-the-game.md](rendering/drawing-the-game.md),
  [viewport-editing.md](rendering/viewport-editing.md)

### Models and the Blender add-on

- [models/README.md](models/README.md): TT Lab's model files and model data.
- [models/skeletons-and-animations.md](models/skeletons-and-animations.md)
- [blender-addon/README.md](blender-addon/README.md): the add-on's architecture.
- [blender-addon/materials.md](blender-addon/materials.md), [blender-addon/live-link.md](blender-addon/live-link.md)

### The other programs

- [apps/README.md](apps/README.md): the ModManager, the converter and the command interface.
- [apps/modmanager.md](apps/modmanager.md), [apps/converter.md](apps/converter.md)

### Game reference

- [README.md](game-reference/README.md): how the facts were verified, and the index of the game reference.
- [files-and-chunks.md](game-reference/files-and-chunks.md), [behaviour-scripts.md](game-reference/behaviour-scripts.md),
  [objects-and-instances.md](game-reference/objects-and-instances.md), [cameras.md](game-reference/cameras.md),
  [triggers-links-and-navigation.md](game-reference/triggers-links-and-navigation.md),
  [scenery.md](game-reference/scenery.md), [particles.md](game-reference/particles.md),
  [pictures-text-and-sounds.md](game-reference/pictures-text-and-sounds.md),
  [cutscenes.md](game-reference/cutscenes.md),
  [materials-and-rendering.md](game-reference/materials-and-rendering.md),
  [lights-and-shadows.md](game-reference/lights-and-shadows.md), [collision.md](game-reference/collision.md),
  [models-and-animation.md](game-reference/models-and-animation.md)

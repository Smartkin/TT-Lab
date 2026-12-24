# Glossary

The words TT Lab's code and these pages use, grouped by subject. Each one links to the page that explains it.

## The game and its files

| Term | Meaning |
|---|---|
| **Version** | The PS2 or the Xbox version of the game. A project can have both. See [core/projects.md](core/projects.md#both-versions-in-one-project). |
| **Release** | One exact release of a version, such as PAL 1.01 or NTSC 2.00, told apart by its boot files. See [core/discs-and-patching.md](core/discs-and-patching.md#which-release-a-disc-is). |
| **Chunk** | One level area of the game, a pair of files the game loads together. TT Lab's `LevelChunk` asset. See [game-reference/files-and-chunks.md](game-reference/files-and-chunks.md). |
| **RM2 / RMX** | A chunk's resources file (PS2 / Xbox): code, graphics, the 8 layouts, particles, collision. |
| **SM2 / SMX** | A chunk's scenery file: the scenery tree, lights, sky, dynamic scenery, chunk links, graphics. |
| **Default chunk** | `Startup\Default.rm2`, read at boot and shared by every level. A level's copy of a resource of an ID the default chunk has is skipped. |
| **BD / BH** | The PS2 version's archive `Crash6\Crash.BD` and its header `Crash.BH`. The Xbox version's files are loose on the disc. |
| **Item** | Anything TwinTech reads from a game file: `ITwinItem`, with `Read`, `Write`, `GetLength` (exactly what `Write` emits) and `Compile`. See [twintech/README.md](twintech/README.md). |
| **Section** | An item holding other items: a magic word, then (offset, size, ID) records, then the items. IDs map to classes through `idToClassDictionary`. |
| **Raw item** | An item TwinTech doesn't read, kept as the bytes of its place in its chunk. See [core/chunks.md](core/chunks.md#raw-items). |
| **Layout** | One of a chunk's 8 lists of elements (instances, triggers, cameras, positions, paths, AI navigation). Elements refer to each other by their place in their layout's list, not by ID. See [core/chunks.md](core/chunks.md#layouts). |
| **Game object** | A kind of thing the game spawns (a crate, a creature, Crash): its type, models, behaviours, sounds and template values. |
| **Instance** | One placed game object in a layout, with its position, properties and spawn script. See [game-reference/objects-and-instances.md](game-reference/objects-and-instances.md). |
| **Instance template** | Default values for instances of an object, kept in a table the game never looks up. |
| **Behaviour slot** | One of an object's indexed behaviours. The game's events start slots 0 to 10, scripts start the rest. |
| **OGI** | A game model: its skeleton, rigid models, skin, blend skin, exit points and collision hulls. See [game-reference/models-and-animation.md](game-reference/models-and-animation.md). |
| **Skin, blend skin** | An OGI's mesh deformed by its joints, and the one that also has shapes (facial expressions). |
| **Exit point** | A point of an OGI something is attached at (a character's hand). Found by its place in the list, not its ID. |
| **Joint ID** | The number animations and scripts find a joint by, unlike its index. 255 is none. |
| **Collision hull** | A convex shape an OGI or a chunk link carries. A chunk link's hulls are loading zones. See [game-reference/collision.md](game-reference/collision.md). |
| **Collision surface** | A kind of ground: its sounds, particles, physics values and flags. |
| **Scenery** | A chunk's placed meshes and LODs, its tree, lights and sky. See [game-reference/scenery.md](game-reference/scenery.md). |
| **Root cell** | The scenery tree's root box. It must hold every place objects go, or they leave the collision checks. |
| **Dynamic scenery** | Scenery models that move by animation. |
| **Chunk link** | A chunk's link to another chunk: whether it loads and draws, its load wall and loading zones. See [game-reference/triggers-links-and-navigation.md](game-reference/triggers-links-and-navigation.md). |
| **Keep link** | A chunk link with a nonzero `Keep`: the linked chunk's objects load too, not only its scenery. |
| **Trigger** | A box that sends messages to the instances entering, staying in and leaving it. |
| **Sound box** | A trigger of kind 0: a box for the chunk's reverb, not a trigger. |
| **Camera trigger** | A trigger that gives the camera a look-at and a positioning subtype while the player is inside. See [game-reference/cameras.md](game-reference/cameras.md). |
| **PSM, PTC** | The game's tile pictures (the legal and loading screens, the HUD's icons), each tile a PTC of a texture and a material. See [game-reference/pictures-text-and-sounds.md](game-reference/pictures-text-and-sounds.md). |
| **Render bucket** | One of the game's 28 ordered draw lists a material's draws go into. See [game-reference/materials-and-rendering.md](game-reference/materials-and-rendering.md). |
| **FBA / Receives Shadows** | The GS's alpha top-bit switch of a material. Pixels drawn without it receive the characters' shadows. See [game-reference/lights-and-shadows.md](game-reference/lights-and-shadows.md). |
| **Emit colour** | A PS2 rigid vertex's second colour, the one the lit shaders light. |
| **Light set** | The ambient light plus the three strongest lights at an object, as the game hands them to the VU1 programs. |
| **VIF packet** | PS2 geometry as the game uploads it: one DMA tag (65535 quad words at most), then batches. See [twintech/ps2-hardware.md](twintech/ps2-hardware.md). |
| **Batch** | Up to 38 vertexes of triangle strips drawn by one run of a VU1 program. |
| **ADC bit** | A vertex flag that skips the triangle it ends, which is how strips restart inside a batch. |
| **Recorded cutscene (`.cts`)** | A cutscene's recorded tracks of instances, sounds and emitters. See [game-reference/cutscenes.md](game-reference/cutscenes.md). |
| **QueueObjectVideo word** | The script argument naming a cutscene's number and its music settings. Bit 24 marks TT Lab's format. |

## Behaviour scripts

| Term | Meaning |
|---|---|
| **AgentLab** | TT Lab's text language for the game's behaviour bytecode, compiled and decompiled byte for byte. See [twintech/agentlab.md](twintech/agentlab.md). |
| **Behaviour graph** | A state machine script, stored at an odd ID. |
| **Starter** | The item at the even ID before a graph that lets the graph start on its own: a list of assigners. |
| **Assigner** | A starter's receiver. The first one is the object itself. |
| **State** | A graph's state: its bodies, a control packet, a child behaviour. |
| **Body** | A state's condition, commands and next state. The game runs the passing body with the largest (result − threshold) × weight. See [game-reference/behaviour-scripts.md](game-reference/behaviour-scripts.md). |
| **Completion body** | A state's first body when state bit 10 is set. It runs when the control packet or child behaviour finishes. |
| **Control packet** | A state's movement settings and data. |
| **Command pack** | An object's list of commands, run without a state machine. |
| **Tagged value** | An argument or property word: a literal or `Prop(n)`, an instance property, with its type in bits 1-2. |
| **Designator** | A command byte picking an agent: 0xF2 the player, 0xFB the focus object, and so on. |
| **Filler** | 0xCDCDCDCD, written where the game never reads. |
| **Blueprint** | A behaviour graph's script shown as a node graph, its layout kept in a `.blab` file. See [editor/blueprints.md](editor/blueprints.md). |
| **Loose node** | A blueprint command, condition or assigner wired to nothing: kept in the layout, never run. |
| **Script session** | `BehaviourScriptSession`: the text, parsed model, diagnostics and layout that the code and blueprint halves of the behaviour editor share. |

## Projects and assets

| Term | Meaning |
|---|---|
| **Project** | A folder of packages of assets made from the player's discs, with a `.tson` file. See [core/projects.md](core/projects.md). |
| **Package** | A folder of assets. A package depends on others and sees their assets. |
| **Game's packages** | `Global PS2`, `PS2`, `Global XBOX`, `XBOX`: unpacked from the discs, the same in every project, read-only outside legacy mode. |
| **Project's own package** | The package named after the project: its new assets, its overrides and its additions to the game's chunks. |
| **Home package** | `Extends ?? Package`: what an asset's version, scope and ID lookups go by. |
| **Asset** | Anything a project keeps: metadata (`<Name>.json`, always loaded) and data (loaded when asked for). See [core/assets.md](core/assets.md). |
| **LabURI** | An asset's address, `res://<package>/<folders>/<name>`. Assets link to each other by it, never by game ID. |
| **Asset data** | An asset's payload, an `AbstractAssetData` subclass. See [core/assets.md](core/assets.md#data-abstractassetdata). |
| **Internal asset** | A part made by another asset's data (the models and skins inside a model file). Never saved, its `InternalOwner` is the asset whose data makes it. |
| **Sidecar** | A JSON file next to an asset's data file, read and written with it (a blueprint's `.blab` layout). |
| **Embedded asset** | A level chunk's layout instance, link or particles, kept in the chunk's own JSON file. |
| **Chunk override** | A chunk's own values of an asset it shares with other chunks, by JSON path. See [core/chunks.md](core/chunks.md#chunk-overrides). |
| **View** | A copy of a shared asset with a chunk's values, used to edit and build that chunk. |
| **Variant** | An unpacked item of an ID another chunk has with other content. Most are merged into chunk overrides. |
| **Item versions** | A chunk's own versions of objects, sounds and OGIs that stayed variants. |
| **Override** | A `.override` delta of a game's or mod's asset, kept in a higher layer. See [core/overrides-and-mod-layers.md](core/overrides-and-mod-layers.md). |
| **Layer** | The game's files, then each mod, then the project, applied in order to give the asset TT Lab shows and builds. |
| **Baseline** | What the layers below the project make of an asset. Overrides are the difference from it. |
| **Orphan override** | An override that applies to nothing: no such asset, another type, or a layer that may not override it. |
| **Addition** | What the project makes in a game's chunk: an asset of its own package with `Extends`. |
| **Taken out** | A game chunk's instance the chunk keeps but no longer lists, which is how deleting works on read-only chunks. |
| **Legacy mode** | The project writes the game's packages in place and records what it wrote. Mods can't be exported then. |
| **Write guard** | The check refusing writes into read-only packages. |
| **Composed project** | A project put together in memory from other folders (the ModManager's install). Never written. |
| **Link index, holder** | The background index of which holders (assets, prefabs, build profiles) link to which assets. See [core/links-and-references.md](core/links-and-references.md#the-link-index). |
| **File journal** | A set of file writes that are all taken back when one fails. |
| **Prefab** | A saved instance, group, element or scenery meshes, placed in any chunk of the same version. See [core/prefabs.md](core/prefabs.md). |
| **TLM file** | TT Lab's model file: a JSON tree of nodes with binary arrays, edited in Blender. See [models/README.md](models/README.md). |
| **Material slot** | One material of an OGI with the parts drawing with it. Not stored, made of the parts. |
| **`exported_by`** | The key marking a model file the add-on wrote and TT Lab hasn't taken in yet. |

## Building, playing and mods

| Term | Meaning |
|---|---|
| **Build profile** | A version to build and the chunks to leave out (`BuildProfile`, in `<project>/profiles`). See [core/building.md](core/building.md#build-profiles). |
| **Build step** | Code of TT Lab's or a plugin's run at fixed points of a build (`BuildStep`, `BuildSteps`). |
| **Chunk slot** | A place in a chunk's files a build step fills, one writer per slot (`ChunkSlots`). |
| **Build cache** | What each output was made from, so unchanged chunks are kept (`BuildCache`, `manifest.ttcache`). See [core/building.md](core/building.md#the-build-cache). |
| **Tool fingerprint** | The module version IDs of TT Lab.Core and TwinTech and the plugins a project needs. Any change resets the build cache. |
| **Memory gate** | Starts parallel work only while TT Lab is within its memory budget (`MemoryGate`). |
| **Graphics IDs** | The IDs of textures, materials and models, made of their data, the disc's kept while an asset is still made of what the disc's was. See [core/ids.md](core/ids.md). |
| **Animation ID table** | The build's table per version giving every animation one ID below 2500, the size of the game's table. |
| **Staging folder** | The disc's tree hard linked, with the built files moved in, which an image is made of (`DiscStaging`). |
| **Dev folder** | `build/pcsx2`, the folder of loose files PCSX2's host file system serves Play from. See [core/play-in-pcsx2.md](core/play-in-pcsx2.md). |
| **Patched executable** | A retail executable made to read `host0:\` and start in a chunk, its CRC kept the same (`GameExecutable`). |
| **PINE** | PCSX2's remote memory protocol, which TT Lab drives the game's states through. |
| **Development build** | The project's own engine built for Play, which TT Lab reads through its symbols (`DevelopmentBuild`). |
| **Disc fingerprint** | A SHA-256 listing of the files unpacking reads (`DiscFingerprint`). |
| **`.ttpatch` (TTLXPAT1)** | TT Lab's binary patch format, bsdiff with Brotli (`BinaryPatch`). See [core/discs-and-patching.md](core/discs-and-patching.md). |
| **Tool component** | Something Tools > Install the tools installs, pinned by size and SHA-256 (`ToolComponent`). |
| **Mod (`.ttmod`)** | A project exported for players, installed on the exact release it was made from. See [core/mods.md](core/mods.md). |
| **Install plan** | The versions, load order, engine and plugins of an install, worked out from the mods' manifests alone (`InstallPlan`). |
| **Release cache** | The ModManager's unpacked disc of a release, `releases/<id>-<fingerprint>` (`RetailCache`). |
| **Engine sources** | The decompilation's sources in a project's `engine` folder, built into the project's own executable. See [core/engine.md](core/engine.md). |
| **Engine pins** | The exact decompilation commit, toolchain and Python requirements TT Lab builds engines with (`engine-pins.json`). |
| **AgentLab additions** | `engine/agentlab.json`: the commands and conditions a project's engine adds. |
| **Source patch** | A diff of a project's engine folder against the pristine sources (`SourcePatch`). |
| **Engine mod** | A mod carrying a source patch and a binary patch of the executable. |
| **Engine chain** | The one engine an install uses, the last mod of a `BasedOn` chain. |
| **Carried plugin** | A plugin's core part a mod carries, run only with the user's consent. See [core/plugins.md](core/plugins.md#plugins-that-mods-carry). |
| **Extension ledger** | Who registered what in every registry, so a plugin's entries can be refused or taken back. |

## The editor

| Term | Meaning |
|---|---|
| **Hosting seams** | `MainThread.Current`, `EditorHost.Current` and `IProjectHost`: how the core reaches the program hosting it. See [architecture/overview.md](architecture/overview.md#how-tt-lab-wires-the-core-in). |
| **Panel** | A singleton Dock document registered with `DockPanels` (the Project Tree, the Inspector, the Log...). See [editor/shell-and-docking.md](editor/shell-and-docking.md). |
| **Editor viewer** | The Scenes or Resources panel, which holds editor tabs. |
| **Command set** | An `ICommandSet` class registering a feature's menu entries, found by an assembly scan. See [editor/commands-and-menus.md](editor/commands-and-menus.md). |
| **Document** | `DocumentViewModel`: an open editor's model of an asset, with its property graph and undo history. Saving goes through it. See [editor/documents-and-property-graph.md](editor/documents-and-property-graph.md). |
| **Property graph** | The tree of `PropertyNode`s a document reflects its asset into. Every edit goes through a node. |
| **Property node** | One value of the graph: a property, a list element, or a linked asset's `[data]` node. |
| **Node path** | A node's address of `.Name`, `[i]` and `[data]` segments. |
| **Editor desc** | An `EditorDesc`, which makes the inspector's editor for a node. |
| **Editor key** | The string a data property names its editor by (`[Editable(Editor = EditorKeys.X)]`), mapped to a desc by `EditorDescRegistry`. |
| **Foreign type** | A TwinTech type whose properties are all shown, given attributes through `ForeignPropertyAttributes`. |
| **Linked field** | A property that follows another through an `IFieldChange`. What it writes goes into the same undo step. See [editor/inspector.md](editor/inspector.md#linked-fields). |
| **Read rule** | A `ReadRule<TOwner>` named by `[ReadWhen]`: it grays a value out while the game doesn't read it. |
| **Node presentation** | A linked field's override of a node's editor: hidden, or a caption and hint of its own. |
| **Side pane** | The document's right column, for code and text editors of its own asset. |
| **Inspector trail** | The way back and forward along the links followed in the Inspector panel. |
| **Undo tree** | `UndoHistory`: a document's entries, with branches and the entry it was saved at. See [editor/undo-copy-and-paste.md](editor/undo-copy-and-paste.md). |
| **Step, group** | One undoable change. `BeginGroup` makes one step of several changes. |
| **Data step** | An undoable replacement of an asset's whole data, keeping its file before and after. |
| **Creation entry** | What Create Asset, or a scene's menu, makes in a given place (`AssetCreationEntries`). |
| **Queuing object, queuing instance** | The game object and its instance that queue a cutscene. The cutscene's actors play through its model slots. See [editor/cutscene-editor.md](editor/cutscene-editor.md). |

## Rendering and Blender

| Term | Meaning |
|---|---|
| **ViewportHost** | Owns a viewport's GL context, render thread and last frame for as long as its editor is open. See [rendering/README.md](rendering/README.md). |
| **RenderContext** | One viewport's GL API, state cache, render queue and render services. |
| **Render queue** | Actions queued with `QueueRenderAction`, run on the render thread before a frame. |
| **RenderBatch** | Every mesh of one model, drawn with one instanced draw per shader. See [rendering/renderer.md](rendering/renderer.md). |
| **Kept instances** | A batch's range of the instance buffer, kept between frames until one of its meshes changes. |
| **Pass entry** | One draw of a pass: a renderable drawing itself, or one shader of a batch. |
| **Game model** | TT Lab's hash of a placement's parts and materials, standing for the model the build makes of them in the draw order. |
| **Material table** | A storage buffer of material values. Draws pass only an entry's index. |
| **Vertex pool** | One vertex buffer per context, every model drawn from its first vertex. |
| **Indirect draws** | Runs of batches drawn with one `glMultiDrawArraysIndirect` call, with bindless textures. |
| **Light anchor** | The renderable whose position an object's lights are gathered at (an OGI, or the topmost parent). |
| **ViewportObject** | What a viewport shows of a model, with the document nodes the gizmo edits. See [rendering/viewport-editing.md](rendering/viewport-editing.md). |
| **Viewport object provider** | The class making a model type's viewport objects. |
| **Scenery mode** | The viewport's mode editing placed meshes and collision instead of instances. |
| **Collision geometry** | A snapshot of a chunk's collision that never changes: an edit makes a new one. |
| **Revision** | A model's SHA-256, which tells whether TT Lab and a Blender have the same model. See [blender-addon/live-link.md](blender-addon/live-link.md#revisions). |
| **Document of no tab** | A document receiving Blender's changes of an asset no tab has open. |

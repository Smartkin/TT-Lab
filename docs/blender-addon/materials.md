# Materials in Blender

How the add-on keeps a TT Lab material's settings on a Blender material, how it draws them like the game in a node tree, which
materials and pictures belong to which model, and how what Blender changes reaches TT Lab, offline through model files or over the link.
Read it before you change a material module of the add-on or the way TT Lab takes materials from model files. The game's side is in
[../game-reference/materials-and-rendering.md](../game-reference/materials-and-rendering.md), TT Lab's reading of the files in
[../models/README.md](../models/README.md#materials-of-parts), the link in [live-link.md](live-link.md).

## Where in the code

| Module | What it does |
|---|---|
| [`gs_material.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/gs_material.py) | Blender-free: the fields TT Lab edits (`SHADER_FIELDS`, `MATERIAL_FIELDS`), how they're shown, `read_when`, `new_material`, `changes`, merging, blending (`BlendFactors`), alpha test, scrolls (`scroll_sources`), lit and emit colour types, `CLIP_SCALE` |
| [`material_settings.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/material_settings.py) | The `ttt_material` property group (`TTT_MaterialSettings` with up to 4 `TTT_ShaderSettings`), names, Blender IDs |
| [`material_nodes.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/material_nodes.py) | `build`: the node tree drawing the material like the game |
| [`materials.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/materials.py) | Every material a part draws with is a Twin Tech one; owning, copying and linking materials; which project's block a URI is (`ProjectBlocks`) |
| [`material_ui.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/material_ui.py) | The Twin Tech Material panel and its operators |
| [`material_sync.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/material_sync.py) | Blender-free: what was sent into model files TT Lab hasn't read yet |
| [`link_state.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/link_state.py) | Blender-free: linking a material again, Blender's changes over TT Lab's current values |
| [`png.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/png.py) | PNGs of pictures |
| TT Lab's [`Tools/Blender/BlenderAssets.cs`](../../TT%20Lab.Core/Tools/Blender/BlenderAssets.cs) | TT Lab's side: finds, changes, makes and deletes the materials and textures Blender made |

## Settings

A project material imported into Blender gets every value TT Lab edits, as the `ttt_material` property group: material values
(`gs_material.MATERIAL_FIELDS`: the render bucket, the game name) and up to 4 shaders (`SHADER_FIELDS`). The enums and render buckets come
from `schema.json`, which `SchemaTests` checks against TwinTech's enums and `RenderBuckets`. They're shown the way TT Lab's inspector shows
them:

- floats kept as bits are shown as floats, NaN as 0;
- LOD K in signed sixteenths;
- unsigned words as Blender's signed integers with the same bits;
- values the game doesn't read with the current settings grayed out (`gs_material.read_when`, the same rules as `LabShader`'s
  `[ReadWhen]`).

The material keeps the project's JSON as its **base**: what TT Lab last had of it. What it sends is what changed since
(`gs_material.changes`: the JSON paths changed, shaders matched to their sources by their `uid`s and listed in `shader_sources`; all of it
when TT Lab never had the material, `known` off). TT Lab applies that over what it has by then, so values TT Lab changed meanwhile stay
(`BlenderAssets.ApplySettings`/`WithChanges`, `link_state.py` on this side).

### Names

- The **Game Name** (`game_name`, the data's `Name`) renames Blender's material when it's edited, and goes to TT Lab as the asset's new name
  (`material_settings._game_name_changed`). What TT Lab sends never renames, and a name Blender already has gets Blender's number while the
  Game Name stays.
- A material **renamed in Blender** gives the Game Name its name (`material_settings.follow_names`, run from the add-on's timer, since
  Blender has no update callback for names). The name it was last seen by is the settings' `blender_name`, which undo takes back with the
  name. A copy (whose original of that name is still there) and TT Lab's renames keep the Game Name.
- A material Blender made that has no file yet takes the name for its file too, while nothing but Blender links to it
  (`BlenderAssets.TakeNameForFile`); see [live-link.md](live-link.md#renames).

## Which material is whose

Every material a model's parts draw with is a Twin Tech material (`materials.make_drawn_twin_tech`):

- A material made in Blender gets `gs_material.new_material`'s settings for its part's kind as soon as a part draws with it: a skin's the
  skinned shader (LitSkinnedModel), a rigid part's the unlit one (StandardUnlit), the render bucket the game's own materials of the kind
  are in, and the picture wired to its Base Color as the shader's picture (`picture_of`).
- One material can't draw a skin and rigid parts (the game draws them with different shaders): `materials.split_rigid` (the checks' Split
  Into Skin and Rigid) gives the rigid parts a copy whose first shader is the unlit one, the skin keeps the original.
- A material copied in Blender (a single-user copy) keeps the URI and Blender ID of the one it was copied from until
  `materials.split_copies` makes the copies materials of their own made in Blender; the one of the name without Blender's number (or the
  oldest) stays what it was.
- **Make It This Model's Own** (`materials.make_own`) gives a model its own copy of a shared project material.
- **Make Its Pictures This Model's Own** (`materials.make_picture_own`, `material_ui.TTT_OT_PictureMakeOwn`) copies a project texture's
  picture for the model's own materials. A project material keeps its picture; the button says to make the material the model's own first.
  Without this, a material made a model's own would still draw the project's texture, whose URI another project the model was taken to had
  nothing of.
- **Link to a Project Material** (`material_ui.TTT_OT_MaterialLinkProject`): a search popup of the project's materials of the model's
  package and the packages it depends on (`Project.packages_used_by`) and the scene's ones TT Lab made. `materials.use_instead` puts the
  one picked (the scene's, or made of the project's files, `materials.project_material`) into the model's parts drawn with the material,
  like TT Lab's material slots, and the model is linked again (`link_sync.relink`) so TT Lab says what it has of it.

### Projects sharing URIs

Every project has the same URIs for the game's assets, and two projects of one name have all the same URIs. So the add-on goes by the
block of a URI that the scene's models **of the same project** draw, else one no other project's model draws (left over by a deleted
model), never another project's (`materials.ProjectBlocks`; a copy of a project is that project by its UUID). The link's lookups,
remade materials, imports, confirmed pictures and splitting copies all go through it. Without this, another project's model in the same
blend file would get this project's settings, pixels and renames.

## Blender IDs and undo

TT Lab finds what it made of a Blender material or picture by its **Blender ID**. The ID must survive undo, so it's given in the undo step
that makes the block (`materials.as_made_in_blender` for a material or a picture, `make_twin_tech`; a picture given to a shader through
`material_settings._image_changed`):

- Undo and redo bring the block back with its ID; `link_sync._undone` puts back the URI TT Lab gave it (`link.made`, kept even when the
  answer comes after it was undone), and TT Lab answers a create of a known ID with what it made.
- A material of Blender's New button has no ID in the step making it; the timer gives it one a moment later
  (`materials._make_new_materials_twin_tech`). The ID is derived from the block's `session_uid`, which undo keeps
  (`material_settings.give_id`, `give_own_id`), so it's the same ID every time, and what the timer gives a material after an undo is no
  undo step of its own (`materials._note_undo`): as a step it took the steps to redo away.
- TT Lab reuses the model's own material of the name and kind that Blender no longer has and nothing else draws (left behind by an undo
  past the New button, or deleted in Blender) instead of numbering a new one next to it (`BlenderAssets.FindLeftOver`).
- A copy has the URI of what it was copied from until it's split off (`materials.split_copies`), and renames skip it
  (`link_sync._send_renames`): the game's material would otherwise get the copy's name.

## Shader animations

A shader animation's six tracks are the shaders' `anim_*` values, keyframed on the material's own action:

- game frame n is at scene frame n × scene fps / the animation's fps; the loop's end is keyed with frame 0's value, with a Cycles modifier,
  so Blender plays it the way the game does;
- an animated track has keys, a static one none; keys move with their shader when shaders move or go (`remap_animation`);
- the export samples them back and writes the animation JSON TT Lab's way when it changed (`gs_material.animation_json`), else the base's
  with its leftovers.

## Pictures

- A project texture's picture is a packed copy, read-only until it's painted.
- A picture is sent while its PNG's SHA-256 isn't the one TT Lab confirmed (`ttt_png_confirmed`).
- A picture's PNG is its file's or packed bytes while unchanged, else its pixels encoded as they are (`png.py`; float pictures turned to
  the display's values). A copy-and-save gave a blank picture for one painted and never saved.
- TT Lab resizes what it gets to the game's sizes ([../models/README.md](../models/README.md#the-shader-and-bucket-of-a-new-material)).

## The node tree

`material_nodes.build` makes the material's node tree again on every change (`suspended` while loading), drawing what the decompilation
draws. Per pass (shader):

- the texture (sRGB pictures turned back into the display's values) times the vertex colours in the display's values: the PNG is twice
  what the GS gets, so 0x80 leaves the texture as the GS has it (the GS's 1);
- lit types (2, 4, 12, 15, 16, `gs_material.LIT_TYPES`) lit by TT Lab's default lights (0.75 ambient plus 0.5 × the normal's up);
- the environment maps' and the metallic type's lookups through the camera's axes, scaled by the game's 45° lens on 4:3 (`CLIP_SCALE`,
  the same as TT Lab's `EnvironmentMapping`). Blender shows models with the game's handedness, so the camera's x is used as it is;
- the reflection surface tinting what's behind (`frame_tint`, 128 as 1);
- Color Only left out;
- the alpha test (alpha × 128 against the reference, failing pixels kept only when they write their colour);
- blending by the GS's factors (`BlendFactors`; presets past Scale are the source; subtracting darkens what's behind);
- the scrolls (`scroll_sources`: U's cosine sway moves V, driven by the scene's seconds) and the animation's U and V (drivers of the
  `anim_*` values).

What the passes leave is kept as what they draw themselves (E) and how much of what's behind shows through (T), in the display's values
the GS works in, and emitted over a Transparent BSDF at the end (render method BLENDED when a pass blends, DITHERED otherwise). Scene
lights don't change it; the scene's view transform must be Standard (imports set it) for the display's values to show as they are.

## Emit colours

On PS2, StandardLit, LitEnvironmentMap and LitReflectionSurface light a rigid part's emit colours, and a part without them lights garbage
([../game-reference/lights-and-shadows.md](../game-reference/lights-and-shadows.md#emit-colours)). The add-on:

- imports emit colours as a colour attribute of their own (`EmitColor`, per vertex; a part without them in a mesh with them gets its
  colours) and writes it back as it is: painting `Color`, which Blender shows, doesn't change it;
- writes them for the parts that had them, the parts drawn with such a shader (`tlm_mesh.CornerMesh.emit_slots`) and every rigid part of
  a mesh none of whose parts had them (an attribute added in Blender, of the Vertex or Face Corner domain, the corners' differences
  splitting vertexes like colours do, `tlm_mesh.to_parts`), never for skins;
- decides whether a material lights them by the shader types TT Lab will have once it reads the file (`tlm_blender.effective_material`:
  Blender's changes merged over the project's material, the project's without settings, none of a material made in Blender without them;
  `emit_lighting_shader`, `gs_material.EMIT_COLOR_TYPES`);
- warns in the Twin Tech Material panel about a PS2 model's rigid mesh (`tlm_blender.is_rigid_part`: bodies, a tree's meshes but the
  collision and hulls) drawn with such a shader without `EmitColor`, offers **Add Emit Colors** (`material_ui.add_emit_colors`: a copy of
  its vertex colours, the grey 0x7F TT Lab writes without them, which stay the active and rendered ones), and refuses to export the model
  (`tlm_blender.export_problem`, `lit_without_emit_colors`).

The version is the one of the file's package (`project.version_of_file`, following first dependencies to one of the four game packages,
`project.RETAIL_PACKAGES`, like TT Lab's `Project.GetPlatform`; PS2 when it can't tell or outside a project). Xbox models are never
refused.

## How changes reach TT Lab

**Offline** (no TT Lab linked): writing a model sends what Blender changed of its materials since their base into the model's file. It's
remembered per file on the material (`material_sync.py`, the material's `ttt_sent`) until TT Lab reads the file, takes it and writes the
file again without it ([../models/README.md](../models/README.md#what-blender-brings)); the next export into the same file then takes what
was sent as the base.

**Linked**: changes go over the link as they happen, from Object, Edit and Pose Mode (`link_sync.SENDS_IN`; the painting modes hold them
back). See [live-link.md](live-link.md).

A material Blender couldn't read from the project's files (magenta, without settings) takes TT Lab's settings as they are: its empty ones
would otherwise be taken for Blender's changes and sent over TT Lab's.

## Rules and pitfalls

- Keep `gs_material` Blender-free; it's the add-on's model of the game's drawing and is unit tested (`tests/test_gs_material.py`).
- Anything that identifies a data block to TT Lab (its Blender ID) must be set in the undo step that creates the block.
- Never send a material's empty settings as changes; a material without settings takes TT Lab's.
- Materials and pictures of a URI are looked up through `ProjectBlocks`, never by URI alone.
- Keep the lookups, blending and alpha rules the same as TT Lab's renderer
  ([../rendering/drawing-the-game.md](../rendering/drawing-the-game.md)).

## Tests

- `tests/test_gs_material.py` (without Blender).
- `tests/blender_materials.py` checks the materials against a project it makes up in a temporary folder, renders a plane with EEVEE in
  background mode and checks the pixels (unlit 200 × 0x80 = 100, lit 125, mixed by a vertex alpha of 0x80, a gloss added over the base as
  the GS adds them, a sphere with an environment map of a picture split in red and blue read the console's way round), checks undo and the
  material picker, and writes `ogi_materials_from_blender.tlm`, which TT Lab's `TlmFixtureTests.MaterialSettingsChangedInBlenderAreTheProjects`
  reads.
- `tests/blender_emit_colors.py` checks the emit colours' warning, button and export refusal against a project of both versions.
- `tests/blender_link.py` covers renaming and undo over the link.
- TT Lab: `BlenderLinkTests` (`AMaterialWithoutAFileTakesItsNewNameForItsFile`, `ANewMaterialOfALeftOversNameIsThatMaterial`),
  `SchemaTests`, `LitPartsTests`.

## See also

- [README.md](README.md): the add-on's modules
- [live-link.md](live-link.md): the link from both sides
- [../models/README.md](../models/README.md#materials-of-parts): TT Lab reading materials from model files
- [../rendering/drawing-the-game.md](../rendering/drawing-the-game.md): the same drawing in TT Lab

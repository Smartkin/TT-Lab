# The Blender add-on's architecture

TT Lab's models are edited in Blender through the Twin Tech Tools add-on (`TT Lab/BlenderTools/twin_tech_tools`, a Blender extension,
Blender 4.5 or newer). This page is for contributors to the add-on: what each module does, which modules run without Blender and how
they're tested, how the game's axes map to Blender's and how bones get their frames, how objects become parts of a model, what the
export checks, and how templates, collision generation and retargeting work. Read it before you change the add-on or the model file
format it shares with TT Lab.

How to set up a development environment, install the add-on and run its tests is in
[`TT Lab/BlenderTools/README.md`](../../TT%20Lab/BlenderTools/README.md) (which also describes the add-on for its users); the file format
is in [`TLM.md`](../../TT%20Lab/BlenderTools/TLM.md). Materials are in [materials.md](materials.md), the live link with TT Lab in
[live-link.md](live-link.md). TT Lab's side of model files is in [../models/README.md](../models/README.md).

## Where in the code

All modules are in [`twin_tech_tools/`](../../TT%20Lab/BlenderTools/twin_tech_tools/). The ones marked "no bpy" import nothing of
Blender and are unit tested with plain Python.

### Model files and their contents

| Module | no bpy | What it does |
|---|---|---|
| `tlm.py` | yes | Reads and writes `.tlm` files: JSON plus binary data (`TlmFile`, `read_json`) |
| `tlm_math.py` | yes | Joint transforms without `mathutils` |
| `axes.py` | yes | The game's axes and Blender's; bone frames (`aim_of`, `bone_frames`) |
| `skeleton.py` | yes | Skeletons the game can take (`check_skeleton`), joint numbering (`number_joints`), animation joint counts and IDs |
| `parts.py` | yes | What every object under a model's root is (`ogi_roles`, `carriers`, `constraint_reasons`) |
| `tlm_mesh.py` | yes | Parts of model files as the one mesh Blender keeps them in, and back (`CornerMesh`, `to_parts`) |
| `hulls.py` | yes | Convex hulls the game can use (`is_convex`, `check_hull`) |
| `model_bounds.py` | yes | The OGI's box (`rest_bounds`, `fitted_box`) |
| `animation_frames.py` | yes | Additional rotations the game blends animations best with (`holding`, `choose_frame`) |
| `flags.py` | yes | Per animation joint settings |
| `save_icon.py` | yes | The save icon's animation as the console plays it (`basis_keys`) |
| `collision_builder.py` | yes | Collision from mesh triangles, the twin of TT Lab's `CollisionBuilder` |
| `schema.py`, `schema.json` | yes | Every key of every node type TT Lab writes, the game enums; how they convert to properties |
| `twintech.py` | yes | Moves values between node data and the add-on's properties |
| `project.py` | yes | The TT Lab project a file belongs to, its packages, version and assets (`model_asset_of`, `version_of_file`, `RETAIL_PACKAGES`) |
| `png.py` | yes | PNGs of 8 bit RGBA pixels |
| `tlm_blender.py` | | Models in Blender: import, export, the root's properties (`KIND_TYPES`, `export_problem`, `retarget_animations`) |
| `tlm_scenery.py` | | Sceneries, collision, dynamic scenery and skydomes in Blender (`generate_collision`) |
| `tlm_templates.py` | | The Add > Twin Tech templates |
| `tlm_operators.py` | | Import (and Import as a Copy), reimport, Export TLM, Edit from TT Lab, Use for a TT Lab model, Link to Another TT Lab Model, Generate Collision, the Add > Twin Tech operators, Add to TT Lab's Project, Open in TT Lab, the Twin Tech Model panel |
| `checks.py`, `checks_ui.py` | | What refuses a model and what it's written without; the Twin Tech Checks panel and its fixes |
| `pairing.py` (no bpy), `retarget.py` (no bpy), `retargeting.py`, `pairing_ui.py` | | Retargeting animations to another rig |
| `animator.py`, `animation_bone_scaling_panels.py` | | Scale inheritance on model armatures; the per animation joint flags panel |

### Materials (see [materials.md](materials.md))

| Module | no bpy | What it does |
|---|---|---|
| `gs_material.py` | yes | Material and shader settings as TT Lab keeps them, how the game draws them, `changes` |
| `material_sync.py`, `link_state.py` | yes | What a material sent into model files TT Lab hasn't read yet; a material linked again taking Blender's changes over TT Lab's |
| `material_settings.py` | | The `ttt_material` property group |
| `material_nodes.py` | | The node tree drawing a material like the game |
| `materials.py` | | Every material a part draws with is a Twin Tech one |
| `material_ui.py` | | The Twin Tech Material panel and its operators |

### The link (see [live-link.md](live-link.md))

| Module | no bpy | What it does |
|---|---|---|
| `link_protocol.py`, `link_client.py` | yes | Frames, discovery, the socket (read on the main thread) |
| `link_sync.py` | | The scene's models linked to TT Lab |
| `save_hook.py` | | Syncing, saving, the preferences |

### Glue

| Module | What it does |
|---|---|
| `__init__.py` | Registers everything; drops the add-on's submodules from `sys.modules` first, so installing it again in a running Blender doesn't keep running the old code |
| `auto_load.py` | Finds and registers the classes |
| `properties.py`, `properties_loader.py`, `twintech_properties.py`, `twintech_panels.py` | Property groups and panels made from the schema, for objects, bones, materials and scenes |
| `blender_manifest.toml` | The extension's ID, version and permissions (files, network) |

## The Blender-free core and its tests

Everything that can be worked out without Blender is: geometry, axes, skeleton rules, parts and constraints as plain data
(`parts.py` works on `parts.ObjectInfo` descriptions that `tlm_blender.object_info` makes of Blender objects), collision, hulls, animation math, material settings and their
changes, the link's protocol. This is what `python -m unittest discover -s tests` runs (`tests/test_*.py`).

Modules that touch `bpy` are imported in the unit tests through stand-ins: [`tests/fakes.py`](../../TT%20Lab/BlenderTools/tests/fakes.py)
provides fake `bpy` objects (actions, collections, the data blocks a module looks at) so their logic runs without Blender. Write new logic
Blender-free when you can and keep the Blender-facing module a thin layer over it.

The `tests/blender_*.py` scripts run inside Blender (`blender --background --factory-startup --python tests/<script>.py -- ...`) and
print what they checked followed by `OK`; the add-on's README lists each. Several of them write files that TT Lab's own tests read
([Tests](#tests)).

## Import and export

```mermaid
flowchart LR
    F[.tlm] -->|tlm.TlmFile| J[JSON nodes + arrays]
    J -->|tlm_blender / tlm_scenery<br/>axes, tlm_mesh| B[Blender objects:<br/>root empty, armature, meshes,<br/>empties, actions]
    B -->|parts.ogi_roles, checks| C{export_problem?}
    C -->|refused| R[Report why]
    C -->|ok| W[nodes + arrays] -->|exported_by| F2[.tlm]
```

**Import** (`ttt.import_tlm`, `tlm_blender`, `tlm_scenery`):

- An OGI becomes a root empty holding its data, with the armature, the skin, the shape (the blend skin) and empties grouping the rigid
  bodies and the exit points. Bodies and exit points follow their bone through a Child Of constraint (`follow_bone`: owner space Custom
  of the root, identity inverse, so moving the root moves them once). Every animation is an action with a slot for the armature and
  one for the shape's shape keys, given a fake user so it survives.
- A scenery is a root with its placed meshes under `Meshes`, its LODs (empties with their levels' meshes) under `LODs`, lights as
  empties, the collision as a mesh with a material per surface, and dynamic models moving by an action each.
- A save icon is a root with one mesh whose shape keys are the shapes and whose shape keys' curves are the animation, its texture the
  material's image (`_embedded_material`; any file's embedded material comes in with its image).
- Values Blender would change are carried as custom properties (`twin_normal`, `twin_uv`, the game's bytes of animations, bones' binds,
  exit points' matrices, imported vertex counts and order).
- Importing and the templates set the scene's view transform to Standard (`use_standard_view`), so materials show the display's values.
- Importing a model the scene has already puts it in its place after asking (`TTT_OT_ReimportTlm`); Import as a Copy adds another.

**Export** (`ttt.export_tlm`, `TTT_OT_ExportTlm`):

- Exports the active object's model or the one model the selection is part of (`_model_to_export`).
- Never grayed out, like every Twin Tech operator that can say why it can't run: it reports what keeps the scene from being exported
  (`tlm_blender.export_problem`: nothing selected, an object outside a model, a root that lost its properties, an OGI without an
  armature or bones, a skeleton the game can't take, a save icon or mesh kind without its mesh, a lit PS2 part without emit colours),
  other failures with their traceback in the console.
- What's deleted but not purged isn't exported: objects in no scene (`in_scene`, `live_children`, which the scenery's children and
  collision sources go through too) and actions with no user but the bones' settings of them (`is_deleted`, `_owned_actions`; the
  export names them, a fake user keeps one). Meshes without faces (`_draws`) are written as none.
- Modifiers other than the armature's are warned about; meshes are written without them.
- Meshes past `MAX_EXPORT_VERTICES` (4096; the game's biggest skin has 2716) and past the vertex count they were imported with
  (`IMPORTED_VERTICES_PROPERTY`, `is_too_big`) are written decimated (a collapse in a temporary copy, `_decimated`) with a warning;
  meshes with shape keys only get the warning.
- Children are written in the file's order (`ORDER_PROPERTY`, `in_file_order`) and hulls nobody edited as they were (`_is_kept_hull`),
  so a project round-tripped through the add-on builds byte-identical.
- Every write carries `exported_by` at the file's top, which tells TT Lab the file brings Blender's changes of materials and pictures
  ([../models/README.md](../models/README.md#what-blender-brings)).

**Animations in Blender 5**: Blender 5 doesn't stash the action it switches from any more, so an animation keyed in Blender would lose its
last user once another played, and syncing would write only the playing one. An animation a model's armature plays gets a fake user, like an
imported one (`tlm_blender.keep_animation`, from `assign_action` and the depsgraph handler,
`animator.apply_to_all_armatures(keep_played=True)`). Deleting an animation is clearing its fake user (Shift and the action's X); the
checks list the model's animations taken for deleted with a Keep button (`checks_ui.TTT_OT_KeepAnimations`).

**Walking a model's objects** goes through an index of the children made once (`tlm_blender.objects_walked`): `Object.children` goes
over every object of the file each time, and a big scenery's walks every tick would stall Blender.

## Axes and bones

The game is Y up, and its frame is drawn the other way round from Blender's handedness (TT Lab shows its frame mirrored). `axes.py`
maps a game point (x, y, z) to Blender's (−x, −z, y): Z up and a reflection along Blender's X. So Blender shows a model the way the
console does (Crash faces −Y with his left at +X), and no root needs turning. Every conversion picks and negates components, which is
exact, negative zeros included, so a file comes back as it was.

- Things in the model's space convert by conjugation: points by the reflection M, a transform T by M T M⁻¹ (a rotation again). Faces
  are turned by swapping corners.
- A joint's frame is the reflection of the game's within it as well (D = diag(−1, 1, 1)): a bone rests at M R D C, C its own axes.
- What follows a joint is relative to its bone: a body or hull by C⁻¹ D T D C, their points by C⁻¹ D, an exit point by C⁻¹ D T D,
  keeping the joint's frame whatever bone it's moved to (`_set_joint_frame_transform`, `axes.exit_rotation_wxyz`, the export's
  `keeps_joint_frame`). An exit point's axes are what the game turns held things by.
- Lights keep their Z axis along the game's direction (their arrow): their frame is M G D (`axes.frame_rotation`), like an exit point on
  no joint.

### Bone axes

Bones point down their limbs. The game's joints aim at a child along one of their axes, and the tools mirrored the right side with every
axis turned around, so a bone's axes C are its joint's axes picked and turned (`axes.aim_of`/`bone_frames`, stored as the bone's
`ttt_aim`, a signed permutation, exact):

- **Y** (the bone's length) is the joint's axis closest to the way to the child lying closest to one of the axes (looking past children
  at the joint's place; a leaf from the nearest joint above it; a joint with every joint above it at its place along its parent's bone;
  a root of that kind up).
- **The roll** is the one closest to the parent bone's, carried along while the bone carries on its chain (within 45 degrees, on its side
  of the model, on the middle line, or from the middle line onto a side through the middle bone's mirror image on that side,
  `_onto_side`). Otherwise it's the one scoring highest by X to the model's left (counting double), Z up and forward (`_roll_score`: a
  spine's or leg's X to the left, an arm's Z up until it hangs about 40 degrees), ties broken by what the mirror image picks, never by the
  order of a joint's axes or children.

Twins get Blender's mirrored bones and the middle line's X points to the left. The export takes the axes back out (`_bind_of_rest`, the
keys un-picked) and writes what the bones are as each joint's `bone` (axes and the length in the model's space: the one imported while
Blender's is within a ten-thousandth of it, `ttt_length`; Blender keeps bones by head and tail, stretched by an armature scaled under the
root like an FBX rig's 0.01). TT Lab keeps it (`OGIData.BlenderBoneKey`) and the next import uses it, so a rig comes back as it was. A bone
counts as unmoved while its rest is the one Blender made at import (`ttt_rest`) and its stored bind still goes with its axes.

## Parts and roles

A model's parts are what their rigging makes them (`parts.py`), the way Blender sets them up:

| Object | Role |
|---|---|
| A mesh the model's armature deforms (Ctrl+P > With Automatic Weights) | The skin; with shape keys, the blend skin |
| A mesh on a bone (Ctrl+P > Bone, or a Child Of, or parented to something that is) | A rigid body of that bone's joint |
| Any other mesh of an OGI | A rigid body of joint 0 |
| A typed object, or one in the exit points' or hulls' holder | An exit point or a hull (nothing of Blender's tells them apart) |
| An empty | A folder |
| Other object types (curves, text, Blender's lights) | Refused: they'd be left out. Move them outside the root or convert them to meshes |

In a scenery, what's in `Meshes` or `LODs` gets its kind by the group (`tlm_blender.role_of`: a mesh in either group is a placed mesh, an
empty in `LODs` a LOD, a mesh under a LOD its level).

### Following one bone

The game moves a part with one joint, fully. So:

- A rigid body, exit point or hull, and what it's under (`parts.carriers`), carries **at most one plain Child Of** to a bone of the
  model's armature (switched on, at Influence 1, every channel on, an owner space of World or Custom, a target space of World) and no
  other constraint that moves it. Anything else is refused (`parts.constraint_reasons`, from the `ConstraintInfo`s of the object's `ObjectInfo`). A Child Of
  switched off or at Influence 0 counts; constraints moving nothing pass; a model without an armature is refused for that alone.
- A part following a bone by its Child Of **and** another by what it's parented to (Ctrl+P > Bone on an imported one) is refused, since
  Blender moves it with both (`parts.ogi_roles`); so is one following vertexes (`parts._vertex_parent`).
- A part follows the bone of its Child Of, its bone parent (Bone Relative by the bone's pose from its rest, `use_relative_parent`) or,
  without either, the one what it's parented to follows (`_rest_world`, `parts._bone_under`). The armature object itself, and a Bone parent
  naming none of its bones, move nothing.
- A Child Of's inverse and a bone parent's parent inverse are read: the export writes the part where Blender shows it in Rest Position
  (to 1e-6). An inverse set while the bone was scaled unevenly shears the part at rest, which a node's translation, rotation and scale
  can't hold: a body's or hull's shear goes into its vertexes (`tlm_blender.shear_of`, `_shear_mesh`, `export_hull`'s `shear`), an exit
  point's is refused (`checks._placements`). An inverse set while the bone was scaled to nothing (how animations hide joints) squashes the
  part flat at rest and is refused for every part.

The checks' **Make It Follow One Bone** fix (`ttt.follow_one_bone`, `tlm_blender.follow_one_bone`; labelled Remove Its Constraints when no
Child Of to a bone is left, `Problem.fix_text`) keeps the part where Blender shows it with the armatures at rest: everything but the Child
Of of the highest influence goes (`parts.kept_child_of`), that one is made plain and its inverse worked out again; a sheared exit point is
straightened to the nearest unsheared axes, a squashed part gets its inverse set again at rest. `ttt.remove_child_of` keeps a bone
parent's placement the same way.

### Skins, shapes and attachments on export

Skins and shapes have no transform in the file: the add-on bakes where their object is under the root into the vertexes (a modder's mesh
is usually rotated and scaled against the skeleton). A body's or exit point's transform is worked out from where the object follows its
bone with the armature at rest (`_attached_placement`). A blend skin writes every shape key's weights into the facial animations.

## The checks

`checks.py` works out, before anything is written or changed, what keeps a model from being written (refused: it would break the game or
lose something) and what it's written without (warnings: the game takes it but changes it). The export refuses a model with anything
refused, and the **Twin Tech Checks** panel (`checks_ui.py`) lists all of it with a button selecting the objects concerned and fixes:
Convert to Meshes, Make It the Blend Skin, Split Into Skin and Rigid (one material may not draw both), Add Emit Colors, Make It Follow One
Bone, Keep (animations). While the model is linked, it also shows what TT Lab found about the game objects drawing it (`ModelUsers`: a
character's exit points, joint IDs and animator refused, header counts and slot animations warned about), and syncing tells what the export
writes the model without.

The rules it enforces are the game's: skeleton limits (`skeleton.check_skeleton`, see
[../models/skeletons-and-animations.md](../models/skeletons-and-animations.md#skeletons)), hulls (`hulls.check_hull`: 64 vertexes and 64
faces at most; a hull that isn't convex is written as its convex hull with a note, `tlm_blender._convex_hull`, coplanar triangles joined),
one model per material kind, emit colours on lit PS2 rigid parts ([materials.md](materials.md#emit-colours)), parts following one bone.

## Templates

**Add > Twin Tech** (`tlm_templates.py`) makes new models laid out the way imports are, so they export the same way. Their geometry is
written in the game's space and put into Blender's axes like an import:

- an OGI: a root with an armature of joint 0, a box as the rigid body of joint 0 and the exit points' and hulls' holders (the game gives
  a model of one joint and no exit points no animator and draws only its rigid models: exporting it warns, so does TT Lab reading it);
- a skydome: a dome drawn by its vertex colours;
- a model (a `Mesh`): a box with a checkered picture;
- a scenery: the box new chunks get, a 20 unit ground in `Meshes`, an empty `LODs`, an ambient and a directional light, the ground as the
  collision with a `SURF_DEFAULT_0` material, an empty dynamic scenery;
- a PS2 save icon: a 3 unit box with 0x80 vertex colours, a checkered 128×128 packed picture, one shape and the console's header.

**Add to TT Lab's Project** makes a game model, skydome or model an asset of the linked project ([live-link.md](live-link.md)).

## Collision generation

A scenery's Twin Tech Model panel has **Generate Collision** (`TTT_OT_GenerateCollision` → `tlm_scenery.generate_collision`, the geometry
in `collision_builder.py`):

- From the selected object's meshes and every mesh under it, or the whole scenery's (placed meshes and the closest level of LODs; never
  the collision, hulls or the dynamic scenery, which moves).
- Made into the collision anew, or added to it, as coarse as the game's: the dialog's Tolerance, Hull Distance and Coarser Where Crowded
  (0 and 0 keep every triangle), on one surface (the collision's first by default), corners closer than the Weld Distance one vertex, flat
  triangles and ones the collision has left out, and turned around unless Wound Like The Game's is off.
- A collision made anew has no order of the game's: TT Lab builds its tree.
- The report warns where Crash would still touch more triangles than the game takes, with the worst place.

`collision_builder.add_meshes` is the same algorithm as TT Lab's `CollisionBuilder.AddMeshes`, step by step; the steps and the reasons
are in [../rendering/viewport-editing.md](../rendering/viewport-editing.md#collision-generation) and
[../game-reference/collision.md](../game-reference/collision.md#why-collision-must-be-coarse). Change both together.

## Retargeting

The **Twin Tech Animation Retargeting** panel (`pairing_ui.py`) gives a rig the model's animations. The rig (`Object.ttt_retarget_rig`)
is an armature of the scene or imported from a model file, not the model's own.

1. **Pairing** (`pairing.py`): a table of the joint each of the rig's bones stands for (`Armature.ttt_pairs`, kept with the rig). The
   paired bones must be literally a subtree of the model's skeleton (`pairing.problems`: a bone pairs with a child of the joint its parent
   pairs with, no joint twice, nothing under a new joint paired; a broken table changes nothing). `pairing.suggest` pairs the roots, then
   top down by the joint's index or name, else by the way the bone and its subtree's middle rest from their parents within `GUESS_REACH`.
   Shape keys pair by name, then in order (`pair_shapes`).
2. **Keeping the table fitted**: picking a rig fills its tables in (`pairing_ui._rig_picked`, anew when the table was another model's).
   Drawing a panel can't write data, so a table the panel finds out of date is handed to a timer (`_fit_later`,
   `retargeting.table_fits`/`fit_table`): rows of bones and shape keys gone leave, pairs that still stand stay, the rest are guessed.
3. **The table's UI**: columns titled Target: Rig and Source: Model, sortable by clicking a title (`ttt.sort_table`,
   `Armature.ttt_pairs_sort`, `pairing.sorted_places`). The rows have no `name`, which is all UIList's own sorting and filtering go by, so
   `pairing_ui._NamesTable` does both over the two columns.
4. **Retarget** (`retargeting.py`, one undo step):
   - the bones renamed and numbered as their joints first (through short temporary names: Blender keeps 63 bytes of a name, and renames
     only the active action's curves), new bones the next joints;
   - every animation retargeted by the table (`tlm_blender.retarget_animations`, with `retarget.py`'s math and the armature objects'
     scale divided out), the copies named and IDed like the model's;
   - exit points and hulls copied onto their joints' bones (`_copy_attachment`): hulls turned with the bone (they wrap the limb), exit
     points keeping their axes (the rig's bones turn in the world as much as their joints, so the original's axes hold things the way they
     did). The rig's own attachments of the same place win, what followed a left-out joint goes to the nearest paired ancestor, and what
     follows no bone keeps its place and joint (`_kept_joint`);
   - lost joint IDs go into the notes the checks show (`NOTES_PROPERTY`), uneven pose scales are matched along the axes lying along the
     joints' (`retarget._matching_axes`);
   - the model's animations are deleted with its bones' settings of them, the copies taking their names (`_move_animations`); an animation
     animating only joints no bone stands for stays.

Nothing else of the model changes: it keeps its place, name, file and link to TT Lab, so syncing writes it without animations. The rig's
model is a model of its own (a scene armature becomes a new model of no file, `as_model`; Add to TT Lab's Project or Link to Another TT Lab
Model makes it TT Lab's). Objects marked `ttt_retarget_source` (kept hidden by older versions) are still left out of what the add-on links
and writes.

## Rules and pitfalls

- **Blender-free first**: geometry and rules go in the modules without `bpy`, tested by `tests/test_*.py` with `tests/fakes.py`.
- **Keep TT Lab and the add-on in step**: `schema.json` lists every key TT Lab writes (`SchemaTests`,
  `TlmSceneryTests.EverythingWrittenIsKnownToTheBlenderAddOn`), node kinds are in `tlm_blender.KIND_TYPES` and TT Lab's test list, and
  `collision_builder.py` mirrors `CollisionBuilder`. A rule the add-on refuses at export, TT Lab refuses when it reads.
- **Exactness**: conversions between the game's axes and Blender's only pick and negate components. Don't introduce matrix products where
  a permutation does; files have to come back byte for byte.
- **Panels can't write data**: work that a panel finds necessary goes to a timer.
- **Undo**: anything given to a data block that must survive undo (Blender IDs, URIs) goes into the undo step that makes the block. See
  [materials.md](materials.md#blender-ids-and-undo).
- **Threads**: never run Python on a thread of your own in the add-on. Blender 4.5 crashed when another thread ran Python while an
  operator ran under `temp_override`; the link is read on the main thread from a timer ([live-link.md](live-link.md)).
- **Names**: Blender keeps 63 bytes of a name; rename through short temporary names when names swap.
- **Operators say why**: an operator that can explain why it can't run stays enabled and reports the reason instead of being grayed out.

## Extending it

- **A new value of a node**: add it to `schema.json` and `schema.py`, and its panel comes from the schema (`twintech_panels.py`). TT Lab
  writes and reads it in the data class ([../models/README.md](../models/README.md#extending-it)).
- **A new node kind**: `tlm_blender.KIND_TYPES`, its role (`parts.py` or `role_of`), import and export in `tlm_blender`/`tlm_scenery`, the
  test's list in `TlmSceneryTests`, TLM.md.
- **A new check**: add it in `checks.py` as refused or a warning, with a fix in `checks_ui.py` if one can be made safely; the export picks
  it up through `export_problem`.
- **A new template**: add it to `tlm_templates.py` laid out like an import, and to `tests/blender_templates.py`, whose exports
  `TlmFixtureTests` reads.

## Tests

- **Without Blender**: `tests/test_axes.py`, `test_parts.py`, `test_tlm.py`, `test_collision_builder.py`, `test_pairing.py`,
  `test_animation_frames.py`, `test_gs_material.py`, `test_flags.py`, `test_twintech.py`, `test_link_protocol.py`, `test_link_client.py`,
  `test_link_state.py`.
- **In Blender** (each described in the add-on's README): `blender_roundtrip.py` (plain, `--edit`, `--customize`, `--swap`, `--retarget`,
  `--scaled`, and on the scenery `--collision`, `--add`), `blender_bone_axes.py`, `blender_constraints.py`, `blender_templates.py`,
  `blender_retarget.py`, `blender_deleted.py`, `blender_reimport.py`, `blender_materials.py`, `blender_emit_colors.py`, `blender_link.py`,
  `blender_use_blend.py`, `blender_edit_from_tt_lab.py`.
- **TT Lab's side**: `TlmFixtureTests` writes `tests/fixtures/ogi.tlm`, `scenery.tlm` and `save_icon.tlm` (with `TTL_UPDATE_FIXTURES=1`)
  and reads what the Blender scripts exported of them; `TestAssets.AddMirroredOgi` writes `ogi_mirrored.tlm` (a character whose joints aim
  and mirror like the game's) for `blender_bone_axes.py`. Run `blender_roundtrip.py` in Blender after changing either side.
  `BlenderLinkEndToEndTests` run `tests/blender_tt_lab_*.py` through a real TT Lab when `TTL_BLENDER` names a Blender.

## See also

- [`TT Lab/BlenderTools/README.md`](../../TT%20Lab/BlenderTools/README.md): setting up, the user's view, the test scripts
- [`TLM.md`](../../TT%20Lab/BlenderTools/TLM.md), [`LINK.md`](../../TT%20Lab/BlenderTools/LINK.md)
- [materials.md](materials.md), [live-link.md](live-link.md)
- [../models/README.md](../models/README.md), [../models/skeletons-and-animations.md](../models/skeletons-and-animations.md)
- [../game-reference/models-and-animation.md](../game-reference/models-and-animation.md)

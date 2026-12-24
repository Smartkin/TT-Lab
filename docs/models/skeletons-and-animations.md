# Skeletons and animations

How TT Lab keeps an OGI's skeleton, joint IDs, exit points and animations, how it checks what the add-on exports against what the game
can take, how its viewer poses and plays a model the game's way, and how a build gives animations the IDs the game finds them by. Read
it before you change `OGIData`, the OGI viewer, the animation player, or `AnimationIds`. The game facts behind every rule here are in
[../game-reference/models-and-animation.md](../game-reference/models-and-animation.md); the add-on's bone frames are in
[../blender-addon/README.md](../blender-addon/README.md#axes-and-bones).

## Where in the code

| File or type | What it does |
|---|---|
| [`TT Lab.Core/AssetData/Code/OGIData.cs`](../../TT%20Lab.Core/AssetData/Code/OGIData.cs) | Reads and writes the skeleton, exit points, hulls and animations; `SkeletonProblem`, `GetsAnimator`, `ResolveAnimation` |
| [`TT Lab.Core/AssetData/Code/AnimationData.cs`](../../TT%20Lab.Core/AssetData/Code/AnimationData.cs) | One animation the way the game stores it; `GetJointPose` blends like the game; `GetItemSource` |
| [`TT Lab.Core/AssetData/Graphics/TlModel/TlmAnimations.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmAnimations.cs) | Animations in model files: keys plus the game's bytes |
| [`TlmAnimationFrames.cs`](../../TT%20Lab.Core/AssetData/Graphics/TlModel/TlmAnimationFrames.cs) | `ChooseAngles`: Euler angles the game's blends follow |
| [`TT Lab.Core/Assets/Factory/AnimationIds.cs`](../../TT%20Lab.Core/Assets/Factory/AnimationIds.cs) | The IDs a build gives animations, one table per version of the game |
| [`TT Lab.Core/Extensions/GlmExtensions.cs`](../../TT%20Lab.Core/Extensions/GlmExtensions.cs) | `ToEulerAngles`: the game's Euler angles of a rotation, in doubles, no NaN at gimbal lock |
| [`TT Lab.Core/Tools/Blender/ModelUsers.cs`](../../TT%20Lab.Core/Tools/Blender/ModelUsers.cs) | What the game objects drawing a model need of it |
| [`TT Lab/Rendering/TwinSkeletonManager.cs`](../../TT%20Lab/Rendering/TwinSkeletonManager.cs) | The viewer's skeletons: `TwinSkeleton`, `TwinBone`, poses |
| [`TT Lab/Rendering/Objects/OGI.cs`](../../TT%20Lab/Rendering/Objects/OGI.cs) | An OGI in a viewport: its parts, hulls, the skeleton overlay |
| [`TT Lab/ViewModels/Editors/Code/OgiAnimationsViewModel.cs`](../../TT%20Lab/ViewModels/Editors/Code/OgiAnimationsViewModel.cs) | The OGI editor's Animation panel |
| [`TT Lab/ViewModels/Editors/Code/OgiAnimationFieldViewModel.cs`](../../TT%20Lab/ViewModels/Editors/Code/OgiAnimationFieldViewModel.cs) | A model slot's animation picker |
| add-on [`skeleton.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/skeleton.py), [`animation_frames.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/animation_frames.py), [`animator.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/animator.py), [`model_bounds.py`](../../TT%20Lab/BlenderTools/twin_tech_tools/model_bounds.py) | The add-on's side of the same rules |

## Skeletons

### What the game can take

A skeleton the game draws right has one root (joint 0), its joints numbered in the depth-first walk with children by index, at most 12
children per joint, and at most 63 joints on a skinned model ([../game-reference/models-and-animation.md](../game-reference/models-and-animation.md#skeletons)).
Both sides enforce that:

- **The add-on** refuses an armature of several root bones, a bone of more than 12 children and more than 63 bones on a skinned model
  (`skeleton.check_skeleton`; the export operator and the checks panel report it). When the bones' own indexes (their Joint type's, the
  next free ones for bones without one or with a repeated one) don't follow the walk or leave a gap, it numbers every bone in the walk's
  order, a bone's children in the order of the indexes they had, with a warning (`skeleton.number_joints`). Bodies, exit points and hulls
  following no bone get their stored joint through the same renumbering.
- **TT Lab** refuses a file whose skeleton breaks the rules, saying why and what to do (`OGIData.SkeletonProblem`). Such a file would
  break the OGI viewer: `TwinSkeletonManager` finds no parent (255) for a second root.

### Models without an animator

An OGI of one joint and no exit points gets no animator in the game: it draws only its rigid models, at the instance, never a skin
(`OGIData.GetsAnimator`). The add-on's rigid body template is such a model, and exporting one, or TT Lab reading one, warns. Building
refuses a character whose model has no animator ([../game-reference/objects-and-instances.md](../game-reference/objects-and-instances.md)).

### Rest pose

Every other model's joints rest at their bind poses, the root's included: the joints' stored `WorldTranslation` is that chain. The
viewer's bones rest there too (`TwinSkeletonManager`, `TwinSkeletonTests`). Taking the root for the origin would put a model whose root
isn't there (a character's hips) off by the root's offset at rest, and turn every limb by it while playing, tearing custom models apart
while Blender and the game show them right.

`TwinBone` keeps each bone's world rotation apart from its matrix: animations hide joints by scaling them to nothing, and joints under
them that don't inherit scale still turn with them.

### Blender's bones

The add-on shows joints as bones pointing down their limbs, with axes of their own picked from the joint's
([../blender-addon/README.md](../blender-addon/README.md#axes-and-bones)). The export writes what the bones are as each joint's `bone`
(axes and length in the model's space), which TT Lab keeps (`OGIData.BlenderBoneKey`) and hands back on the next export, so a rig comes
back into Blender as it was. The game never reads it.

## Joint IDs

A joint's `Id` is 255 for none. The OGI's header count of joint IDs (`ITwinOGI.JointIdCount`) bounds which IDs the game binds:

- TT Lab keeps the game's count while it equals the number of joints that have an ID, the way the tools wrote it, and otherwise
  (after an edit) uses the highest ID plus one, so every ID is bound (`OGIData.WorkOutJointIdCount`).
- The model file only stores the count (root data `JointIdCount`, `OGIData.JointIdCountKey`) when it differs from the highest ID plus
  one, which is what every model without ID gaps has.
- The object's own count of the IDs its animations and scripts use is the object's `JointIdCount` (`GameObjectData`), edited in the
  object's inspector.

## Exit points

The game finds exit points by their place in the list, never by their stored ID:

- The add-on writes them in the order of their IDs, then names, with their places as IDs (with a note when that changed them).
- TT Lab orders them by ID keeping the file's order for equal ones, and gives them their places as IDs, warning when they weren't
  (`OGIData.ReadExitPoints`). Every retail OGI has IDs 0 to n − 1.
- Only an exit point on a joint gets its matrix; one on no joint is the instance's place.

The object's header says how many exit points the game makes for an instance (the object's `ExitPointCount`), indexed without a check,
and characters need particular ones. `ModelUsers` collects what the game objects drawing a model need of it (a character's exit points,
joint IDs and animator refused, header counts and slot animations warned about), which the add-on's checks panel shows while it's
linked.

## Bounding box

The OGI's bounding box is its instances' own box and isn't worked out from the meshes (the tools didn't, for a fifth of the retail
models). The add-on records the meshes' rest bounds when it imports a model (`model_bounds.rest_bounds`, kept under `BOUNDS_PROPERTY`:
the skin and shape in the model's space, the bodies on their joints' bind poses) and on export writes a box around the meshes only when
they changed since (or nothing was recorded) and went past the model's box (`model_bounds.fitted_box`, with a note). Every retail model
comes back with its box.

## Animations

Animations aren't assets. Each OGI keeps the animations played on it (`OGIData.Animations`) in its own file, under its armature
(`TlmAnimations`). Game objects pair a model with an animation in their `ModelSlots` (the OGI's URI and the ID of one of its
animations). Creating a project gives every OGI the animations game objects play on it, so animations shared by several OGIs are
copied into each.

### What a file keeps of an animation

Every animation has the game's bytes (`exact`) next to every frame's local transform of every joint and its per-animation flags
(independent scaling, additional rotation). The add-on turns the keys into poses of the bones and back and carries the game's bytes with
the action. Reading (`TlmAnimations.Read`):

- keeps the game's values of every joint, frame and track whose keys still round to them (rotations closer than half a raw unit), so an
  unedited animation is its bytes and editing one bone changes only that bone;
- clamps the frame rate to 1 to `TlmAnimations.MaxFps` (31) with a warning: the header has 5 bits for it. The add-on writes an action
  faster than 31 every few frames at a rate keeping its length (`MAX_ANIMATION_FPS`);
- makes facial animations with the main animation's frames (`TlmAnimations.FacialFromKeys`; the add-on writes them so too).

`TlmAnimations.ReadStored` gives the animation of the game's bytes alone, which every file TT Lab wrote has and which the build's ID
table reads without loading the model.

### Joint counts

Every joint of the model reads the track settings of its index without a bounds check, and a few retail animations have fewer or more
joints than their model. That stays while the model has no more bones than when the animation was imported: the action keeps the count
(`model_joints`; retargeted copies keep the source model's). Once bones are added, the add-on gives every animation settings for each
(`skeleton.animation_joint_count`).

### Sampling in Blender

The add-on samples an action's curves on every frame of its frame range from its start (imported actions have a manual range from 0,
Blender keys new ones from 1; dynamic scenery movements likewise):

- a bone's rotation from the curves of its rotation mode or the ones the action has (`_rotation_components`: quaternion, Euler or axis
  and angle, shared with retargeting);
- a warning about bones whose constraints or drivers the keys don't capture (`_unbaked_bones`);
- pose locations scaled by the armature object's scale relative to the root in each bone's rest frame (`_location_stretches`): the
  bind poses have that scale, and an FBX rig's 0.01 would leave its animated translations a hundred times too long.

Independent scaling is Blender's "None" scale inheritance, which the add-on sets on the bones of Twin Tech models' armatures only
(`animator.apply_to_all_armatures` on every frame change and scene update, `animator.is_model_armature`).

### Animation IDs in the file

Animations without an ID (made in Blender) and copies of one get a new ID from 0x8000 up, and loading an OGI writes its file again when
it had any. The add-on gives them their IDs itself when it exports, kept with the action (`skeleton.animation_ids`,
`tlm_blender._give_animation_ids`): numbered in the file's order instead, adding or renaming an action would change which animation a
game object's slot plays.

These are the IDs the OGI and game objects' slots know an animation by. The game's IDs are the build's (below).

## Choosing Euler angles

The game blends a joint from frame to frame angle by angle, so the angles matter as much as the rotation
([../game-reference/models-and-animation.md](../game-reference/models-and-animation.md#euler-angles-and-gimbal-lock)):

- `GlmExtensions.ToEulerAngles` works the game's angles out of a rotation in doubles: GlmSharp's `quat.EulerAngles` gives NaN at gimbal
  lock, and the arc sine of the middle angle in floats came out a little short of a quarter turn.
- `TlmAnimationFrames.ChooseAngles` picks every frame's set of angles over the whole track, a dynamic program: frames keeping the game's
  values are fixed, the other first angles at gimbal lock are among the choices, and the cost is how far the game's blend strays from the
  shortest turn halfway between frames. For a track that comes back near where it started (its last frame no farther from its first than
  its frames from each other) the blend from the last frame into the first counts too. A step of about half a turn counts the worse way
  rounding can turn it. Picked frame by frame, a thigh passing near gimbal lock mid-stride ended on the other set and swung up to 79
  degrees off at every loop.
- The add-on's export also gives every joint whose additional rotation no game-exact animation turns by (`animation_frames.holding`)
  the additional rotation the game blends its animations best with (`animation_frames.choose_frame`,
  `tlm_blender._choose_additional_rotations`: the same costs, an axis searched over a hemisphere and refined, kept while every blend
  follows its turn within a degree or no axis is clearly better), and sets `additional_rotation` in the animations made from keys. This
  only goes into the file; the scene keeps its settings.

Measured as how far the feet stray from the slerped path during the game's blends, a retargeted run went from 53% and 118% of the
leg's length to 3% and 5% (the game's own run of Crash: 6% and 11%).

## Playing animations in the viewer

The OGI editor's Animation panel (`OgiAnimationsViewModel`) plays animations the way the game does:

- An animation lasts its frames over its rate. Looping, every frame takes 1/rate and the last blends into the first, which the frame
  slider goes on to; played once, the steps between its first and last frame take that time, ending on the last.
- Between frames `AnimationData.GetJointPose` moves translations, scales and each Euler angle straight from one frame's value to the
  next's, an angle taken round to the next's side when they're more than half a turn apart (`ReadJointAngle`), then turns the rotation
  of the angles by the joint's additional rotation. It doesn't slerp: a run that twitched a leg backwards in the game at every loop ran
  smoothly in a slerping viewer.
- The Skeleton check box (only in the OGI's own viewer, `CanShowSkeleton`: a chunk's scene would draw every instance's) draws the joints,
  the root bigger and orange, and the bones from their parents over the model in the pose shown (`OGI.DrawSkeleton` of
  `TwinSkeleton.Pose`, the overlay layer, joints a fixed size on screen). The viewport keeps the switch
  (`ViewportViewModel.ShowsSkeletons`, handed to its `RenderContext`) while the panel and the model's objects are made again, and it's a
  preference (`UiPreferences.OgiViewerSkeleton`) every OGI viewer starts with and follows.
- A model made again (another material for a slot) is at rest; the panel gives it back the frame or the bind pose it was shown in once
  the viewport says so (`ViewportViewModel.ObjectsRebuilt`).

### Picking a slot's animation

A game object's model slot picks its animation from the OGI's (`OgiAnimationFieldViewModel`) in a combo box with a search. Opening it (a
click, F4, Alt+Up/Down, Enter or Space) shows a flyout below it in place of the combo box's own list: a search box over the animations
matching every word typed in their name or ID (hex, with or without 0x, `OgiAnimationChoice.Matches`), the first match highlighted, the
arrows moving the highlight, Enter or a click picking and Escape leaving the slot as it was. A flyout's popup has no visual parent, so
nothing typed in it reaches the combo box (whose Space and Enter would pick and close its own list) or the inspector around it.

## The build's animation IDs

The game keeps every loaded chunk's animations in one table of 2500 by ID and skips an animation of an ID it already has, so an
animation needs one ID in every chunk and different animations need different IDs
([../game-reference/models-and-animation.md](../game-reference/models-and-animation.md#animation-ids)). `AnimationIds` gives them:

- **One table per version of the game** (`ITwinItemFactory.AnimationIds`, shared by the chunks' factories of a build), kept in
  `build/cache/animation_ids_ps2.json` and `animation_ids_xbox.json`. Play's builds of a few chunks use it too.
- **What an animation is** is its key, the SHA-256 of the item it makes (`AnimationIds.KeyOf` of `AnimationData.GetItemSource`), read
  from the OGIs' files (the game's bytes a file TT Lab wrote keeps, `TlmAnimations.ReadStored`; a file the add-on wrote read in a dry
  scope) and from loaded data, kept per file by its length and write time (a file written in the last 2 seconds is read again next time).
- **Planning** (`AnimationIds.Plan`) works every ID out at once when the table is first asked, from what the project's OGIs have:
  - an animation keeps each ID an OGI has it by (one spin by 3 and 0xA8, as the disc has);
  - an ID OGIs have different animations by stays the first one's; the others get the ID their animation got first, or the highest ID
    no OGI's animation has;
  - "first" is a fixed order: the version's OGIs before the other version's, the game's before the project's and mods', then the OGI's
    URI and the ID. So builds from nothing give the same IDs whichever chunk the memory gate starts first;
  - only what chunks ask for takes the table's room (`AnimationIds.Plan.AddSlot`). Past the room for every animation of the OGIs, the
    plan is made again with the animations game objects play first (`PlayedAnimations`), and an animation left without room fails the
    build when a chunk asks for it.
- **Stability**: IDs earlier builds gave stay while valid, so a project's later builds keep theirs.
- **The cache**: a chunk records its animations' IDs as `animation:` dependencies (`AnimationIds.DependencyOf`) and is rebuilt once one
  changes. IDs no chunk the cache knows of has are let go of when a build starts (not right after the cache was reset, when it knows
  none of the build folder's chunks) and once every chunk was built (`KeepOnly`). A build of what the project has keeps only its own
  chunks' animations' IDs (`RecordedAnimations`).

`OGIData.ResolveAnimation` puts each slot's animation into a chunk with the ID the table gives: copies of an ID that are still the same go
in once, the same animation by other IDs goes in by each of them, and edited copies of an ID get an ID of their own. An unedited project
keeps every one of the disc's IDs.

## Rules and pitfalls

- A skeleton rule enforced in one place must be enforced in the other: the add-on refuses to export, TT Lab refuses to read.
- Never number animations by their order in a file; IDs are kept with the actions.
- Never slerp in the viewer: the point is to show what the game shows, twitches included.
- Never give a build's animation an ID by the order chunks are built in; go through `AnimationIds`.
- Code that makes a build's output depend on an animation's ID must record it in the build cache, or builds go stale
  ([../core/building.md](../core/building.md)).

## Tests

- [`TT Lab.Core.Tests/Animations/`](../../TT%20Lab.Core.Tests/Animations/): `OgiAnimationTests`, `TlmAnimationTests`.
- [`TT Lab.Core.Tests/TwinTech/`](../../TT%20Lab.Core.Tests/TwinTech/): `AnimationFormatTests` (frame and joint counts in the flags).
- [`TT Lab.Tests/Rendering/`](../../TT%20Lab.Tests/Rendering/): `TwinSkeletonTests`, `TwinBoneTests`.
- [`TT Lab.Tests/Editor/`](../../TT%20Lab.Tests/Editor/): `OgiAnimationEditorTests` (the panel, the slot picker, data replaced whole).
- [`TT Lab.Tests/Assets/`](../../TT%20Lab.Tests/Assets/): `TlmFixtureTests` (`BlendersExportOfAimedBonesIsTheSameModel`,
  `EditsOfAimedBonesInBlenderAreTheGames`).
- The add-on: `tests/test_animation_frames.py`, `tests/blender_roundtrip.py --customize --retarget --scaled`,
  `tests/blender_bone_axes.py`.

## See also

- [../game-reference/models-and-animation.md](../game-reference/models-and-animation.md): the game's side
- [README.md](README.md): model files
- [../blender-addon/README.md](../blender-addon/README.md#retargeting): retargeting animations to another rig
- [../core/ids.md](../core/ids.md): the other IDs a build gives

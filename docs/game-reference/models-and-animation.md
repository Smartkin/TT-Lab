# Models and animation

What the retail game does with an object's model (an OGI): how it builds and walks the skeleton, which skeletons it can take, what
joint IDs and exit points are, what the model's bounding box is for, how skins are drawn, how animations play and blend, and how the
game keeps and finds animations by ID. Read this before you change TT Lab's model files, OGI data, the Blender add-on's armatures or
animation export, or how builds give animations their IDs. How TT Lab implements it is in
[../models/README.md](../models/README.md) and [../models/skeletons-and-animations.md](../models/skeletons-and-animations.md).

Verified in the PAL executable (addresses and `FUN_` names are the Ghidra project's) and the decompilation (`twinsanity-reversed`),
checked against the retail discs where counts are given.

## What an OGI is

An OGI is what an object draws: a skeleton of joints, rigid models attached to joints, at most one skin and
one blend skin (a skin with shape keys for faces), exit points, collision hulls and a bounding box. A game object pairs a model with an
animation in each of its model slots (the OGI and the ID of one of its animations); the game never has an animation without a model.

The parts' geometry and its PS2 packets are in [../twintech/ps2-hardware.md](../twintech/ps2-hardware.md); the Xbox's strips in
[../twintech/README.md](../twintech/README.md).

## Skeletons

The game builds an OGI's skeleton in joint order, every joint under its parent's, and moves every joint without a parent as its root
(`SetJointAnimations`). It works out the joints' matrices walking the skeleton from the root down, a joint's children in the order of
their indexes and each with everything under it (`TransformJoints`), and draws the joint of an index (the skin, the inverse binds, the
rigid parts) with the matrix of **that place in the walk** (`DrawOgi`). So a skeleton the game draws right has:

- **one root, joint 0**;
- its joints **numbered 0 to n − 1 in that walk's order** (depth first, children by index). Every joint coming after its parent isn't
  enough: a bone added under a hand took another joint's matrix. Every model of both discs is numbered this way;
- **at most 12 children per joint**: `GetJointAnimationFromParentJoint` has nothing for a 13th, whose children then read from
  nothing;
- **at most 63 joints on a skinned model**: the skin's joint count goes into 6 bits of a VIF UNPACK.

Every model's joints rest at their bind poses, the root's included: the joints' stored `WorldTranslation` is that chain. A model's root
isn't necessarily at the origin (a character's hips; 30 of the PAL version's 507 OGIs, the crow's nest 7.9 units down, a platform
turned).

### Models without an animator

An OGI of **one joint and no exit points gets no animator** (`ModelNode::SetOgi`): the game draws only its rigid models, at the
instance, and never a skin.

## Joint IDs

A joint's `Id` is not an index. 255 means none, which most joints have: 413 of the PAL version's 451 OGIs have no IDs at all. IDs are
what the object's animations and scripts find their joints by (the animator's camera joints).

Two counts bound them:

- The **object's header** counts the IDs its animations and scripts use (the object's `JointIdCount`).
- The **OGI's header** has its own count (header byte 2, TwinTech's `ITwinOGI.JointIdCount`).

`SetAnimatorOgi` binds every ID below the smaller of the two, looking each up among the joints. Lookups past them have no check. The
tools wrote, as the OGI's count, how many joints have an ID, which every OGI of both discs has (474 PS2 NTSC, 497 Xbox). For the 4 OGIs
whose IDs have gaps that leaves the higher IDs unbound (the throne's OGI 43D has IDs 0 and 12 and a count of 2). Of the PAL version's
objects, 419 have their first model's count, 53 fewer and 16 more.

## Exit points

Exit points are the places an instance holds things (a character's hand is 0 and its head 1, a claw's hand 8). The game finds them by
**their place in the list** (`BindExitPoints` binds the instance's exit point of an index to the OGI's of that index); the stored ID is
never read. Every retail OGI has IDs 0 to n − 1 anyway.

- Only an exit point on a joint gets a matrix of its own; one on no joint is the instance's place.
- The game makes as many exit points for an instance as its object's header says (the object's exit point count, 6 bits) and indexes
  them **without checking**. 431 of the PAL version's objects have their first model's count, 50 fewer and 7 more.

## Bounding box

The OGI's bounding box is its instances' own box (`SetCollisionOgi`), used for:

- their collision when the model has no hulls (which also places them in the scenery's tree);
- box shadows, physics bodies' sides, attachments' depth;
- cutscene framing, which reads the lower corner's W.

The tools made it around the meshes at rest with W 1 (417 of the PAL version's 508 models). 65 are bigger, the crates' pieces have
their physics bodies' box, and 10 don't hold their meshes at rest. So the box is data of its own, not something to work out from the
meshes. An OGI without hulls collides as its box ([collision.md](collision.md#collision-hulls)).

## Skins

The game draws a skin's parts with their materials' VU1 programs (the decomp's `SetSkinDMA`), but only the LitSkinnedModel program
(type 4) takes a skin's packets. Every PAL and Xbox skin and blend skin has a material whose first shader is LitSkinnedModel (NTSC's
beach has one StandardLit part, Cortex's in the training cutscene, which PAL made LitSkinnedModel). **A skin drawn with a material of
another first shader hangs the game.** See [materials-and-rendering.md](materials-and-rendering.md#shader-types).

Each skinned vertex refers to up to 3 joints of its batch's palette with weights. Skins of both versions keep their normal in the
position's W and the UV's Z and W.

## Animations

### What an animation holds

An animation has every joint's track settings and frames of local transforms (translation, Euler angles, scale), plus per animation
flags (independent scaling, additional rotation), and an optional facial animation of shape weights. Its frames per second are 5 bits
of its header (bits 18-22): every retail animation has 25, and 0 divides by zero (`ConstructAnimationSettings` plays it for frames over
the rate).

### How the game plays it

- **Length** (`SetAnimationData`, `ConstructAnimationSettings`): an animation lasts its frames over its rate. Looping, every frame
  takes 1/rate and the last blends into the first. Played once, the steps between its first and last frame take that time, ending on
  the last.
- **Between frames** (`AnimateJoint`): translations, scales and **each Euler angle straight** from one frame's value to the next's.
  An angle is taken round to the next's side when they're more than half a turn apart (`ReadJointAngle`). The rotation of the angles
  is turned by the joint's additional rotation. The game does not slerp.
- **Joints**: every joint of the model reads the track settings of its index from the animation playing, **without a bounds check**.
  A few retail animations have fewer or more joints than their model (Crash has animations of 62 joints and one of 2, of his 51).
- **Facial weights** are read at the main animation's frame.

### Independent scaling

A joint with independent scaling still moves with its parent's whole transform (its offset gets the parent's scale); only its own axes
leave out the parent's scale. That's Blender's "None" scale inheritance. Animations hide joints by scaling them to nothing, and joints
under them that don't inherit scale still turn with them. OGI 393's first animation scales the joint above everything to 0.3 and each
part to 0.32 and ends on the bind pose at that size.

### Euler angles and gimbal lock

Because the game blends angle by angle, the angles chosen for a rotation matter:

- Every rotation has two sets of angles, (x, y, z) and (x + ½ turn, ½ turn − y, z + ½ turn). Blending from one frame's set to the
  other set of the next frame swings the joint around.
- Close to a middle angle of a quarter turn (gimbal lock) neither set blends along the turn.

So a tool writing animations has to pick each frame's set so the game's blend follows the shortest turn, over the whole track
(including from the last frame into the first when the track loops back near its start), and can use the joint's additional rotation
to keep gimbal lock away. A leg near gimbal lock mid-stride otherwise swings far off its path at every loop.

## Animation IDs

The game keeps the animations of **every chunk it has loaded in one table of 2500** at the ID's low 15 bits (`ResourceIndexMask`,
with no check that it's in the table), and **skips an animation of an ID it already has** (`ResourceReaderFor`). It only finds
animations through objects' model slots, cutscenes included (the decomp's `resourcetables.cpp`). So:

- an animation must have the **same ID in every chunk**;
- **other animations must have other IDs**, across every chunk that can be loaded together;
- every ID must be **below 2500**.

The disc follows this: the NTSC disc has 1074 animation IDs, up to 0x679, each of one content in every chunk. One animation can have
several IDs (one spin has CrashSpin's 3 and CrashSpinWithCortex's 0xA8; the crates' breaks 9/A/B, 10/17, 12/16, 108/10B and 109/10C).

If two different animations share an ID, whichever chunk loads first wins: an edited copy of Crash's idle given the same low bits as a
model's own idle replaced it, and the model played an animation made for another skeleton.

## Rules for tools

- One root, joints numbered in the depth-first walk, 12 children at most, 63 joints at most on a skinned model.
- A model of one joint and no exit points shows no skin and plays no animation.
- Keep the OGI's joint ID count at least as high as the highest ID used, plus one.
- Exit points are by place: write them in ID order with their places as IDs.
- Keep the bounding box unless the meshes outgrew it.
- Skins' materials start with LitSkinnedModel.
- Animations: 1 to 31 frames a second, Euler angles chosen for the game's blend, one ID per content below 2500 and the same in every
  chunk.

## See also

- [../models/README.md](../models/README.md), [../models/skeletons-and-animations.md](../models/skeletons-and-animations.md): TT Lab's
  side
- [../blender-addon/README.md](../blender-addon/README.md#axes-and-bones): how Blender shows skeletons
- [objects-and-instances.md](objects-and-instances.md): object types, what characters need of their model
- [collision.md](collision.md#collision-hulls): the hulls OGIs carry
- [cutscenes.md](cutscenes.md): cutscenes find animations through slots too

# Collision

What the retail game does with a chunk's collision: the triangles and their tree, the collision surfaces and what each of their values
does, the convex hulls models and chunk links carry, and why a level's collision must be far coarser than the meshes drawn on it. Read
this before you change how TT Lab stores, builds or generates collision. How TT Lab edits and generates it is in
[../rendering/viewport-editing.md](../rendering/viewport-editing.md#collision-editing) and
[../blender-addon/README.md](../blender-addon/README.md#collision-generation).

Verified in the PAL executable (addresses and `FUN_` names are the Ghidra project's) and the decompilation (`twinsanity-reversed`),
checked against the retail discs where counts are given.

## The collision data

A chunk's collision (TwinTech's `ITwinCollision`, `PS2AnyCollisionData`/`XboxAnyCollisionData`) is:

- **Vertexes**: positions.
- **Triangles** (`TwinCollisionTriangle`): three 18 bit vertex indexes and a 10 bit surface index packed in 64 bits. So a chunk's
  collision indexes 262144 vertexes and 1024 surfaces at most; TwinTech refuses writing more.
- **Groups** (`TwinCollisionGroup`: `Count`, `FirstTriangle`): runs of the triangles, which the tree's leaves point at. The triangles
  are stored reordered so each leaf's are contiguous.
- **Nodes** (`TwinCollisionNode`, the game's CollisionNode, the tools' "collision triggers"): the boxes of a binary tree. An inner
  node's `FirstChild`/`SecondChild` (kept in the box's min and max W) are its children's indexes; a leaf has the bitwise not of its
  group (`~group`) in both.
- A version field (3001) that's read and never checked.

### Winding

The game winds 78% of its level triangles with their right-handed normal pointing **into** the solid (a floor's normal points down),
the other way from the meshes drawn on them. Collision made from meshes is therefore turned around.

### The tree and its queries

The game's ray cast (`CheckCollisionRayCast` 0x27fb58) tests the segment against both children of every box it enters and every
triangle of every leaf it reaches. A box query (`FUN_0027f310`) gathers at most 256 leaves. The tree's own root box is never read: rays
and box queries start at its children.

The retail trees are balanced trees halved by triangle count until a leaf holds 30 triangles or fewer: leaves of 13 to 31 triangles,
all at the same depth, with about 7-10% overlap between siblings. TT Lab's `BvhBuilder` with `Strategy.MedianBestAxis` and 30
(`DefaultMaxLeafTriangles`) makes such trees again within a few boxes and at the same cost per ray; see
[../core/building.md](../core/building.md).

Instances only take part in the level's collision checks while they're in a scenery tree node: the game keeps every instance in the
deepest tree node whose cell holds its box, and leaves one in none out. So the scenery root's cell must hold every place objects go
([scenery.md](scenery.md)).

## Why collision must be coarse

The player only collides with **32 triangles at a time** (the decomp's `GatherTriangleContacts`):

- The game gathers the triangles in the character's hull box grown by 0.3 and the frame's motion.
- With 32 or more there, it tries again with the motion cut to 80, 60, 40 and 20%, keeps the last try and only the first 32
  triangles it found.

So on collision as fine as a mesh, Crash crawls at a fifth of his speed and gets stuck. Retail collision is much coarser than its
meshes: l03stock's platform, a mesh of 167 triangles, stands on a box of 12. Retail floors have a median of 6 to 8 triangles in Crash's
box and 99% of spots fewer than 32 (a few places have more: l03stock has 123 floor spots of 32 or more).

## Collision surfaces

Every triangle names a surface. The game copies the **default chunk's** surfaces into one table of 128 (`SurfaceTable`, with no room
check) that every chunk's collision finds them in by ID, so the default chunk's surfaces must be numbered without gaps
([objects-and-instances.md](objects-and-instances.md) covers layout indexes). A surface (TwinTech's `ITwinSurface`, TT Lab's
`CollisionSurfaceData`) has:

### Sounds and particles by contact kind

The game plays a surface's sounds and particles by contact kind: 0 impact, 1 and 2 steps, 3 land, 4 hard impact, 5 scrape.

- Objects landing on it play kind 0 (4 when the hit is hard) and kind 5 while scraping.
- Scripts play any kind with `DoSound`'s bits 19-22 (0xF plays the slots).
- The player's own footsteps come from the character's sound table by surface ID, not from the surface.
- The particles (kinds 0, 1, 2 and 4; land and scrape have none, `GetSurfaceParticle` 0x282160) are indexes into the default chunk's
  particle systems: the game plays entry index + 1 of its table of systems (`FUN_00223ad0`), which the default chunk's systems fill
  first. 0xFFFF is none.

### Physics parameters

Ten floats (`PhysicsParameters`):

| Index | Meaning |
|---|---|
| 0-4 (`SurfacePhysics`: impact, hard impact, scrape, step, land) | Each contact kind's volume scale, −1 leaving the volume as it is |
| 5 (`GroundAcceleration`) | How fast a character's velocity gets to what it's steered at, in units/s²: 1000000 on most, 5 or 2 on slippery ground, 120 on liquids |
| 6 (`Friction`) | Rigid bodies' grip, with their own friction: 1 on most, 0.05 on ice. Characters steer in the air by 10 + 40 times it |
| 7 (`Restitution`) | What rigid bodies' bounce is multiplied by: 0.5 on soft ground, 0.1 on liquids |
| 8, 9 (`DownhillPull`, `DownhillPullSlope`) | How hard ground steeper than the slope (the ground normal's Y below index 9) pulls a character downhill |

The `Flow` vector is a velocity along X and Z the surface carries characters along at ((0, 0, 0, 1) in retail).

### Flags

`Enums.SurfaceCollisionFlags`:

| Bit | Flag | Meaning |
|---|---|---|
| 4 | `SolidToPlayerProbes` | The characters touch it and their ray casts hit it: their collision, ground search and move probes |
| 5 | `BlocksCamera` | The camera's ray casts hit it, and it keeps the camera out of instances' hulls |
| 6 | `SolidToObjects` | Ground for objects: their ray casts hit it, rigid bodies rest on it, instances snap to it |
| 7 | `BlocksLineOfSight` | Lines of sight stop at it (the scripts' `CanSeePlayer`, `ClearLineOfSightToFocus`, `PlayerVisible`) |
| 8 | `SendsContactMessageToObjects` | A rigid body touching it hands its agent the surface's contact message (`DynamicBody::SurfaceContact`) |
| 9 | `SendsContactMessageToPlayer` | The player standing on it gets the contact message. Both are set on the deadly surfaces |
| 10 | `Sticky` | The Rollerbrawl's ball packs snow on rolling over it |
| 11 | `Soft` | Nina clings to and slides down upright walls of it, and skid trails are laid on it. Footprints go by surface ID |
| 20 | `SolidToPlayer` | The player's body collides with it; surfaces without it (water, the camera's and AI's walls) are passed through |

Bits 0-3 are the tools' tags and bits 12-19 are set on every surface; none of them are read.

### The contact message

The `ContactMessage` (`TwinContactMessage`, the game's ContactMessage, which the scripts' damage commands send too) is a point, the
kinds of hit the contact is (`Enums.ContactKinds`), the `Damage` and 11 bytes of the tools' memory:

- The kinds are named after what sends them in retail: the surfaces (FallingThrough 0x4, Electric 0x80, GenericHit 0x400 the
  instant death, Burning and Sinking 0x800008 lava, Water and Sinking 0x2800000 drowning, Water 0x2000000), the engine (a crush,
  hitting back, particles with collision spheres burning a character) and the scripts' CreateDamage. Only the scripts' conditions test
  them, besides the drowned staying still and lava melting the Rollerbrawl's snow.
- Rigid bodies touching the level's collision are told of a surface with any kind, whatever its flags.
- The deadly surfaces have a `Damage` of 100; a damage of 0 never reaches the agent's script.

## Collision hulls

Convex hulls (TwinTech's `TwinCollisionHull`, the game's `ModelCollisionData`, verified in `HullsIntersect`, `BuildBoxHull` and
`PackBuiltHull`) are carried by:

- **OGIs**, on their joints (joint 0xFF is the model's own space). The game makes a box of the OGI's bounds for OGIs without any
  ([models-and-animation.md](models-and-animation.md#bounding-box)).
- **Dynamic scenery models**.
- **Chunk links** (`TwinChunkLinkHull`), where they're loading zones (below).

A hull's blob is:

1. its vertexes;
2. one outward plane per face (n·p + w ≤ 0 inside);
3. the unique edge directions and face normals: the separating axes of the SAT test (A's normals, B's normals, cross products of both
   hulls' edge directions);
4. the faces' offsets;
5. the faces (a count, then vertexes, counter-clockwise from outside);
6. the edges (vertex pairs).

The retail files have no per-hull collision surface (the loader only reads one in another file mode).

The game collides hulls as convex shapes: separating axes for two hulls, a point or sphere behind every face's plane. It copies a
hull's vertexes into 64 places on its stack (`HullsIntersect`) and a distance per plane into 64 (`SphereInPlanes`), **without
checking**: retail hulls have 24 vertexes and 33 planes at most, and a hull past 64 of either overwrites the stack. TwinTech refuses
writing more (`TwinCollisionHull.MostVertexes`/`MostPlanes`).

### Chunk link hulls are loading zones

A chunk link's hulls decide when the linked chunk loads (`LoadLinkedChunks` 0x2aa118): it only loads while the player's position is
inside one of them (`IsPointInsideHull` reads only the planes). A link without hulls always loads its chunk. 55 of the PAL version's 337
links have hulls, all boxes. See [triggers-links-and-navigation.md](triggers-links-and-navigation.md) for chunk links.

## Rules for tools

- Keep collision coarse: hulls where they stay close to the mesh, simplified surfaces elsewhere, so the player never touches 32
  triangles at once.
- Wind collision triangles with the normal into the solid.
- Number the default chunk's surfaces without gaps and keep them within 128.
- Keep hulls convex and within 64 vertexes and 64 planes.
- Make the scenery root's cell hold all of the collision and every place objects go.

## See also

- [../rendering/viewport-editing.md](../rendering/viewport-editing.md#collision-generation): how TT Lab generates and edits collision
- [../blender-addon/README.md](../blender-addon/README.md#collision-generation): the add-on's Generate Collision
- [scenery.md](scenery.md): the scenery tree and the root cell
- [models-and-animation.md](models-and-animation.md): OGIs' hulls and bounds

# MeshTopologyToolkit.Destruction

Breaks a closed mesh into destruction pieces. Seed points are generated (or given), a 3D Voronoi diagram is built
from them, and the mesh is sliced along the cell walls. The new faces get a material you choose and a box-projected
UV mapping. The result is a scene with one node per piece, placed at the center of the piece, with the mesh of the piece
centered on the node.

```csharp
using MeshTopologyToolkit.Destruction;

var result = MeshDestroyer.Fracture(new MeshReference(mesh, material), new DestructionOptions
{
    PieceCount = 24,
    RandomSeed = 7,
    CapMaterial = insideMaterial,   // may be one of the materials of the mesh
    CapUvScale = 0.5f,              // world units per UV tile
    GenerateCollision = true,
});

FileContainer scene = result.Container;
```

## Collision

With `GenerateCollision` every piece also gets a convex hull. The hulls are described with the physics types of the
core library, which follow COLLADA `library_physics_models`: a `PhysicsModel` with one `RigidBody` per piece, each
with a `PhysicsShape` holding the hull (`ConvexMesh`), mass from the volume and `DestructionOptions.Density`, and a
mass frame at the center of mass. `InstanceRigidBody` binds every body to its node
(`FileContainer.PhysicsModels`, `FileContainer.PhysicsInstances`). A flat or degenerate piece gets a box hull.

The same data maps to glTF `KHR_physics_rigid_bodies` (motion, convex hull collider, physics material), but no file
format writes it yet.

## Notes

- The mesh must be closed and wound counter-clockwise (see `MeshTopologyToolkit.Csg`). Only LOD 0 triangles are used.
- Pieces keep position, normal, tangent, texture coordinates and color. Other attributes are dropped. Cap vertices get
  white color.
- `SeparateIslands` turns a piece that falls apart into several pieces (a Voronoi cell can cut a non-convex mesh in two).

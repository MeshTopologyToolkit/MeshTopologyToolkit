# MeshTopologyToolkit.Csg

Constructive solid geometry (union, subtract, intersect, inverse) on `IMesh`, implemented with BSP trees.
All vertex attributes common to both meshes (normals, UVs, colors, ...) are interpolated across cuts, and
material indices of the draw calls are preserved.

```csharp
using MeshTopologyToolkit.Csg;

IMesh result = box.Subtract(sphere);
```

Inputs should be closed (watertight) meshes with consistent outward-facing winding. Only LOD 0 triangle
draw calls are used; morph targets and skins are dropped.

- Attributes present in both meshes are interpolated if their elements are `float`, `Vector2`, `Vector3` or `Vector4`
  (or convertible to them). Other attributes, and `JOINTS`/`WEIGHTS`, are dropped from the result.
- `CsgOptions.Epsilon` is relative to the largest dimension of the meshes.
- `CsgSolid.SkippedTriangleCount` reports degenerate source triangles that were ignored; they leave holes.
- Vertices created on the cut seams are welded, and the options of the first operand are used for the result.

## Performance

Like csg.js, the BSP tree is built from the polygons in order, without a splitter heuristic. The tree of a convex
surface (a sphere, for example) is a chain as deep as the polygon count, so the cost grows roughly quadratically:
uniting two spheres of about 4000 triangles each took about two seconds and two of about 9000 triangles each about ten. The result is also fragmented
by the splits; `CsgOptions.MergeCoplanarTriangles` merges the fragments back.

## Attribution

The algorithm is ported from [csg.js](https://github.com/evanw/csg.js)
(MIT License, Copyright (c) 2011 Evan Wallace).

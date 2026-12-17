using System.Numerics;
using MeshTopologyToolkit.Csg;

namespace MeshTopologyToolkit.EditablePoly;

public enum BooleanKind { Union, Subtract, Intersect }

/// <summary>Boolean operations between two polygon meshes (through the toolkit's CSG), with the triangles merged back into polygons.</summary>
public static class BooleanOps
{
    /// <summary>
    /// Combines <paramref name="b"/> into <paramref name="a"/>. The result is in the local space of A. Both meshes must be closed.
    /// </summary>
    public static OpResult Combine(PolyMesh a, Matrix4x4 aLocalToWorld, PolyMesh b, Matrix4x4 bLocalToWorld, BooleanKind kind)
    {
        if (!a.Topology.IsClosed || !b.Topology.IsClosed)
            return OpResult.Fail(a, SubSelection.Empty, "Boolean operations need closed objects (no open borders).");
        if (!Matrix4x4.Invert(aLocalToWorld, out var worldToA))
            return OpResult.Fail(a, SubSelection.Empty, "The first object has no valid transform.");

        var bToA = bLocalToWorld * worldToA;
        var moved = MeshMerge.Attach(PolyMesh.Empty, b, bToA);
        if (bToA.GetDeterminant() < 0)
            moved = new PolyMesh(moved.Positions, moved.Faces.Select(f => f.Flipped()).ToList());

        var meshA = PolyMeshConverter.ToMesh(a, "A");
        var meshB = PolyMeshConverter.ToMesh(moved, "B");
        IMesh result;
        try
        {
            result = kind switch
            {
                BooleanKind.Union => meshA.Union(meshB),
                BooleanKind.Subtract => meshA.Subtract(meshB),
                _ => meshA.Intersect(meshB),
            };
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            return OpResult.Fail(a, SubSelection.Empty, "The boolean operation failed: " + e.Message);
        }
        var poly = PolyMeshConverter.FromMesh(result, 1e-4f);
        if (poly == null || poly.Faces.Count == 0)
            return OpResult.Fail(a, SubSelection.Empty, kind == BooleanKind.Intersect ? "The objects do not overlap." : "The result is empty.");
        return new OpResult(MergeCoplanarOps.Cleanup(poly), SubSelection.Empty);
    }
}

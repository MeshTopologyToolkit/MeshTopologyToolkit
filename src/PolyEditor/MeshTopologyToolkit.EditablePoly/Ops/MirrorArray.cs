using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

public enum MirrorKeep { Both, Positive, Negative }

/// <summary>Symmetry: the mesh and its reflection across a plane of its local space.</summary>
public static class MirrorOps
{
    /// <summary>
    /// Reflects across the plane <c>coordinate(axis) = offset</c>. With <paramref name="keep"/> set to one side the other side is cut off first.
    /// Vertices within <paramref name="weld"/> of the plane are welded into one.
    /// </summary>
    public static OpResult Mirror(PolyMesh mesh, int axis, float offset, MirrorKeep keep, float weld)
    {
        axis = Math.Clamp(axis, 0, 2);
        var normal = axis == 0 ? Vector3.UnitX : axis == 1 ? Vector3.UnitY : Vector3.UnitZ;
        float Coord(Vector3 p) => Vector3.Dot(p, normal);

        var source = mesh;
        if (keep != MirrorKeep.Both)
        {
            var cut = SliceOps.Slice(mesh, normal, offset);
            if (cut.Success)
                source = cut.Mesh;
            float sign = keep == MirrorKeep.Positive ? 1f : -1f;
            var kept = Enumerable.Range(0, source.Faces.Count).Where(f =>
            {
                var c = source.Faces[f].Vertices.Aggregate(Vector3.Zero, (s, v) => s + source.Positions[v]) / source.Faces[f].Count;
                return (Coord(c) - offset) * sign >= -1e-6f;
            }).Select(f => source.Faces[f]).ToList();
            if (kept.Count == 0)
                return OpResult.Fail(mesh, SubSelection.Empty, "Nothing is left on that side of the mirror plane.");
            source = MeshEdit.Compact(source.Positions, kept).Mesh;
        }

        weld = Math.Max(0f, weld);
        var positions = source.Positions.ToList();
        for (int v = 0; v < positions.Count; ++v)
            if (MathF.Abs(Coord(positions[v]) - offset) <= weld)
                positions[v] += normal * (offset - Coord(positions[v]));
        int count = positions.Count;
        var map = new int[count];
        for (int v = 0; v < count; ++v)
        {
            var p = positions[v];
            if (MathF.Abs(Coord(p) - offset) <= weld)
            {
                map[v] = v;
                continue;
            }
            map[v] = positions.Count;
            positions.Add(p - normal * (2f * (Coord(p) - offset)));
        }
        var faces = source.Faces.ToList();
        foreach (var f in source.Faces)
            faces.Add(f.WithVertices(f.Vertices.Select(v => map[v]).ToList(), f.Uv).Flipped());
        // A polygon that lies in the mirror plane exists twice (the original and its reflection); both are inside the result.
        var offPlane = faces.Where(f => f.Vertices.Any(v => MathF.Abs(Coord(positions[v]) - offset) > weld + 1e-6f)).ToList();
        if (offPlane.Count > 0 && offPlane.Count < faces.Count)
            faces = offPlane;
        return new OpResult(MeshEdit.Compact(positions, faces).Mesh, SubSelection.Empty);
    }
}

/// <summary>Repeating a mesh with a step transform.</summary>
public static class ArrayOps
{
    public const int MaxCount = 200;
    public const int MaxFaces = 200000;

    /// <summary>
    /// Copies of the mesh: copy k has the step transform applied k times. The step scales and rotates (degrees, X then Y then Z) about
    /// <paramref name="pivot"/> and then moves by <paramref name="move"/>.
    /// </summary>
    public static OpResult Array(PolyMesh mesh, int count, Vector3 move, Vector3 rotateDegrees, Vector3 scale, Vector3 pivot)
    {
        count = Math.Clamp(count, 1, MaxCount);
        if ((long)mesh.Faces.Count * count > MaxFaces)
            return OpResult.Fail(mesh, SubSelection.Empty, $"The array would have more than {MaxFaces} polygons.");
        float rad = MathF.PI / 180f;
        var step = Matrix4x4.CreateTranslation(-pivot)
            * Matrix4x4.CreateScale(scale)
            * Matrix4x4.CreateRotationX(rotateDegrees.X * rad) * Matrix4x4.CreateRotationY(rotateDegrees.Y * rad) * Matrix4x4.CreateRotationZ(rotateDegrees.Z * rad)
            * Matrix4x4.CreateTranslation(pivot) * Matrix4x4.CreateTranslation(move);
        var result = mesh;
        var accumulated = Matrix4x4.Identity;
        for (int k = 1; k < count; ++k)
        {
            accumulated *= step;
            var copy = MeshMerge.Attach(PolyMesh.Empty, mesh, accumulated);
            if (accumulated.GetDeterminant() < 0)
                copy = new PolyMesh(copy.Positions, copy.Faces.Select(f => f.Flipped()).ToList());
            result = MeshMerge.Attach(result, copy, Matrix4x4.Identity);
        }
        return new OpResult(result, SubSelection.Empty);
    }
}

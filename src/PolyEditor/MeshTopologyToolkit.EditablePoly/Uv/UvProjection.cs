using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// A mapping gizmo: the transform that puts the mesh into gizmo space (centered on the origin; planar and box mapping add 0.5 so the unit
/// square is the texture), plus tiling, offset, rotation (degrees) and flips applied to the result.
/// </summary>
public sealed record UvGizmo(Matrix4x4 LocalToGizmo, Vector2 Tiling, Vector2 Offset, float RotateDegrees, bool FlipU, bool FlipV)
{
    public static UvGizmo Identity { get; } = new(Matrix4x4.Identity, Vector2.One, Vector2.Zero, 0f, false, false);

    /// <summary>
    /// A gizmo around the given polygons (all when null): centered on their bounds, its Z axis along the chosen local axis (0 X, 1 Y, 2 Z),
    /// scaled so the bounds fill the texture when <paramref name="fit"/> is set (cylinders only along their axis; spheres not at all).
    /// </summary>
    public static UvGizmo Around(PolyMesh mesh, IEnumerable<int>? faces, int axis, bool fit, Vector2 tiling, Vector2 offset, float rotateDegrees, bool flipU = false, bool flipV = false)
    {
        var vertices = (faces ?? Enumerable.Range(0, mesh.Faces.Count)).Where(f => f >= 0 && f < mesh.Faces.Count).SelectMany(f => mesh.Faces[f].Vertices).Distinct().ToList();
        var center = vertices.Count == 0 ? Vector3.Zero : new BoundingBox3(vertices.Select(v => mesh.Positions[v])).Center();
        var toAxis = axis switch
        {
            0 => new Matrix4x4(0, 0, 1, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1),
            1 => new Matrix4x4(0, 1, 0, 0, 0, 0, 1, 0, 1, 0, 0, 0, 0, 0, 0, 1),
            _ => Matrix4x4.Identity,
        };
        var matrix = Matrix4x4.CreateTranslation(-center) * toAxis;
        if (fit && vertices.Count > 0)
        {
            var box = new BoundingBox3(vertices.Select(v => Vector3.Transform(mesh.Positions[v] - center, toAxis)));
            var size = box.Max - box.Min;
            matrix *= Matrix4x4.CreateScale(size.X > 1e-9f ? 1f / size.X : 1f, size.Y > 1e-9f ? 1f / size.Y : 1f, size.Z > 1e-9f ? 1f / size.Z : 1f);
        }
        return new UvGizmo(matrix, tiling, offset, rotateDegrees, flipU, flipV);
    }

    /// <summary>Tiling, flips, rotation and offset applied to a raw projected coordinate.</summary>
    public Vector2 Finish(Vector2 raw)
    {
        var p = new Vector2(raw.X * Tiling.X, raw.Y * Tiling.Y);
        if (FlipU)
            p.X = -p.X;
        if (FlipV)
            p.Y = -p.Y;
        if (RotateDegrees != 0f)
        {
            float r = RotateDegrees * MathF.PI / 180f, c = MathF.Cos(r), s = MathF.Sin(r);
            p = new Vector2(p.X * c - p.Y * s, p.X * s + p.Y * c);
        }
        return p + Offset;
    }
}

/// <summary>UVW mapping: planar, box, cylindrical and spherical projection of polygons.</summary>
public static class UvMapping
{
    private static HashSet<int> Targets(PolyMesh mesh, IEnumerable<int>? faces) =>
        faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();

    private static PolyMesh Map(PolyMesh mesh, IEnumerable<int>? faces, Func<int, PolyFace, Vector2[]> project)
    {
        var picked = Targets(mesh, faces);
        var result = mesh.Faces.Select((face, f) => picked.Contains(f) ? face.WithUv(project(f, face)) : face).ToList();
        return new PolyMesh(mesh.Positions, result);
    }

    private static Vector3 ToGizmo(PolyMesh mesh, int vertex, UvGizmo g) => Vector3.Transform(mesh.Positions[vertex], g.LocalToGizmo);

    public static PolyMesh Planar(PolyMesh mesh, IEnumerable<int>? faces, UvGizmo gizmo) =>
        Map(mesh, faces, (f, face) => face.Vertices.Select(v => { var p = ToGizmo(mesh, v, gizmo); return gizmo.Finish(new Vector2(p.X + 0.5f, p.Y + 0.5f)); }).ToArray());

    public static PolyMesh Box(PolyMesh mesh, IEnumerable<int>? faces, UvGizmo gizmo) =>
        Map(mesh, faces, (f, face) =>
        {
            var corners = face.Vertices.Select(v => ToGizmo(mesh, v, gizmo)).ToList();
            var n = MeshEdit.Newell(corners, Enumerable.Range(0, corners.Count).ToList());
            float ax = MathF.Abs(n.X), ay = MathF.Abs(n.Y), az = MathF.Abs(n.Z);
            return corners.Select(p =>
            {
                Vector2 raw;
                if (ax >= ay && ax >= az)
                    raw = new Vector2(n.X >= 0 ? -p.Z : p.Z, p.Y);
                else if (ay >= az)
                    raw = new Vector2(p.X, n.Y >= 0 ? -p.Z : p.Z);
                else
                    raw = new Vector2(n.Z >= 0 ? p.X : -p.X, p.Y);
                return gizmo.Finish(raw + new Vector2(0.5f));
            }).ToArray();
        });

    private static float[] FixSeam(float[] u)
    {
        if (u.Length == 0)
            return u;
        float min = u.Min(), max = u.Max();
        if (max - min <= 0.5f)
            return u;
        return u.Select(x => x < max - 0.5f ? x + 1f : x).ToArray();
    }

    public static PolyMesh Cylindrical(PolyMesh mesh, IEnumerable<int>? faces, UvGizmo gizmo) =>
        Map(mesh, faces, (f, face) =>
        {
            var corners = face.Vertices.Select(v => ToGizmo(mesh, v, gizmo)).ToList();
            var u = FixSeam(corners.Select(p => MathF.Atan2(p.Y, p.X) / (2f * MathF.PI) + 0.5f).ToArray());
            return corners.Select((p, i) => gizmo.Finish(new Vector2(u[i], p.Z + 0.5f))).ToArray();
        });

    public static PolyMesh Spherical(PolyMesh mesh, IEnumerable<int>? faces, UvGizmo gizmo) =>
        Map(mesh, faces, (f, face) =>
        {
            var corners = face.Vertices.Select(v => ToGizmo(mesh, v, gizmo)).ToList();
            var u = corners.Select(p => MathF.Atan2(p.Y, p.X) / (2f * MathF.PI) + 0.5f).ToArray();
            var pole = corners.Select(p => { float r = p.Length(); return r > 1e-9f && MathF.Abs(p.Z) / r > 0.99999f; }).ToArray();
            var free = Enumerable.Range(0, u.Length).Where(i => !pole[i]).ToList();
            var fixedFree = FixSeam(free.Select(i => u[i]).ToArray());
            for (int k = 0; k < free.Count; ++k)
                u[free[k]] = fixedFree[k];
            if (free.Count > 0)
            {
                float mean = fixedFree.Average();
                for (int i = 0; i < u.Length; ++i)
                    if (pole[i])
                        u[i] = mean;
            }
            return corners.Select((p, i) =>
            {
                float r = p.Length();
                float v = r > 1e-9f ? 0.5f + MathF.Asin(Math.Clamp(p.Z / r, -1f, 1f)) / MathF.PI : 0.5f;
                return gizmo.Finish(new Vector2(u[i], v));
            }).ToArray();
        });
}

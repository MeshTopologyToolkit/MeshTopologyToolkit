using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Ray casting and rectangle picking of scene objects on the CPU.</summary>
public static class Picking
{
    /// <summary>The distance along the (normalized) world ray to the nearest surface point of the mesh, or null. Back faces count.</summary>
    public static float? Intersect(Vector3 origin, Vector3 direction, PolyMesh mesh, Matrix4x4 localToWorld)
    {
        if (!Matrix4x4.Invert(localToWorld, out var inverse))
            return null;
        // The direction is not renormalized, so the ray parameter is the same in local and world space.
        var o = Vector3.Transform(origin, inverse);
        var d = Vector3.TransformNormal(direction, inverse);
        var tri = PolyTriangulation.Of(mesh);
        float? best = null;
        for (int i = 0; i + 2 < tri.Indices.Length; i += 3)
        {
            var t = RayTriangle(o, d, tri.Positions[tri.Indices[i]], tri.Positions[tri.Indices[i + 1]], tri.Positions[tri.Indices[i + 2]]);
            if (t != null && (best == null || t < best))
                best = t;
        }
        return best;
    }

    /// <summary>Moeller-Trumbore, two sided. Returns the ray parameter or null.</summary>
    public static float? RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(direction, e2);
        float det = Vector3.Dot(e1, p);
        if (MathF.Abs(det) < 1e-12f)
            return null;
        float inv = 1f / det;
        var s = origin - a;
        float u = Vector3.Dot(s, p) * inv;
        if (u < 0f || u > 1f)
            return null;
        var q = Vector3.Cross(s, e1);
        float v = Vector3.Dot(direction, q) * inv;
        if (v < 0f || u + v > 1f)
            return null;
        float t = Vector3.Dot(e2, q) * inv;
        return t >= 0f ? t : null;
    }

    /// <summary>The id of the object nearest along the ray, or null.</summary>
    public static int? PickObject(IEnumerable<SceneObject> objects, Vector3 origin, Vector3 direction)
    {
        int? best = null;
        float bestDistance = float.MaxValue;
        foreach (var o in objects)
        {
            var t = Intersect(origin, direction, o.Mesh, o.LocalToWorld);
            if (t != null && t < bestDistance)
            {
                bestDistance = t.Value;
                best = o.Id;
            }
        }
        return best;
    }

    /// <summary>
    /// The objects inside a rectangle given in normalized device coordinates (x, y in -1..1). Window mode needs every vertex of the object inside;
    /// crossing mode needs any triangle to touch the rectangle.
    /// </summary>
    public static IReadOnlyList<int> PickRect(IEnumerable<SceneObject> objects, Matrix4x4 viewProjection, Vector2 min, Vector2 max, bool crossing)
    {
        var result = new List<int>();
        foreach (var o in objects)
        {
            var tri = PolyTriangulation.Of(o.Mesh);
            if (tri.Positions.Length == 0)
                continue;
            var matrix = o.LocalToWorld * viewProjection;
            var projected = new Vector3?[tri.Positions.Length];
            for (int i = 0; i < projected.Length; ++i)
            {
                var c = Vector4.Transform(new Vector4(tri.Positions[i], 1f), matrix);
                projected[i] = c.W > 1e-6f ? new Vector3(c.X / c.W, c.Y / c.W, c.Z / c.W) : null;
            }

            bool hit;
            if (!crossing)
            {
                hit = true;
                for (int i = 0; i < projected.Length && hit; ++i)
                {
                    // Vertices that no triangle uses do not count.
                    var p = projected[i];
                    if (p == null || p.Value.X < min.X || p.Value.X > max.X || p.Value.Y < min.Y || p.Value.Y > max.Y)
                        hit = Array.IndexOf(tri.Indices, i) < 0;
                }
            }
            else
            {
                hit = false;
                for (int i = 0; i + 2 < tri.Indices.Length && !hit; i += 3)
                {
                    var a = projected[tri.Indices[i]];
                    var b = projected[tri.Indices[i + 1]];
                    var c = projected[tri.Indices[i + 2]];
                    if (a == null || b == null || c == null)
                        continue;
                    float lowX = MathF.Min(a.Value.X, MathF.Min(b.Value.X, c.Value.X)), highX = MathF.Max(a.Value.X, MathF.Max(b.Value.X, c.Value.X));
                    float lowY = MathF.Min(a.Value.Y, MathF.Min(b.Value.Y, c.Value.Y)), highY = MathF.Max(a.Value.Y, MathF.Max(b.Value.Y, c.Value.Y));
                    hit = highX >= min.X && lowX <= max.X && highY >= min.Y && lowY <= max.Y;
                }
            }
            if (hit)
                result.Add(o.Id);
        }
        return result;
    }
}

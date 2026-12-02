using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Maths;

/// <summary>Double-sided Moller-Trumbore ray / triangle intersection.</summary>
public static class RayTriangle
{
    /// <summary>Returns the distance along the ray to the hit, or null if the ray misses (hits behind the origin are ignored).</summary>
    public static float? Intersect(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
    {
        const float eps = 1e-9f;
        var e1 = b - a;
        var e2 = c - a;
        var p = Vector3.Cross(direction, e2);
        float det = Vector3.Dot(e1, p);
        if (det > -eps && det < eps)
            return null;
        float invDet = 1f / det;
        var t = origin - a;
        float u = Vector3.Dot(t, p) * invDet;
        if (u < 0f || u > 1f)
            return null;
        var q = Vector3.Cross(t, e1);
        float v = Vector3.Dot(direction, q) * invDet;
        if (v < 0f || u + v > 1f)
            return null;
        float dist = Vector3.Dot(e2, q) * invDet;
        return dist >= 0f ? dist : null;
    }

    /// <summary>Nearest hit distance over a triangle soup (positions indexed by consecutive index triples), or null.</summary>
    public static float? NearestHit(Vector3 origin, Vector3 direction, IReadOnlyList<Vector3> positions, IReadOnlyList<int> triangleIndices)
    {
        float? best = null;
        for (int i = 0; i + 2 < triangleIndices.Count; i += 3)
        {
            var d = Intersect(origin, direction, positions[triangleIndices[i]], positions[triangleIndices[i + 1]], positions[triangleIndices[i + 2]]);
            if (d.HasValue && (!best.HasValue || d.Value < best.Value))
                best = d;
        }
        return best;
    }
}

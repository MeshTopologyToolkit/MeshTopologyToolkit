using System.Numerics;
using MeshTopologyToolkit.Csg;

namespace MeshTopologyToolkit.Destruction;

/// <summary>Point-in-solid test for a closed triangle mesh, by counting the crossings of a ray.</summary>
internal sealed class SolidQuery
{
    // A direction that is unlikely to run along an edge or through a vertex of a regular mesh.
    private static readonly Vector3d RayDirection = Normalize(new Vector3d(1.0, 0.01371, 0.00913));

    private readonly Vector3d[] _a;
    private readonly Vector3d[] _e1;
    private readonly Vector3d[] _e2;

    public SolidQuery(IReadOnlyList<CsgPolygon> triangles)
    {
        _a = new Vector3d[triangles.Count];
        _e1 = new Vector3d[triangles.Count];
        _e2 = new Vector3d[triangles.Count];
        for (int i = 0; i < triangles.Count; ++i)
        {
            var v = triangles[i].Vertices;
            _a[i] = v[0].Position;
            _e1[i] = v[1].Position - v[0].Position;
            _e2[i] = v[2].Position - v[0].Position;
        }
    }

    public bool Contains(Vector3d point)
    {
        var d = RayDirection;
        int hits = 0;
        for (int i = 0; i < _a.Length; ++i)
        {
            // Moeller-Trumbore ray / triangle intersection.
            var p = Vector3d.Cross(d, _e2[i]);
            var det = Vector3d.Dot(_e1[i], p);
            // Parallel to the triangle. The limit is relative to the size of the triangle, so it doesn't depend on the scale of the mesh.
            if (Math.Abs(det) <= 1e-12 * Math.Sqrt(_e1[i].LengthSquared() * _e2[i].LengthSquared()))
                continue;
            var inv = 1.0 / det;
            var t0 = point - _a[i];
            var u = Vector3d.Dot(t0, p) * inv;
            if (u < 0 || u > 1)
                continue;
            var q = Vector3d.Cross(t0, _e1[i]);
            var v = Vector3d.Dot(d, q) * inv;
            if (v < 0 || u + v > 1)
                continue;
            var t = Vector3d.Dot(_e2[i], q) * inv;
            if (t > 0)
                ++hits;
        }
        return (hits & 1) == 1;
    }

    private static Vector3d Normalize(Vector3d v) => v * (1.0 / Math.Sqrt(v.LengthSquared()));
}

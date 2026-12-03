using System.Numerics;

namespace MeshTopologyToolkit.Lwo;

/// <summary>The triangles of one surface of a LightWave object, as indexed vertices that are not shared with other surfaces.</summary>
public sealed class LwoSurfaceMesh
{
    public LwoSurfaceMesh(string name, LwoSurface? surface)
    {
        Name = name;
        Surface = surface;
    }

    /// <summary>The surface name; empty for polygons that have no surface.</summary>
    public string Name { get; }

    /// <summary>The surface properties, null when the file does not define the surface.</summary>
    public LwoSurface? Surface { get; }

    public List<Vector3> Positions { get; } = new List<Vector3>();

    public List<Vector3> Normals { get; } = new List<Vector3>();

    /// <summary>UVs as stored in the file: V points up.</summary>
    public List<Vector2> TexCoords { get; } = new List<Vector2>();

    public List<int> Indices { get; } = new List<int>();

    public bool HasGeometry => Indices.Count >= 3 && Positions.Count > 0;
}

/// <summary>
/// Turns the polygons of a <see cref="LwoObject"/> into triangles grouped by surface: polygons are fanned, corners get their UV and a normal that
/// is smoothed over neighbouring polygons within the surface's smoothing angle. Everything stays in the left-handed, Y-up space of the file and
/// triangles keep the vertex order of their polygon, so the outward normal is the sum of cross products of consecutive points
/// (<c>sum(cross(a, b))</c>), i.e. the triangles run clockwise seen from outside.
/// </summary>
public static class LwoMeshBuilder
{
    public static List<LwoSurfaceMesh> Build(LwoObject obj)
    {
        var result = new List<LwoSurfaceMesh>();
        for (int tag = -1; tag < obj.Tags.Count; ++tag)
        {
            var polygons = new List<int>();
            for (int i = 0; i < obj.Polygons.Count; ++i)
            {
                var polygon = obj.Polygons[i];
                if (polygon.SurfaceTag == tag && polygon.Points.Length >= 3) polygons.Add(i);
            }
            if (polygons.Count == 0) continue;

            var surface = obj.GetSurface(tag);
            var mesh = new LwoSurfaceMesh(tag < 0 ? "" : obj.Tags[tag], surface);
            Build(mesh, obj, polygons, surface?.SmoothingAngle ?? 0f);
            if (mesh.HasGeometry) result.Add(mesh);
        }
        return result;
    }

    private static void Build(LwoSurfaceMesh mesh, LwoObject obj, List<int> polygons, float smoothAngle)
    {
        var points = obj.Points;
        var faceNormals = new Dictionary<int, Vector3>();
        var pointFaces = new Dictionary<int, List<int>>();
        foreach (var pi in polygons)
        {
            var poly = obj.Polygons[pi];
            var n = Vector3.Zero;
            for (int i = 0; i < poly.Points.Length; ++i)
            {
                var a = Point(points, poly.Points[i]);
                var b = Point(points, poly.Points[(i + 1) % poly.Points.Length]);
                n += Vector3.Cross(a, b);
            }
            var l = n.Length();
            faceNormals[pi] = l > 1e-9f ? n / l : Vector3.UnitY;
            foreach (var p in poly.Points)
            {
                if (!pointFaces.TryGetValue(p, out var list)) pointFaces[p] = list = new List<int>();
                list.Add(pi);
            }
        }

        var cos = MathF.Cos(smoothAngle);
        var lookup = new Dictionary<(int point, Vector2 uv, Vector3 normal), int>();
        foreach (var pi in polygons)
        {
            var poly = obj.Polygons[pi];
            var corner = new int[poly.Points.Length];
            for (int i = 0; i < poly.Points.Length; ++i)
            {
                var point = poly.Points[i];
                obj.TryGetUv(pi, point, out var uv);
                var normal = faceNormals[pi];
                if (smoothAngle > 0f)
                {
                    var sum = Vector3.Zero;
                    foreach (var other in pointFaces[point])
                    {
                        if (Vector3.Dot(faceNormals[other], faceNormals[pi]) >= cos) sum += faceNormals[other];
                    }
                    if (sum.LengthSquared() > 1e-12f) normal = Vector3.Normalize(sum);
                }
                var key = (point, uv, normal);
                if (!lookup.TryGetValue(key, out var index))
                {
                    index = mesh.Positions.Count;
                    lookup[key] = index;
                    mesh.Positions.Add(Point(points, point));
                    mesh.Normals.Add(normal);
                    mesh.TexCoords.Add(uv);
                }
                corner[i] = index;
            }
            for (int i = 1; i + 1 < corner.Length; ++i)
            {
                mesh.Indices.Add(corner[0]);
                mesh.Indices.Add(corner[i]);
                mesh.Indices.Add(corner[i + 1]);
            }
        }
    }

    private static Vector3 Point(List<Vector3> points, int index) => index >= 0 && index < points.Count ? points[index] : Vector3.Zero;
}

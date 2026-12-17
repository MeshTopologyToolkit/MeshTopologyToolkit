using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The camera of a viewport, as picking needs it. Pixels have their origin at the top left.</summary>
public readonly record struct PickView(Matrix4x4 ViewProjection, Vector3 CameraPosition, Vector3 CameraForward, bool Orthographic, float Width, float Height);

/// <summary>Picking of vertices, edges and polygons of one mesh on the CPU, by projecting them to the screen.</summary>
public static class SubPicking
{
    public const float VertexRadius = 10f;
    public const float EdgeRadius = 8f;

    // ---- projection and facing ----

    /// <summary>The pixel position of a local point, and its clip w (the depth), or null behind the camera.</summary>
    private static (Vector2 Pixel, float Depth)? Project(Vector3 local, in Matrix4x4 localToClip, in PickView view)
    {
        var c = Vector4.Transform(new Vector4(local, 1f), localToClip);
        if (c.W <= 1e-6f)
            return null;
        float x = c.X / c.W, y = c.Y / c.W;
        return (new Vector2((x * 0.5f + 0.5f) * view.Width, (0.5f - y * 0.5f) * view.Height), c.W);
    }

    private sealed class Projected
    {
        public required (Vector2 Pixel, float Depth)?[] Vertices { get; init; }
        public required bool[] BackFace { get; init; }
        public required bool[] BackVertex { get; init; }
    }

    private static Projected Prepare(PolyMesh mesh, Matrix4x4 localToWorld, in PickView view)
    {
        var localToClip = localToWorld * view.ViewProjection;
        var vertices = new (Vector2, float)?[mesh.Positions.Count];
        for (int i = 0; i < vertices.Length; ++i)
            vertices[i] = Project(mesh.Positions[i], localToClip, view);

        // The side of a plane a point is on does not change under an affine map, so the facing test runs in local space.
        var back = new bool[mesh.Faces.Count];
        if (Matrix4x4.Invert(localToWorld, out var inverse))
        {
            var cameraLocal = Vector3.Transform(view.CameraPosition, inverse);
            var forwardLocal = Vector3.TransformNormal(view.CameraForward, inverse);
            var topology = mesh.Topology;
            for (int f = 0; f < back.Length; ++f)
            {
                var toSurface = view.Orthographic ? forwardLocal : mesh.Positions[mesh.Faces[f].Vertices[0]] - cameraLocal;
                back[f] = Vector3.Dot(topology.FaceNormalVector(f), toSurface) > 0f;
            }
        }
        var backVertex = new bool[mesh.Positions.Count];
        for (int v = 0; v < backVertex.Length; ++v)
        {
            var faces = mesh.Topology.FacesOfVertex(v);
            backVertex[v] = faces.Count > 0 && faces.All(f => back[f]);
        }
        return new Projected { Vertices = vertices, BackFace = back, BackVertex = backVertex };
    }

    private static bool BackEdge(PolyMesh mesh, Projected p, EdgeKey e) => mesh.Topology.FacesOfEdge(e).All(f => p.BackFace[f]);

    // ---- single picks ----

    /// <summary>The vertex nearest to a pixel within <see cref="VertexRadius"/>, or null.</summary>
    public static int? PickVertex(PolyMesh mesh, Matrix4x4 localToWorld, in PickView view, Vector2 pixel, bool ignoreBackfacing, float radius = VertexRadius)
    {
        var p = Prepare(mesh, localToWorld, view);
        int? best = null;
        float bestScore = float.MaxValue;
        for (int v = 0; v < p.Vertices.Length; ++v)
        {
            if (p.Vertices[v] is not { } projected || mesh.Topology.FacesOfVertex(v).Count == 0 || !mesh.IsVertexVisible(v) || (ignoreBackfacing && p.BackVertex[v]))
                continue;
            float d = Vector2.Distance(projected.Pixel, pixel);
            if (d > radius)
                continue;
            float score = d + 0.001f * projected.Depth;
            if (score < bestScore)
            {
                bestScore = score;
                best = v;
            }
        }
        return best;
    }

    /// <summary>The edge nearest to a pixel within <see cref="EdgeRadius"/>, or null. With <paramref name="boundaryOnly"/> only boundary edges count.</summary>
    public static EdgeKey? PickEdge(PolyMesh mesh, Matrix4x4 localToWorld, in PickView view, Vector2 pixel, bool ignoreBackfacing, bool boundaryOnly = false, float radius = EdgeRadius)
    {
        var p = Prepare(mesh, localToWorld, view);
        EdgeKey? best = null;
        float bestScore = float.MaxValue;
        foreach (var e in boundaryOnly ? mesh.Topology.BoundaryEdges : mesh.Topology.Edges)
        {
            if (p.Vertices[e.A] is not { } a || p.Vertices[e.B] is not { } b || !mesh.IsEdgeVisible(e) || (ignoreBackfacing && BackEdge(mesh, p, e)))
                continue;
            float d = DistanceToSegment(pixel, a.Pixel, b.Pixel);
            if (d > radius)
                continue;
            float score = d + 0.001f * (a.Depth + b.Depth) * 0.5f;
            if (score < bestScore)
            {
                bestScore = score;
                best = e;
            }
        }
        return best;
    }

    /// <summary>The polygon hit first by a world ray, or null. With <paramref name="ignoreBackfacing"/> polygons seen from behind are skipped.</summary>
    public static int? PickFace(PolyMesh mesh, Matrix4x4 localToWorld, Vector3 rayOrigin, Vector3 rayDirection, bool ignoreBackfacing)
    {
        if (!Matrix4x4.Invert(localToWorld, out var inverse))
            return null;
        var o = Vector3.Transform(rayOrigin, inverse);
        var d = Vector3.TransformNormal(rayDirection, inverse);
        var tri = PolyTriangulation.Of(mesh);
        var topology = mesh.Topology;
        int? best = null;
        float bestT = float.MaxValue;
        for (int t = 0; t < tri.TriangleCount; ++t)
        {
            int face = tri.FaceOfTriangle[t];
            if (ignoreBackfacing && Vector3.Dot(topology.FaceNormalVector(face), d) > 0f)
                continue;
            var hit = Picking.RayTriangle(o, d, tri.Positions[tri.Indices[t * 3]], tri.Positions[tri.Indices[t * 3 + 1]], tri.Positions[tri.Indices[t * 3 + 2]]);
            if (hit != null && hit < bestT)
            {
                bestT = hit.Value;
                best = face;
            }
        }
        return best;
    }

    // ---- rectangle ----

    /// <summary>
    /// What a pixel rectangle selects at a level, as a selection holding only that kind. Window mode needs a part completely inside,
    /// crossing mode takes everything touched. Border takes boundary edges only; Element takes whole elements.
    /// </summary>
    public static SubSelection PickRect(SubLevel level, PolyMesh mesh, Matrix4x4 localToWorld, in PickView view, Vector2 min, Vector2 max, bool crossing, bool ignoreBackfacing)
    {
        var p = Prepare(mesh, localToWorld, view);
        bool Inside(Vector2 q) => q.X >= min.X && q.X <= max.X && q.Y >= min.Y && q.Y <= max.Y;
        var topology = mesh.Topology;

        switch (level.KindOf())
        {
            case SubKind.Vertices:
            {
                var result = new List<int>();
                for (int v = 0; v < p.Vertices.Length; ++v)
                    if (p.Vertices[v] is { } pv && topology.FacesOfVertex(v).Count > 0 && mesh.IsVertexVisible(v) && !(ignoreBackfacing && p.BackVertex[v]) && Inside(pv.Pixel))
                        result.Add(v);
                return SubSelection.Empty.WithVertices(result);
            }
            case SubKind.Edges:
            {
                var result = new List<EdgeKey>();
                foreach (var e in level == SubLevel.Border ? topology.BoundaryEdges : topology.Edges)
                {
                    if (!mesh.IsEdgeVisible(e) || (ignoreBackfacing && BackEdge(mesh, p, e)))
                        continue;
                    var a = p.Vertices[e.A];
                    var b = p.Vertices[e.B];
                    bool hit = crossing
                        ? (a != null && Inside(a.Value.Pixel)) || (b != null && Inside(b.Value.Pixel)) || (a != null && b != null && SegmentTouchesRect(a.Value.Pixel, b.Value.Pixel, min, max))
                        : a != null && b != null && Inside(a.Value.Pixel) && Inside(b.Value.Pixel);
                    if (hit)
                        result.Add(e);
                }
                return SubSelection.Empty.WithEdges(result);
            }
            case SubKind.Faces:
            {
                var result = new List<int>();
                for (int f = 0; f < mesh.Faces.Count; ++f)
                {
                    if (mesh.Faces[f].Hidden || (ignoreBackfacing && p.BackFace[f]))
                        continue;
                    var corners = mesh.Faces[f].Vertices.Select(v => p.Vertices[v]).ToList();
                    bool hit;
                    if (!crossing)
                    {
                        hit = corners.All(c => c != null && Inside(c.Value.Pixel));
                    }
                    else
                    {
                        hit = corners.Any(c => c != null && Inside(c.Value.Pixel));
                        for (int i = 0; i < corners.Count && !hit; ++i)
                        {
                            var a = corners[i];
                            var b = corners[(i + 1) % corners.Count];
                            hit = a != null && b != null && SegmentTouchesRect(a.Value.Pixel, b.Value.Pixel, min, max);
                        }
                        if (!hit && corners.All(c => c != null))
                            hit = PointInPolygon((min + max) * 0.5f, corners.Select(c => c!.Value.Pixel).ToList());
                    }
                    if (hit)
                        result.Add(f);
                }
                return SubSelection.Empty.WithFaces(level == SubLevel.Element ? SubSelectionOps.ExpandToElements(result, mesh) : result);
            }
            default:
                return SubSelection.Empty;
        }
    }

    // ---- 2D helpers ----

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float length2 = ab.LengthSquared();
        if (length2 < 1e-12f)
            return Vector2.Distance(p, a);
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / length2, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    /// <summary>Liang-Barsky: whether a segment passes through a rectangle.</summary>
    private static bool SegmentTouchesRect(Vector2 a, Vector2 b, Vector2 min, Vector2 max)
    {
        float t0 = 0f, t1 = 1f;
        var d = b - a;
        float[] p = { -d.X, d.X, -d.Y, d.Y };
        float[] q = { a.X - min.X, max.X - a.X, a.Y - min.Y, max.Y - a.Y };
        for (int i = 0; i < 4; ++i)
        {
            if (MathF.Abs(p[i]) < 1e-12f)
            {
                if (q[i] < 0f)
                    return false;
                continue;
            }
            float r = q[i] / p[i];
            if (p[i] < 0f)
                t0 = MathF.Max(t0, r);
            else
                t1 = MathF.Min(t1, r);
            if (t0 > t1)
                return false;
        }
        return true;
    }

    private static bool PointInPolygon(Vector2 point, IReadOnlyList<Vector2> polygon)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > point.Y) != (b.Y > point.Y) && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }
}

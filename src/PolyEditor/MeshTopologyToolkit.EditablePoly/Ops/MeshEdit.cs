using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The outcome of an edit operation: the new mesh and the selection to show afterwards, or a message when it could not be done.</summary>
public sealed record OpResult(PolyMesh Mesh, SubSelection Selection, string? Message = null)
{
    public bool Success => Message == null;

    /// <summary>The mesh and selection are returned unchanged.</summary>
    public static OpResult Fail(PolyMesh mesh, SubSelection selection, string message) => new(mesh, selection, message);
}

/// <summary>A mesh with unused vertices and degenerate polygons removed, and how the old indices map to the new ones (-1 when removed).</summary>
internal sealed class Compaction
{
    public required PolyMesh Mesh { get; init; }
    public required int[] VertexMap { get; init; }
    public required int[] FaceMap { get; init; }

    public int Vertex(int old) => old >= 0 && old < VertexMap.Length ? VertexMap[old] : -1;

    public int Face(int old) => old >= 0 && old < FaceMap.Length ? FaceMap[old] : -1;

    public IEnumerable<int> Vertices(IEnumerable<int> old) => old.Select(Vertex).Where(v => v >= 0).Distinct();

    public IEnumerable<int> Faces(IEnumerable<int> old) => old.Select(Face).Where(f => f >= 0).Distinct();

    public IEnumerable<EdgeKey> Edges(IEnumerable<EdgeKey> old) =>
        old.Select(e => (a: Vertex(e.A), b: Vertex(e.B))).Where(p => p.a >= 0 && p.b >= 0 && p.a != p.b).Select(p => new EdgeKey(p.a, p.b)).Distinct();
}

internal static class MeshEdit
{
    /// <summary>
    /// Cleans up a mesh under construction: repeated corners are merged, polygons left with fewer than three distinct corners are dropped,
    /// and vertices no polygon uses are removed.
    /// </summary>
    public static Compaction Compact(IReadOnlyList<Vector3> positions, IReadOnlyList<PolyFace> faces)
    {
        var kept = new List<PolyFace>();
        var faceMap = new int[faces.Count];
        var used = new bool[positions.Count];
        for (int f = 0; f < faces.Count; ++f)
        {
            var face = faces[f];
            var vs = new List<int>(face.Count);
            var uvs = new List<Vector2>(face.Count);
            for (int i = 0; i < face.Count; ++i)
            {
                if (vs.Count > 0 && vs[^1] == face.Vertices[i])
                    continue;
                vs.Add(face.Vertices[i]);
                uvs.Add(face.Uv[i]);
            }
            while (vs.Count > 1 && vs[0] == vs[^1])
            {
                vs.RemoveAt(vs.Count - 1);
                uvs.RemoveAt(uvs.Count - 1);
            }
            if (vs.Count < 3 || vs.Distinct().Count() != vs.Count || vs.Any(v => v < 0 || v >= positions.Count))
            {
                faceMap[f] = -1;
                continue;
            }
            faceMap[f] = kept.Count;
            kept.Add(face.WithVertices(vs, uvs));
            foreach (var v in vs)
                used[v] = true;
        }

        var vertexMap = new int[positions.Count];
        var newPositions = new List<Vector3>();
        for (int v = 0; v < positions.Count; ++v)
        {
            if (used[v])
            {
                vertexMap[v] = newPositions.Count;
                newPositions.Add(positions[v]);
            }
            else
            {
                vertexMap[v] = -1;
            }
        }
        var finalFaces = kept.Select(face => face.WithVertices(face.Vertices.Select(v => vertexMap[v]).ToList(), face.Uv)).ToList();
        return new Compaction { Mesh = new PolyMesh(newPositions, finalFaces), VertexMap = vertexMap, FaceMap = faceMap };
    }

    public static SubSelection Map(SubSelection s, Compaction c) => new(c.Vertices(s.Vertices), c.Edges(s.Edges), c.Faces(s.Faces));

    /// <summary>The Newell vector of a polygon (direction = normal, length = twice the area).</summary>
    public static Vector3 Newell(IReadOnlyList<Vector3> positions, IReadOnlyList<int> corners)
    {
        var n = Vector3.Zero;
        for (int i = 0; i < corners.Count; ++i)
        {
            var a = positions[corners[i]];
            var b = positions[corners[(i + 1) % corners.Count]];
            n.X += (a.Y - b.Y) * (a.Z + b.Z);
            n.Y += (a.Z - b.Z) * (a.X + b.X);
            n.Z += (a.X - b.X) * (a.Y + b.Y);
        }
        return n;
    }

    public static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
    {
        float l = v.Length();
        return l > 1e-12f ? v / l : fallback;
    }

    /// <summary>One step of the cyclic order of polygons around a vertex: the polygon, and the neighbour its next edge leads to.</summary>
    internal readonly record struct FanStep(int Face, int Next, int Prev);

    /// <summary>
    /// The polygons around an interior vertex in order. Polygon i has the edge to <c>Next</c> after the vertex and the edge to <c>Prev</c> before
    /// it, and <c>Prev</c> of step i is <c>Next</c> of step i+1. Returns null for a vertex on a boundary or where more than two polygons share an edge.
    /// </summary>
    public static List<FanStep>? VertexFan(PolyMesh mesh, int vertex)
    {
        var topology = mesh.Topology;
        var around = topology.FacesOfVertex(vertex);
        if (around.Count < 3)
            return null;
        var steps = new List<FanStep>();
        int face = around[0];
        for (int guard = 0; guard <= around.Count; ++guard)
        {
            var vs = mesh.Faces[face].Vertices;
            int n = vs.Count;
            int index = -1;
            for (int i = 0; i < n; ++i)
                if (vs[i] == vertex)
                    index = i;
            if (index < 0)
                return null;
            int next = vs[(index + 1) % n];
            int prev = vs[(index + n - 1) % n];
            steps.Add(new FanStep(face, next, prev));

            var across = topology.FacesOfEdge(new EdgeKey(vertex, prev));
            if (across.Count != 2)
                return null;
            int other = across[0] == face ? across[1] : across[0];
            if (other == around[0])
                return steps.Count == around.Count && steps.Select(s => s.Face).Distinct().Count() == steps.Count ? steps : null;
            face = other;
        }
        return null;
    }

    /// <summary>
    /// The polygons around a vertex on an open border, in the same order as <see cref="VertexFan"/> (the first polygon's Next edge and the last
    /// polygon's Prev edge are border edges). Null when the vertex is not on exactly one open fan.
    /// </summary>
    public static List<FanStep>? OpenFan(PolyMesh mesh, int vertex)
    {
        var topology = mesh.Topology;
        var around = topology.FacesOfVertex(vertex);
        var steps = new Dictionary<int, FanStep>();
        foreach (var f in around)
        {
            var vs = mesh.Faces[f].Vertices;
            int n = vs.Count;
            int index = -1;
            for (int i = 0; i < n; ++i)
                if (vs[i] == vertex)
                    index = i;
            steps[f] = new FanStep(f, vs[(index + 1) % n], vs[(index + n - 1) % n]);
        }
        var starts = around.Where(f => topology.FacesOfEdge(new EdgeKey(vertex, steps[f].Next)).Count == 1).ToList();
        if (starts.Count != 1)
            return null;
        var result = new List<FanStep>();
        int face = starts[0];
        for (int guard = 0; guard <= around.Count; ++guard)
        {
            var step = steps[face];
            result.Add(step);
            var across = topology.FacesOfEdge(new EdgeKey(vertex, step.Prev));
            if (across.Count == 1)
                return result.Count == around.Count ? result : null;
            if (across.Count != 2)
                return null;
            face = across[0] == face ? across[1] : across[0];
        }
        return null;
    }
}

/// <summary>Texture coordinates for polygons that change shape.</summary>
public static class FaceUv
{
    /// <summary>
    /// A function from a point (of the polygon's plane) to its texture coordinate, continuing the polygon's own UV mapping. Falls back to
    /// the first corner's UV for a degenerate polygon.
    /// </summary>
    public static Func<Vector3, Vector2> Affine(IReadOnlyList<Vector3> positions, PolyFace face)
    {
        var p0 = positions[face.Vertices[0]];
        var uv0 = face.Uv[0];
        var e1 = positions[face.Vertices[1]] - p0;
        int best = -1;
        float bestArea = 1e-12f;
        for (int k = 2; k < face.Count; ++k)
        {
            float area = Vector3.Cross(e1, positions[face.Vertices[k]] - p0).LengthSquared();
            if (area > bestArea)
            {
                bestArea = area;
                best = k;
            }
        }
        if (best < 0)
            return _ => uv0;
        var e2 = positions[face.Vertices[best]] - p0;
        var n = Vector3.Cross(e1, e2);
        var r1 = Vector3.Cross(e2, n) / Vector3.Dot(e1, Vector3.Cross(e2, n));
        var r2 = Vector3.Cross(n, e1) / Vector3.Dot(e2, Vector3.Cross(n, e1));
        var du = face.Uv[1] - uv0;
        var dv = face.Uv[best] - uv0;
        return p =>
        {
            var d = p - p0;
            float a = Vector3.Dot(d, r1);
            float b = Vector3.Dot(d, r2);
            return uv0 + du * a + dv * b;
        };
    }

    /// <summary>Planar UVs for a new polygon, one UV unit per unit of length, aligned with its first edge.</summary>
    public static Vector2[] Planar(IReadOnlyList<Vector3> corners)
    {
        var uv = new Vector2[corners.Count];
        if (corners.Count < 3)
            return uv;
        var normal = Vector3.Zero;
        for (int i = 0; i < corners.Count; ++i)
        {
            var a = corners[i];
            var b = corners[(i + 1) % corners.Count];
            normal.X += (a.Y - b.Y) * (a.Z + b.Z);
            normal.Y += (a.Z - b.Z) * (a.X + b.X);
            normal.Z += (a.X - b.X) * (a.Y + b.Y);
        }
        normal = MeshEdit.SafeNormalize(normal, Vector3.UnitY);
        var u = corners[1] - corners[0];
        u -= normal * Vector3.Dot(u, normal);
        u = MeshEdit.SafeNormalize(u, Math.Abs(normal.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, normal)) : Vector3.UnitX);
        var v = Vector3.Cross(normal, u);
        for (int i = 0; i < corners.Count; ++i)
        {
            var d = corners[i] - corners[0];
            uv[i] = new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, v));
        }
        return uv;
    }
}

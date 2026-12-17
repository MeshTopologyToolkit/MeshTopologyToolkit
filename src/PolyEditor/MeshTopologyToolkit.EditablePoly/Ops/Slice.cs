using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Slicing the mesh with a plane: every edge the plane crosses gets a vertex and the polygons are split along the plane.</summary>
public static class SliceOps
{
    private const float Epsilon = 1e-5f;

    /// <summary>
    /// Cuts the polygons in <paramref name="only"/> (all when null) with the plane <c>dot(normal, p) = distance</c> (local space).
    /// The selection afterwards is the new edges along the cut.
    /// </summary>
    public static OpResult Slice(PolyMesh mesh, Vector3 normal, float distance, IReadOnlySet<int>? only = null)
    {
        float length = normal.Length();
        if (!(length > 1e-9f))
            return OpResult.Fail(mesh, SubSelection.Empty, "The slice plane is not valid.");
        normal /= length;
        distance /= length;

        var side = new float[mesh.Positions.Count];
        for (int v = 0; v < side.Length; ++v)
        {
            float s = Vector3.Dot(normal, mesh.Positions[v]) - distance;
            side[v] = MathF.Abs(s) <= Epsilon ? 0f : s;
        }

        var positions = mesh.Positions.ToList();
        var crossing = new Dictionary<EdgeKey, int>();
        bool Crosses(int a, int b) => side[a] * side[b] < 0f;

        int CrossingVertex(int a, int b)
        {
            var key = new EdgeKey(a, b);
            if (crossing.TryGetValue(key, out var existing))
                return existing;
            int lo = key.A, hi = key.B;
            float t = side[lo] / (side[lo] - side[hi]);
            positions.Add(mesh.Positions[lo] + (mesh.Positions[hi] - mesh.Positions[lo]) * t);
            return crossing[key] = positions.Count - 1;
        }

        // Crossing vertices of the polygons that are cut first, so the others can follow them.
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (only != null && !only.Contains(f))
                continue;
            var vs = mesh.Faces[f].Vertices;
            for (int i = 0; i < vs.Count; ++i)
                if (Crosses(vs[i], vs[(i + 1) % vs.Count]))
                    CrossingVertex(vs[i], vs[(i + 1) % vs.Count]);
        }
        if (crossing.Count == 0 && !mesh.Faces.Any((face) => face.Vertices.Count(v => side[v] == 0f) >= 2))
            return OpResult.Fail(mesh, SubSelection.Empty, "The slice plane does not cross the mesh.");

        var faces = new List<PolyFace>();
        var chords = new List<EdgeKey>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            int n = face.Count;
            var corners = new List<int>();
            var uvOf = new Dictionary<int, Vector2>();
            var affine = FaceUv.Affine(mesh.Positions, face);
            for (int i = 0; i < n; ++i)
            {
                int a = face.Vertices[i], b = face.Vertices[(i + 1) % n];
                corners.Add(a);
                uvOf[a] = face.Uv[i];
                if (crossing.TryGetValue(new EdgeKey(a, b), out var mid) && Crosses(a, b))
                    corners.Add(mid);
            }

            var pieces = only == null || only.Contains(f) ? SplitPolygon(corners, positions, side) : new List<List<int>> { corners };
            if (pieces.Count == 1)
            {
                faces.Add(face.WithVertices(corners, corners.Select(c => uvOf.TryGetValue(c, out var uv) ? uv : affine(positions[c])).ToList()));
                continue;
            }
            foreach (var piece in pieces)
                faces.Add(face.WithVertices(piece, piece.Select(c => uvOf.TryGetValue(c, out var uv) ? uv : affine(positions[c])).ToList()));
            AddChords(pieces, chords);
        }
        if (chords.Count == 0 && crossing.Count == 0)
            return OpResult.Fail(mesh, SubSelection.Empty, "The slice plane does not cross the mesh.");
        var compaction = MeshEdit.Compact(positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithEdges(compaction.Edges(chords)));
    }

    private static bool IsNode(int vertex, IReadOnlyList<float> side, int originalCount) => vertex >= originalCount || side[vertex] == 0f;

    private static List<List<int>> SplitPolygon(List<int> loop, List<Vector3> positions, float[] side)
    {
        var result = new List<List<int>>();
        var stack = new Stack<List<int>>();
        stack.Push(loop);
        int original = side.Length;
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            if (!TrySplit(current, side, original, out var first, out var second))
            {
                result.Add(current);
                continue;
            }
            stack.Push(second);
            stack.Push(first);
        }
        // Keep the order of the pieces along the original loop for stable results.
        result.Sort((x, y) => loop.IndexOf(x[0]).CompareTo(loop.IndexOf(y[0])));
        return result;
    }

    private static float SideOf(int vertex, float[] side, int original) => vertex >= original ? 0f : side[vertex];

    private static bool TrySplit(List<int> loop, float[] side, int original, out List<int> first, out List<int> second)
    {
        int n = loop.Count;
        first = second = loop;
        if (n < 4)
            return false;
        for (int i = 0; i < n; ++i)
        {
            if (SideOf(loop[i], side, original) != 0f)
                continue;
            for (int j = i + 2; j < n; ++j)
            {
                if ((i == 0 && j == n - 1) || SideOf(loop[j], side, original) != 0f)
                    continue;
                var a = loop.GetRange(i, j - i + 1);
                var b = loop.GetRange(j, n - j).Concat(loop.GetRange(0, i + 1)).ToList();
                float sa = a.Select(v => SideOf(v, side, original)).FirstOrDefault(s => s != 0f);
                float sb = b.Select(v => SideOf(v, side, original)).FirstOrDefault(s => s != 0f);
                if (sa == 0f || sb == 0f || sa * sb > 0f)
                    continue;
                if (a.Any(v => SideOf(v, side, original) * sa < 0f) || b.Any(v => SideOf(v, side, original) * sb < 0f))
                    continue;
                first = a;
                second = b;
                return true;
            }
        }
        return false;
    }

    private static void AddChords(List<List<int>> pieces, List<EdgeKey> chords)
    {
        // A chord is an edge used by two pieces of the same polygon.
        var seen = new Dictionary<EdgeKey, int>();
        foreach (var piece in pieces)
            for (int i = 0; i < piece.Count; ++i)
            {
                var key = new EdgeKey(piece[i], piece[(i + 1) % piece.Count]);
                seen[key] = seen.GetValueOrDefault(key) + 1;
            }
        chords.AddRange(seen.Where(kv => kv.Value == 2).Select(kv => kv.Key));
    }

    /// <summary>A slice plane from an axis (0 X, 1 Y, 2 Z), an offset from <paramref name="center"/> and two rotations in degrees.</summary>
    public static (Vector3 Normal, float Distance) PlaneFromParameters(int axis, Vector3 center, float offset, float rotate1, float rotate2)
    {
        var basis = new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ };
        var normal = basis[Math.Clamp(axis, 0, 2)];
        var q = Quaternion.CreateFromAxisAngle(basis[(axis + 1) % 3], rotate1 * MathF.PI / 180f) * Quaternion.CreateFromAxisAngle(basis[(axis + 2) % 3], rotate2 * MathF.PI / 180f);
        normal = Vector3.Transform(normal, q);
        return (normal, Vector3.Dot(normal, center) + offset);
    }

    /// <summary>The centre the slice plane's offset is measured from: the middle of the selected parts, or of the mesh.</summary>
    public static Vector3 SliceCenter(PolyMesh mesh, SubLevel level, SubSelection selection)
    {
        var vertices = SubSelectionOps.VerticesOf(level, selection, mesh);
        if (vertices.Count == 0)
            return mesh.Bounds.Center();
        var box = new BoundingBox3(vertices.Select(v => mesh.Positions[v]));
        return box.Center();
    }
}

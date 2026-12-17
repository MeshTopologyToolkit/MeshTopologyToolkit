using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Bridge: new polygons that join two border loops, two polygons (or groups) or two border edges.</summary>
public static class BridgeOps
{
    private const string NeedTwo = "Bridge needs two border loops, two border edges, or two polygons (groups) whose outlines have the same number of vertices.";

    /// <summary>Chains directed edges into closed loops, or returns null when a vertex has more than one way on.</summary>
    private static List<List<int>>? Loops(List<(int From, int To)> edges)
    {
        var next = new Dictionary<int, int>();
        foreach (var (from, to) in edges)
            if (!next.TryAdd(from, to))
                return null;
        var loops = new List<List<int>>();
        var seen = new HashSet<int>();
        foreach (var (start, _) in edges)
        {
            if (seen.Contains(start))
                continue;
            var loop = new List<int>();
            int v = start;
            while (seen.Add(v))
            {
                loop.Add(v);
                if (!next.TryGetValue(v, out v))
                    return null;
            }
            if (v != start)
                return null;
            loops.Add(loop);
        }
        return loops;
    }

    private static List<(int From, int To)> DirectedBorder(PolyMesh mesh, IEnumerable<EdgeKey> selected)
    {
        var set = selected.ToHashSet();
        var result = new List<(int, int)>();
        foreach (var f in mesh.Faces)
            for (int i = 0; i < f.Count; ++i)
            {
                int a = f.Vertices[i], b = f.Vertices[(i + 1) % f.Count];
                var key = new EdgeKey(a, b);
                if (set.Contains(key) && mesh.Topology.FacesOfEdge(key).Count == 1)
                    result.Add((a, b));
            }
        return result;
    }

    public static OpResult Bridge(PolyMesh mesh, SubLevel level, SubSelection selection, int segments, int twist)
    {
        segments = Math.Clamp(segments, 1, 32);
        var removed = new HashSet<int>();
        List<List<int>> loops;
        bool closed = true;
        int material = 1;
        if (level == SubLevel.Polygon || level == SubLevel.Element)
        {
            var set = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
            if (set.Count < 2)
                return OpResult.Fail(mesh, selection, NeedTwo);
            var outline = new List<(int From, int To)>();
            foreach (var f in set)
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                {
                    int a = vs[i], b = vs[(i + 1) % vs.Count];
                    if (mesh.Topology.FacesOfEdge(new EdgeKey(a, b)).Count(set.Contains) == 1)
                        outline.Add((b, a));
                }
            }
            var found = Loops(outline);
            if (found == null || found.Count != 2)
                return OpResult.Fail(mesh, selection, NeedTwo);
            loops = found;
            removed = set;
            material = mesh.Faces[set.Min()].MaterialId;
        }
        else if (level == SubLevel.Border)
        {
            var found = Loops(DirectedBorder(mesh, selection.Edges));
            if (found == null || found.Count != 2)
                return OpResult.Fail(mesh, selection, NeedTwo);
            loops = found;
        }
        else
        {
            var edges = DirectedBorder(mesh, selection.Edges);
            if (edges.Count != 2)
                return OpResult.Fail(mesh, selection, NeedTwo);
            loops = edges.Select(e => new List<int> { e.From, e.To }).ToList();
            closed = false;
        }
        if (loops[0].Count != loops[1].Count)
            return OpResult.Fail(mesh, selection, NeedTwo);
        if (level is SubLevel.Border or SubLevel.Edge)
        {
            var beside = mesh.Topology.FacesOfEdge(new EdgeKey(loops[0][0], loops[0][1]));
            if (beside.Count > 0)
                material = mesh.Faces[beside[0]].MaterialId;
        }

        var loopA = loops[0];
        var loopB = loops[1];
        int n = loopA.Count;
        int offset = 0;
        if (closed)
        {
            float best = float.MaxValue;
            for (int off = 0; off < n; ++off)
            {
                float sum = 0;
                for (int i = 0; i < n; ++i)
                    sum += Vector3.DistanceSquared(mesh.Positions[loopA[i]], mesh.Positions[loopB[((off - i) % n + n) % n]]);
                if (sum < best)
                {
                    best = sum;
                    offset = off;
                }
            }
            offset += twist;
        }
        int C(int i) => closed ? loopB[(((offset - i) % n) + n) % n] : loopB[n - 1 - i];

        var positions = mesh.Positions.ToList();
        var rings = new List<int[]>();
        rings.Add(loopA.ToArray());
        for (int r = 1; r < segments; ++r)
        {
            var ring = new int[n];
            for (int i = 0; i < n; ++i)
            {
                ring[i] = positions.Count;
                positions.Add(Vector3.Lerp(mesh.Positions[loopA[i]], mesh.Positions[C(i)], r / (float)segments));
            }
            rings.Add(ring);
        }
        rings.Add(Enumerable.Range(0, n).Select(C).ToArray());

        var faces = mesh.Faces.Where((_, f) => !removed.Contains(f)).ToList();
        int firstNew = faces.Count;
        int steps = closed ? n : n - 1;
        for (int r = 0; r < segments; ++r)
            for (int i = 0; i < steps; ++i)
            {
                int j = (i + 1) % n;
                var corners = new[] { rings[r][j], rings[r][i], rings[r + 1][i], rings[r + 1][j] };
                faces.Add(new PolyFace(corners, FaceUv.Planar(corners.Select(v => positions[v]).ToList()), material));
            }
        var compaction = MeshEdit.Compact(positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithFaces(compaction.Faces(Enumerable.Range(firstNew, faces.Count - firstNew))));
    }
}

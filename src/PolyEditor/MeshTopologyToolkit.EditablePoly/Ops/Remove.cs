using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Removing edges and vertices while keeping the surface closed: the polygons around them are merged (3ds Max's Remove).</summary>
public static class RemoveOps
{
    private static PolyMesh Replace(PolyMesh mesh, IReadOnlyCollection<int> removed, int at, PolyFace replacement)
    {
        var faces = new List<PolyFace>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (f == at)
                faces.Add(replacement);
            else if (!removed.Contains(f))
                faces.Add(mesh.Faces[f]);
        }
        return new PolyMesh(mesh.Positions, faces);
    }

    /// <summary>Merges the two polygons on either side of an edge; null when the edge has no two different polygons or the result would pinch.</summary>
    private static PolyMesh? MergeAcrossEdge(PolyMesh mesh, EdgeKey edge)
    {
        var faces = mesh.Topology.FacesOfEdge(edge);
        if (faces.Count != 2 || faces[0] == faces[1])
            return null;
        var f1 = mesh.Faces[faces[0]];
        var f2 = mesh.Faces[faces[1]];
        int n1 = f1.Count, n2 = f2.Count;
        int i = -1, j = -1;
        int a = 0, b = 0;
        for (int k = 0; k < n1; ++k)
        {
            var x = f1.Vertices[k];
            var y = f1.Vertices[(k + 1) % n1];
            if (new EdgeKey(x, y).Equals(edge))
            {
                i = k;
                a = x;
                b = y;
            }
        }
        for (int k = 0; k < n2; ++k)
            if (f2.Vertices[k] == b && f2.Vertices[(k + 1) % n2] == a)
                j = k;
        if (i < 0 || j < 0)
            return null;

        var vs = new List<int>();
        var uv = new List<Vector2>();
        for (int k = 0; k < n1; ++k)
        {
            int idx = (i + 1 + k) % n1;
            vs.Add(f1.Vertices[idx]);
            uv.Add(f1.Uv[idx]);
        }
        for (int k = 0; k < n2 - 2; ++k)
        {
            int idx = (j + 2 + k) % n2;
            vs.Add(f2.Vertices[idx]);
            uv.Add(f2.Uv[idx]);
        }
        if (vs.Distinct().Count() != vs.Count)
            return null;
        return Replace(mesh, new HashSet<int> { faces[1] }, faces[0], f1.WithVertices(vs, uv));
    }

    /// <summary>Takes a vertex with exactly two edges out of the polygons around it. Null if that would leave a polygon with fewer than three corners.</summary>
    private static PolyMesh? DissolveTwoEdgeVertex(PolyMesh mesh, int vertex)
    {
        var around = mesh.Topology.FacesOfVertex(vertex);
        if (around.Count == 0 || around.Count > 2)
            return null;
        var neighbours = new HashSet<int>();
        foreach (var f in around)
        {
            var vs = mesh.Faces[f].Vertices;
            for (int k = 0; k < vs.Count; ++k)
                if (vs[k] == vertex)
                {
                    neighbours.Add(vs[(k + 1) % vs.Count]);
                    neighbours.Add(vs[(k + vs.Count - 1) % vs.Count]);
                }
        }
        if (neighbours.Count != 2 || around.Any(f => mesh.Faces[f].Count <= 3))
            return null;
        var faces = mesh.Faces.ToList();
        foreach (var f in around)
        {
            var face = faces[f];
            var keep = Enumerable.Range(0, face.Count).Where(k => face.Vertices[k] != vertex).ToList();
            faces[f] = face.WithVertices(keep.Select(k => face.Vertices[k]).ToList(), keep.Select(k => face.Uv[k]).ToList());
        }
        return new PolyMesh(mesh.Positions, faces);
    }

    /// <summary>Removes edges by merging the polygons they separate. Vertices left with two edges are dissolved too.</summary>
    public static OpResult RemoveEdges(PolyMesh mesh, SubSelection selection)
    {
        var current = mesh;
        var touched = new HashSet<int>();
        int merged = 0;
        foreach (var edge in selection.Edges.ToList())
        {
            if (MergeAcrossEdge(current, edge) is { } next)
            {
                current = next;
                ++merged;
                touched.Add(edge.A);
                touched.Add(edge.B);
            }
        }
        if (merged == 0)
            return OpResult.Fail(mesh, selection, "These edges cannot be removed: each needs two different polygons beside it.");
        foreach (var v in touched)
            if (DissolveTwoEdgeVertex(current, v) is { } cleaned)
                current = cleaned;
        var compaction = MeshEdit.Compact(current.Positions, current.Faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty);
    }

    /// <summary>Removes vertices: the polygons around an interior vertex become one polygon; a vertex with two edges is dissolved.</summary>
    public static OpResult RemoveVertices(PolyMesh mesh, SubSelection selection)
    {
        var current = mesh;
        int done = 0;
        foreach (var vertex in selection.Vertices.OrderByDescending(v => v).ToList())
        {
            if (vertex < 0 || vertex >= current.Positions.Count)
                continue;
            var fan = MeshEdit.VertexFan(current, vertex);
            if (fan != null)
            {
                var vs = new List<int>();
                var uv = new List<Vector2>();
                for (int s = 0; s < fan.Count; ++s)
                {
                    var face = current.Faces[fan[s].Face];
                    int n = face.Count;
                    int at = -1;
                    for (int k = 0; k < n; ++k)
                        if (face.Vertices[k] == vertex)
                            at = k;
                    for (int m = 0; m < n - 1; ++m)
                    {
                        // The chain starts where the previous polygon's chain ended, so its first corner is skipped (and the last one of the final chain).
                        if (s > 0 && m == 0)
                            continue;
                        if (s == fan.Count - 1 && m == n - 2)
                            continue;
                        int idx = (at + 1 + m) % n;
                        vs.Add(face.Vertices[idx]);
                        uv.Add(face.Uv[idx]);
                    }
                }
                if (vs.Count < 3 || vs.Distinct().Count() != vs.Count)
                    continue;
                var first = current.Faces[fan[0].Face];
                current = Replace(current, fan.Skip(1).Select(s => s.Face).ToHashSet(), fan[0].Face, first.WithVertices(vs, uv));
                ++done;
            }
            else if (DissolveTwoEdgeVertex(current, vertex) is { } cleaned)
            {
                current = cleaned;
                ++done;
            }
        }
        if (done == 0)
            return OpResult.Fail(mesh, selection, "These vertices cannot be removed: only interior vertices, or vertices with two edges, can.");
        var compaction = MeshEdit.Compact(current.Positions, current.Faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty);
    }
}

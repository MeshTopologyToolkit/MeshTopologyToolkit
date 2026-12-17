using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Merging vertices: weld within a distance, weld to a target vertex, collapse selected parts to their centre.</summary>
public static class WeldOps
{
    /// <summary>Re-points polygons through <paramref name="target"/> (vertex to the vertex it merges into) and cleans up.</summary>
    private static OpResult Apply(PolyMesh mesh, int[] target, IReadOnlyList<Vector3> positions, SubSelection original)
    {
        var faces = mesh.Faces.Select(f => f.WithVertices(f.Vertices.Select(v => target[v]).ToList(), f.Uv)).ToList();
        var compaction = MeshEdit.Compact(positions, faces);
        var merged = Enumerable.Range(0, target.Length).Where(v => target[v] != v).Select(v => target[v]).Distinct();
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithVertices(compaction.Vertices(merged)));
    }

    private static int Find(int[] parent, int x)
    {
        while (parent[x] != x)
        {
            parent[x] = parent[parent[x]];
            x = parent[x];
        }
        return x;
    }

    /// <summary>Merges selected vertices that are at most <paramref name="threshold"/> apart (chains of close vertices merge together) at their centre.</summary>
    public static OpResult Weld(PolyMesh mesh, SubSelection selection, float threshold)
    {
        var picked = selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count).OrderBy(v => v).ToList();
        var parent = Enumerable.Range(0, mesh.Positions.Count).ToArray();
        for (int i = 0; i < picked.Count; ++i)
            for (int j = i + 1; j < picked.Count; ++j)
                if (Vector3.Distance(mesh.Positions[picked[i]], mesh.Positions[picked[j]]) <= threshold)
                    parent[Find(parent, picked[j])] = Find(parent, picked[i]);
        return Merge(mesh, selection, picked, parent, "No selected vertices are within the weld threshold.");
    }

    private static OpResult Merge(PolyMesh mesh, SubSelection selection, IEnumerable<int> members, int[] parent, string failure)
    {
        var groups = members.GroupBy(v => Find(parent, v)).Where(g => g.Count() > 1).ToList();
        if (groups.Count == 0)
            return OpResult.Fail(mesh, selection, failure);
        var positions = mesh.Positions.ToArray();
        var target = Enumerable.Range(0, positions.Length).ToArray();
        foreach (var group in groups)
        {
            int rep = group.Min();
            var centre = group.Aggregate(Vector3.Zero, (s, v) => s + mesh.Positions[v]) / group.Count();
            positions[rep] = centre;
            foreach (var v in group)
                target[v] = rep;
        }
        return Apply(mesh, target, positions, selection);
    }

    /// <summary>Moves all selected vertices onto the target vertex.</summary>
    public static OpResult WeldTo(PolyMesh mesh, SubSelection selection, int targetVertex)
    {
        if (targetVertex < 0 || targetVertex >= mesh.Positions.Count)
            return OpResult.Fail(mesh, selection, "There is no vertex to weld to.");
        var target = Enumerable.Range(0, mesh.Positions.Count).ToArray();
        bool any = false;
        foreach (var v in selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count && v != targetVertex))
        {
            target[v] = targetVertex;
            any = true;
        }
        return any ? Apply(mesh, target, mesh.Positions, selection) : OpResult.Fail(mesh, selection, "Select the vertices to weld, then pick another vertex as the target.");
    }

    /// <summary>Welds an open (border) edge onto another open edge: its ends move onto the nearer ends of the target edge.</summary>
    public static OpResult WeldEdgeTo(PolyMesh mesh, EdgeKey source, EdgeKey target)
    {
        var none = SubSelection.Empty;
        var topology = mesh.Topology;
        if (topology.FacesOfEdge(source).Count != 1 || topology.FacesOfEdge(target).Count != 1)
            return OpResult.Fail(mesh, none, "Target weld of edges needs two open (border) edges.");
        if (source.A == target.A || source.A == target.B || source.B == target.A || source.B == target.B)
            return OpResult.Fail(mesh, none, "The edges already share a vertex.");
        float straight = Vector3.DistanceSquared(mesh.Positions[source.A], mesh.Positions[target.A]) + Vector3.DistanceSquared(mesh.Positions[source.B], mesh.Positions[target.B]);
        float crossed = Vector3.DistanceSquared(mesh.Positions[source.A], mesh.Positions[target.B]) + Vector3.DistanceSquared(mesh.Positions[source.B], mesh.Positions[target.A]);
        var map = Enumerable.Range(0, mesh.Positions.Count).ToArray();
        if (straight <= crossed)
            (map[source.A], map[source.B]) = (target.A, target.B);
        else
            (map[source.A], map[source.B]) = (target.B, target.A);
        return Apply(mesh, map, mesh.Positions, none);
    }

    /// <summary>
    /// Merges every connected group of selected parts into one vertex at its centre: vertices joined by an edge, edges that touch, or
    /// polygons that touch.
    /// </summary>
    public static OpResult Collapse(PolyMesh mesh, SubLevel level, SubSelection selection)
    {
        var parent = Enumerable.Range(0, mesh.Positions.Count).ToArray();
        void Join(int a, int b) => parent[Find(parent, b)] = Find(parent, a);
        HashSet<int> members;
        switch (level.KindOf())
        {
            case SubKind.Vertices:
                members = selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count).ToHashSet();
                foreach (var e in mesh.Topology.Edges)
                    if (members.Contains(e.A) && members.Contains(e.B))
                        Join(e.A, e.B);
                break;
            case SubKind.Edges:
                members = new HashSet<int>();
                foreach (var e in selection.Edges)
                {
                    members.Add(e.A);
                    members.Add(e.B);
                    Join(e.A, e.B);
                }
                break;
            case SubKind.Faces:
                members = new HashSet<int>();
                foreach (var f in selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count))
                {
                    var vs = mesh.Faces[f].Vertices;
                    foreach (var v in vs)
                    {
                        members.Add(v);
                        Join(vs[0], v);
                    }
                }
                break;
            default:
                return OpResult.Fail(mesh, selection, "Collapse works on vertices, edges and polygons.");
        }
        return Merge(mesh, selection, members, parent, "Nothing to collapse: select connected vertices, edges or polygons.");
    }
}

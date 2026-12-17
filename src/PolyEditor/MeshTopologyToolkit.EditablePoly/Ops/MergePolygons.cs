using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Merges each connected group of selected polygons into one polygon bounded by the outline of the group.</summary>
public static class MergePolygonsOps
{
    public static OpResult Merge(PolyMesh mesh, SubSelection selection)
    {
        var selected = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).Distinct().OrderBy(f => f).ToList();
        if (selected.Count < 2)
            return OpResult.Fail(mesh, selection, "Select two or more adjacent polygons to merge.");
        var chosen = selected.ToHashSet();

        // Groups: polygons connected through an edge both of them share.
        var parent = selected.ToDictionary(f => f, f => f);
        int Find(int x)
        {
            while (parent[x] != x)
                x = parent[x] = parent[parent[x]];
            return x;
        }
        var topology = mesh.Topology;
        foreach (var edge in topology.Edges)
        {
            var faces = topology.FacesOfEdge(edge).Where(chosen.Contains).Distinct().ToList();
            for (int i = 1; i < faces.Count; ++i)
                parent[Find(faces[i])] = Find(faces[0]);
        }

        var replacement = new Dictionary<int, PolyFace>();
        var dropped = new HashSet<int>();
        int merged = 0;
        foreach (var group in selected.GroupBy(Find).Where(g => g.Count() > 1))
        {
            var members = group.OrderBy(f => f).ToList();
            if (Outline(mesh, members) is not { } outline)
                continue;
            replacement[members[0]] = mesh.Faces[members[0]].WithVertices(outline.Vertices, outline.Uv);
            foreach (var f in members.Skip(1))
                dropped.Add(f);
            ++merged;
        }
        if (merged == 0)
            return OpResult.Fail(mesh, selection, "These polygons cannot be merged: they must be adjacent and form one outline without a hole.");

        var faces2 = new List<PolyFace>();
        var newIndex = new int[mesh.Faces.Count];
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (dropped.Contains(f))
            {
                newIndex[f] = -1;
                continue;
            }
            newIndex[f] = faces2.Count;
            faces2.Add(replacement.TryGetValue(f, out var r) ? r : mesh.Faces[f]);
        }
        var compact = MeshEdit.Compact(mesh.Positions, faces2);
        var newSelection = selection.WithFaces(selected.Select(f => newIndex[f]).Where(i => i >= 0).Select(compact.Face).Where(i => i >= 0).Distinct());
        return new OpResult(compact.Mesh, new SubSelection(Array.Empty<int>(), Array.Empty<EdgeKey>(), newSelection.Faces));
    }

    private static (List<int> Vertices, List<Vector2> Uv)? Outline(PolyMesh mesh, List<int> members)
    {
        // Directed edges of the group; an edge whose reverse is also in the group is interior.
        var directed = new Dictionary<(int, int), Vector2>();
        foreach (var f in members)
        {
            var face = mesh.Faces[f];
            for (int i = 0; i < face.Count; ++i)
                directed[(face.Vertices[i], face.Vertices[(i + 1) % face.Count])] = face.Uv[i];
        }
        var next = new Dictionary<int, (int To, Vector2 Uv)>();
        foreach (var ((a, b), uv) in directed)
        {
            if (directed.ContainsKey((b, a)))
                continue;
            if (next.ContainsKey(a))
                return null; // the outline touches itself
            next[a] = (b, uv);
        }
        if (next.Count < 3)
            return null;
        int start = next.Keys.Min();
        var vertices = new List<int>();
        var uvs = new List<Vector2>();
        int current = start;
        do
        {
            if (!next.TryGetValue(current, out var step))
                return null;
            vertices.Add(current);
            uvs.Add(step.Uv);
            current = step.To;
        }
        while (current != start && vertices.Count <= next.Count);
        // A single loop must use every boundary edge; otherwise the group has a hole or is split.
        return current == start && vertices.Count == next.Count ? (vertices, uvs) : null;
    }
}

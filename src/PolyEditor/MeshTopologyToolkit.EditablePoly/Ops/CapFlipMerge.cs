using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

public static class CapOps
{
    /// <summary>Closes each open border loop that contains a selected border edge with one polygon.</summary>
    public static OpResult CapBorders(PolyMesh mesh, SubSelection selection)
    {
        var topology = mesh.Topology;
        // The directed border edges: from -> to as the single polygon beside them runs.
        var next = new Dictionary<int, List<int>>();
        var directed = new List<(int From, int To, int Face)>();
        foreach (var f in Enumerable.Range(0, mesh.Faces.Count))
        {
            var vs = mesh.Faces[f].Vertices;
            for (int i = 0; i < vs.Count; ++i)
            {
                int a = vs[i], b = vs[(i + 1) % vs.Count];
                if (topology.FacesOfEdge(new EdgeKey(a, b)).Count == 1)
                    directed.Add((a, b, f));
            }
        }
        // A cap polygon walks the loop against the border: b -> a, so it continues with the border edge that ends at a.
        var endingAt = new Dictionary<int, List<(int From, int To, int Face)>>();
        foreach (var d in directed)
        {
            if (!endingAt.TryGetValue(d.To, out var list))
                endingAt[d.To] = list = new List<(int, int, int)>();
            list.Add(d);
        }

        var used = new HashSet<(int, int)>();
        var faces = mesh.Faces.ToList();
        var added = new List<int>();
        foreach (var start in directed.Where(d => selection.Edges.Contains(new EdgeKey(d.From, d.To))))
        {
            if (used.Contains((start.From, start.To)))
                continue;
            var loop = new List<int> { start.To };
            var current = start;
            bool closed = false;
            for (int guard = 0; guard <= directed.Count; ++guard)
            {
                loop.Add(current.From);
                used.Add((current.From, current.To));
                if (!endingAt.TryGetValue(current.From, out var candidates) || candidates.Count != 1)
                    break;
                current = candidates[0];
                if (current == start)
                {
                    closed = true;
                    loop.RemoveAt(loop.Count - 1);
                    break;
                }
            }
            if (!closed)
                continue;
            var ordered = loop.Distinct().ToList();
            if (ordered.Count < 3)
                continue;
            added.Add(faces.Count);
            faces.Add(new PolyFace(ordered, FaceUv.Planar(ordered.Select(v => mesh.Positions[v]).ToList()), mesh.Faces[start.Face].MaterialId));
        }
        if (added.Count == 0)
            return OpResult.Fail(mesh, selection, "Select edges of an open border (a hole) to cap.");
        var compaction = MeshEdit.Compact(mesh.Positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithFaces(compaction.Faces(added)));
    }
}

public static class FlipOps
{
    public static OpResult Flip(PolyMesh mesh, SubSelection selection)
    {
        var picked = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to flip.");
        var faces = mesh.Faces.Select((face, f) => picked.Contains(f) ? face.Flipped() : face).ToList();
        return new OpResult(new PolyMesh(mesh.Positions, faces), selection);
    }
}

/// <summary>Joining two meshes into one and splitting polygons out of a mesh.</summary>
public static class MeshMerge
{
    /// <summary>Appends <paramref name="source"/> (moved by <paramref name="sourceToTarget"/>) to <paramref name="target"/>.</summary>
    public static PolyMesh Attach(PolyMesh target, PolyMesh source, Matrix4x4 sourceToTarget)
    {
        var positions = target.Positions.ToList();
        int offset = positions.Count;
        positions.AddRange(source.Positions.Select(p => Vector3.Transform(p, sourceToTarget)));
        var faces = target.Faces.ToList();
        faces.AddRange(source.Faces.Select(f => f.WithVertices(f.Vertices.Select(v => v + offset).ToList(), f.Uv)));
        return new PolyMesh(positions, faces);
    }

    /// <summary>Splits the given polygons off. Returns the extracted part and what remains (both compacted).</summary>
    public static (PolyMesh Extracted, PolyMesh Remainder) Extract(PolyMesh mesh, IEnumerable<int> faces)
    {
        var picked = faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        var extracted = MeshEdit.Compact(mesh.Positions, mesh.Faces.Where((_, f) => picked.Contains(f)).ToList());
        var remainder = MeshEdit.Compact(mesh.Positions, mesh.Faces.Where((_, f) => !picked.Contains(f)).ToList());
        return (extracted.Mesh, remainder.Mesh);
    }
}

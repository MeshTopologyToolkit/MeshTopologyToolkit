using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Connect: new edges between selected edges (or between two selected vertices of a polygon).</summary>
public static class ConnectOps
{
    public static OpResult ConnectEdges(PolyMesh mesh, SubSelection selection, int segments)
    {
        segments = Math.Clamp(segments, 1, 64);
        var edges = selection.Edges.Where(e => mesh.Topology.FacesOfEdge(e).Count > 0).ToHashSet();
        if (edges.Count == 0)
            return OpResult.Fail(mesh, selection, "Select edges to connect.");

        var positions = mesh.Positions.ToList();
        // Points inserted on each edge, from the lower to the higher vertex index.
        var points = new Dictionary<EdgeKey, int[]>();
        foreach (var e in edges.OrderBy(e => e.A).ThenBy(e => e.B))
        {
            var ids = new int[segments];
            for (int k = 0; k < segments; ++k)
            {
                float t = (k + 1f) / (segments + 1f);
                ids[k] = positions.Count;
                positions.Add(Vector3.Lerp(mesh.Positions[e.A], mesh.Positions[e.B], t));
            }
            points[e] = ids;
        }

        int[] Along(int a, int b)
        {
            var ids = points[new EdgeKey(a, b)];
            return a < b ? ids : ids.Reverse().ToArray();
        }

        var faces = new List<PolyFace>();
        var cuts = new List<EdgeKey>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            int n = face.Count;
            var selectedAt = Enumerable.Range(0, n).Where(i => edges.Contains(new EdgeKey(face.Vertices[i], face.Vertices[(i + 1) % n]))).ToList();
            if (selectedAt.Count == 0)
            {
                faces.Add(face);
                continue;
            }
            var affine = FaceUv.Affine(mesh.Positions, face);
            PolyFace Make(IReadOnlyList<int> vs) => face.WithVertices(vs, vs.Select(v => affine(positions[v])).ToList());

            if (selectedAt.Count != 2)
            {
                var vs = new List<int>();
                for (int i = 0; i < n; ++i)
                {
                    vs.Add(face.Vertices[i]);
                    if (selectedAt.Contains(i))
                        vs.AddRange(Along(face.Vertices[i], face.Vertices[(i + 1) % n]));
                }
                faces.Add(Make(vs));
                continue;
            }

            int i1 = selectedAt[0], i2 = selectedAt[1];
            var p = Along(face.Vertices[i1], face.Vertices[(i1 + 1) % n]);
            var q = Along(face.Vertices[i2], face.Vertices[(i2 + 1) % n]);
            int s = segments;

            var first = new List<int> { p[s - 1] };
            for (int i = (i1 + 1) % n; ; i = (i + 1) % n)
            {
                first.Add(face.Vertices[i]);
                if (i == i2)
                    break;
            }
            first.Add(q[0]);
            faces.Add(Make(first));

            for (int k = 1; k < s; ++k)
                faces.Add(Make(new[] { p[k - 1], p[k], q[s - k - 1], q[s - k] }));

            var last = new List<int> { q[s - 1] };
            for (int i = (i2 + 1) % n; ; i = (i + 1) % n)
            {
                last.Add(face.Vertices[i]);
                if (i == i1)
                    break;
            }
            last.Add(p[0]);
            faces.Add(Make(last));

            for (int k = 0; k < s; ++k)
                cuts.Add(new EdgeKey(p[k], q[s - 1 - k]));
        }

        var compaction = MeshEdit.Compact(positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithEdges(compaction.Edges(cuts)));
    }

    public static OpResult ConnectVertices(PolyMesh mesh, SubSelection selection)
    {
        var picked = selection.Vertices.ToHashSet();
        var faces = new List<PolyFace>();
        var cuts = new List<EdgeKey>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            int n = face.Count;
            var at = Enumerable.Range(0, n).Where(i => picked.Contains(face.Vertices[i])).ToList();
            if (at.Count != 2 || n < 4)
            {
                faces.Add(face);
                continue;
            }
            int a = at[0], b = at[1];
            if (b - a == 1 || (a == 0 && b == n - 1))
            {
                faces.Add(face);
                continue;
            }
            var affine = FaceUv.Affine(mesh.Positions, face);
            PolyFace Make(IEnumerable<int> corners)
            {
                var vs = corners.Select(i => face.Vertices[i]).ToList();
                return face.WithVertices(vs, vs.Select(v => affine(mesh.Positions[v])).ToList());
            }
            faces.Add(Make(Enumerable.Range(a, b - a + 1)));
            faces.Add(Make(Enumerable.Range(b, n - b).Concat(Enumerable.Range(0, a + 1))));
            cuts.Add(new EdgeKey(face.Vertices[a], face.Vertices[b]));
        }
        if (cuts.Count == 0)
            return OpResult.Fail(mesh, selection, "Select two vertices that are on the same polygon and not next to each other.");
        var compaction = MeshEdit.Compact(mesh.Positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithEdges(compaction.Edges(cuts)));
    }
}

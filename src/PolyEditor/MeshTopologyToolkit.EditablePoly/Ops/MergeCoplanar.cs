using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Merges neighbouring polygons that lie in one plane back into single convex polygons (undoing triangulation).</summary>
public static class MergeCoplanarOps
{
    public static PolyMesh Merge(PolyMesh mesh, float planeTolerance = 1e-4f)
    {
        var current = mesh;
        for (int pass = 0; pass < 64; ++pass)
        {
            var next = MergePass(current, planeTolerance, out bool changed);
            current = next;
            if (!changed)
                break;
        }
        return current;
    }

    /// <summary>
    /// Cleans up a triangulated boolean result: merges coplanar triangles, repairs T-junctions (vertices that lie on the edge of a polygon
    /// that does not list them), drops vertices that are collinear in every polygon that uses them, and merges again.
    /// </summary>
    public static PolyMesh Cleanup(PolyMesh mesh)
    {
        var result = Merge(mesh);
        result = FixTJunctions(result);
        result = RemoveCollinear(result);
        return Merge(result);
    }

    /// <summary>Inserts into polygons the vertices that lie on their open edges.</summary>
    public static PolyMesh FixTJunctions(PolyMesh mesh, float tolerance = 1e-4f)
    {
        var boundary = mesh.Topology.BoundaryEdges;
        if (boundary.Count == 0)
            return mesh;
        var used = mesh.Faces.SelectMany(f => f.Vertices).Distinct().ToList();
        var faces = mesh.Faces.Select(f => (Vertices: f.Vertices.ToList(), Uv: f.Uv.ToList())).ToList();
        foreach (var edge in boundary)
        {
            var a = mesh.Positions[edge.A];
            var b = mesh.Positions[edge.B];
            var ab = b - a;
            float length2 = ab.LengthSquared();
            if (length2 < 1e-18f)
                continue;
            var owner = mesh.Topology.FacesOfEdge(edge)[0];
            var inside = new List<(float T, int Vertex)>();
            foreach (var v in used)
            {
                if (v == edge.A || v == edge.B)
                    continue;
                float t = Vector3.Dot(mesh.Positions[v] - a, ab) / length2;
                if (t <= 1e-4f || t >= 1f - 1e-4f)
                    continue;
                if (Vector3.Distance(mesh.Positions[v], a + ab * t) <= tolerance)
                    inside.Add((t, v));
            }
            if (inside.Count == 0)
                continue;
            var (vs, uv) = faces[owner];
            for (int i = 0; i < vs.Count; ++i)
            {
                int p = vs[i], q = vs[(i + 1) % vs.Count];
                if (!((p == edge.A && q == edge.B) || (p == edge.B && q == edge.A)))
                    continue;
                bool forward = p == edge.A;
                var ordered = forward ? inside.OrderBy(x => x.T).ToList() : inside.OrderByDescending(x => x.T).ToList();
                var uvP = uv[i];
                var uvQ = uv[(i + 1) % vs.Count];
                int insertAt = i + 1;
                foreach (var (t, v) in ordered)
                {
                    float u = forward ? t : 1f - t;
                    vs.Insert(insertAt, v);
                    uv.Insert(insertAt, Vector2.Lerp(uvP, uvQ, u));
                    ++insertAt;
                }
                break;
            }
        }
        return new PolyMesh(mesh.Positions, mesh.Faces.Select((f, i) => f.WithVertices(faces[i].Vertices, faces[i].Uv)).ToList());
    }

    /// <summary>Removes vertices that sit on a straight line in every polygon that uses them.</summary>
    public static PolyMesh RemoveCollinear(PolyMesh mesh)
    {
        var usage = new Dictionary<int, List<int>>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
            foreach (var v in mesh.Faces[f].Vertices)
            {
                if (!usage.TryGetValue(v, out var list))
                    usage[v] = list = new List<int>();
                list.Add(f);
            }
        bool Straight(PolyFace face, int corner)
        {
            int n = face.Count;
            var prev = mesh.Positions[face.Vertices[(corner + n - 1) % n]];
            var p = mesh.Positions[face.Vertices[corner]];
            var next = mesh.Positions[face.Vertices[(corner + 1) % n]];
            var d1 = p - prev;
            var d2 = next - p;
            float l = d1.Length() * d2.Length();
            return l > 1e-12f && Vector3.Dot(d1, d2) > 0 && Vector3.Cross(d1, d2).Length() <= 1e-4f * l;
        }
        var remove = new HashSet<int>();
        foreach (var (v, faces) in usage)
        {
            if (faces.All(f =>
            {
                var face = mesh.Faces[f];
                int corner = face.Vertices.ToList().IndexOf(v);
                return face.Count > 3 && Straight(face, corner);
            }))
                remove.Add(v);
        }
        if (remove.Count == 0)
            return mesh;
        var result = new List<PolyFace>();
        foreach (var face in mesh.Faces)
        {
            var keep = Enumerable.Range(0, face.Count).Where(i => !remove.Contains(face.Vertices[i])).ToList();
            result.Add(keep.Count == face.Count ? face : keep.Count < 3 ? face : face.WithVertices(keep.Select(i => face.Vertices[i]).ToList(), keep.Select(i => face.Uv[i]).ToList()));
        }
        return new PolyMesh(mesh.Positions, result);
    }

    private static PolyMesh MergePass(PolyMesh mesh, float tolerance, out bool changed)
    {
        changed = false;
        var topology = mesh.Topology;
        var used = new bool[mesh.Faces.Count];
        var replaced = new Dictionary<int, PolyFace>();
        var removed = new HashSet<int>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (used[f] || mesh.Faces[f].Hidden)
                continue;
            var a = mesh.Faces[f];
            for (int i = 0; i < a.Count && !used[f]; ++i)
            {
                int va = a.Vertices[i], vb = a.Vertices[(i + 1) % a.Count];
                var sharing = topology.FacesOfEdge(new EdgeKey(va, vb));
                if (sharing.Count != 2)
                    continue;
                int g = sharing[0] == f ? sharing[1] : sharing[0];
                if (g <= f || used[g] || mesh.Faces[g].Hidden)
                    continue;
                var b = mesh.Faces[g];
                if (b.MaterialId != a.MaterialId || b.SmoothingGroups != a.SmoothingGroups)
                    continue;
                if (SharedEdgeCount(a, b) != 1)
                    continue;
                var merged = TryMerge(mesh, a, b, va, vb, tolerance);
                if (merged == null)
                    continue;
                replaced[f] = merged;
                removed.Add(g);
                used[f] = used[g] = true;
                changed = true;
            }
        }
        if (!changed)
            return mesh;
        var faces = new List<PolyFace>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
            if (!removed.Contains(f))
                faces.Add(replaced.TryGetValue(f, out var r) ? r : mesh.Faces[f]);
        return new PolyMesh(mesh.Positions, faces);
    }

    private static int SharedEdgeCount(PolyFace a, PolyFace b)
    {
        int count = 0;
        for (int i = 0; i < a.Count; ++i)
        {
            int p = a.Vertices[i], q = a.Vertices[(i + 1) % a.Count];
            for (int j = 0; j < b.Count; ++j)
            {
                int r = b.Vertices[j], s = b.Vertices[(j + 1) % b.Count];
                if ((p == r && q == s) || (p == s && q == r))
                    ++count;
            }
        }
        return count;
    }

    private static PolyFace? TryMerge(PolyMesh mesh, PolyFace a, PolyFace b, int va, int vb, float tolerance)
    {
        // a has the edge va -> vb, b has vb -> va.
        int ib = Array.IndexOf(b.Vertices.ToArray(), vb);
        if (ib < 0 || b.Vertices[(ib + 1) % b.Count] != va)
            return null;
        var na = Vector3.Normalize(MeshEdit.Newell(mesh.Positions, a.Vertices.ToList()));
        var nb = Vector3.Normalize(MeshEdit.Newell(mesh.Positions, b.Vertices.ToList()));
        if (!float.IsFinite(na.X) || !float.IsFinite(nb.X) || Vector3.Dot(na, nb) < 1f - 1e-5f)
            return null;

        int ia = Array.IndexOf(a.Vertices.ToArray(), va);
        var vertices = new List<int>();
        var uvs = new List<Vector2>();
        // From vb around a to va, then from after va around b to before vb.
        for (int k = 1; k <= a.Count; ++k)
        {
            int c = (ia + k) % a.Count;
            vertices.Add(a.Vertices[c]);
            uvs.Add(a.Uv[c]);
        }
        for (int k = 2; k < b.Count; ++k)
        {
            int c = (ib + k) % b.Count;
            vertices.Add(b.Vertices[c]);
            uvs.Add(b.Uv[c]);
        }
        if (vertices.Distinct().Count() != vertices.Count)
            return null;

        // Convex: every turn goes the same way as the normal (collinear corners are allowed).
        float scale = Math.Max(1e-6f, mesh.Bounds.Size().Length());
        for (int i = 0; i < vertices.Count; ++i)
        {
            var p0 = mesh.Positions[vertices[i]];
            var p1 = mesh.Positions[vertices[(i + 1) % vertices.Count]];
            var p2 = mesh.Positions[vertices[(i + 2) % vertices.Count]];
            if (Vector3.Dot(Vector3.Cross(p1 - p0, p2 - p1), na) < -tolerance * scale * 1e-3f)
                return null;
        }
        return a.WithVertices(vertices, uvs);
    }
}

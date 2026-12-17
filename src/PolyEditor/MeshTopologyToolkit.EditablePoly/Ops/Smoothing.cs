using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Smoothing groups: 32 bits per polygon; polygons that share a bit are shaded smoothly across their shared vertices.</summary>
public static class SmoothingOps
{
    private static HashSet<int> Targets(PolyMesh mesh, IEnumerable<int>? faces) =>
        faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();

    private static OpResult Change(PolyMesh mesh, HashSet<int> picked, Func<PolyFace, uint> groups, SubSelection selection) =>
        new(new PolyMesh(mesh.Positions, mesh.Faces.Select((f, i) => picked.Contains(i) ? f.WithSmoothingGroups(groups(f)) : f).ToList()), selection);

    /// <summary>Turns one group (0..31) on or off for the polygons. <paramref name="faces"/> null means every polygon.</summary>
    public static OpResult SetGroup(PolyMesh mesh, IEnumerable<int>? faces, int bit, bool on, SubSelection selection)
    {
        if (bit < 0 || bit > 31)
            return OpResult.Fail(mesh, selection, "Smoothing groups are 1 to 32.");
        var picked = Targets(mesh, faces);
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to smooth.");
        uint mask = 1u << bit;
        return Change(mesh, picked, f => on ? f.SmoothingGroups | mask : f.SmoothingGroups & ~mask, selection);
    }

    public static OpResult Clear(PolyMesh mesh, IEnumerable<int>? faces, SubSelection selection)
    {
        var picked = Targets(mesh, faces);
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to clear.");
        return Change(mesh, picked, _ => 0u, selection);
    }

    public static OpResult SelectByGroup(PolyMesh mesh, int bit, SubSelection selection)
    {
        if (bit < 0 || bit > 31)
            return OpResult.Fail(mesh, selection, "Smoothing groups are 1 to 32.");
        uint mask = 1u << bit;
        var faces = Enumerable.Range(0, mesh.Faces.Count).Where(f => (mesh.Faces[f].SmoothingGroups & mask) != 0).ToList();
        return faces.Count == 0 ? OpResult.Fail(mesh, selection, $"No polygon is in smoothing group {bit + 1}.") : new OpResult(mesh, SubSelection.Empty.WithFaces(faces));
    }

    /// <summary>
    /// Smooths the polygons across every edge whose two polygons meet at no more than <paramref name="angleDegrees"/>. Each smooth patch gets a
    /// group no polygon around its vertices uses, so patches that stay hard never blend; polygons alone in their patch stay flat (no group).
    /// </summary>
    public static OpResult AutoSmooth(PolyMesh mesh, IEnumerable<int>? faces, float angleDegrees, SubSelection selection)
    {
        var picked = Targets(mesh, faces);
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to smooth.");
        var topology = mesh.Topology;
        float cos = MathF.Cos(Math.Clamp(angleDegrees, 0f, 180f) * MathF.PI / 180f);

        // Patches: flood fill across edges that are smooth enough.
        var patchOf = new Dictionary<int, int>();
        var patches = new List<List<int>>();
        foreach (var start in picked.OrderBy(f => f))
        {
            if (patchOf.ContainsKey(start))
                continue;
            var patch = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            patchOf[start] = patches.Count;
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                patch.Add(f);
                var vs = mesh.Faces[f].Vertices;
                var nf = Vector3.Normalize(topology.FaceNormalVector(f));
                for (int i = 0; i < vs.Count; ++i)
                {
                    var around = topology.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count]));
                    if (around.Count != 2)
                        continue;
                    int other = around[0] == f ? around[1] : around[0];
                    if (!picked.Contains(other) || patchOf.ContainsKey(other))
                        continue;
                    if (Vector3.Dot(nf, Vector3.Normalize(topology.FaceNormalVector(other))) >= cos - 1e-6f)
                    {
                        patchOf[other] = patches.Count;
                        stack.Push(other);
                    }
                }
            }
            patches.Add(patch);
        }

        // Groups: lowest bit not used on any polygon that shares a vertex with the patch.
        var result = mesh.Faces.ToArray();
        var assigned = new uint[mesh.Faces.Count];
        for (int f = 0; f < assigned.Length; ++f)
            assigned[f] = picked.Contains(f) ? 0u : mesh.Faces[f].SmoothingGroups;
        var usage = new int[32];
        foreach (var patch in patches)
        {
            if (patch.Count < 2)
                continue;
            uint used = 0;
            foreach (var f in patch)
                foreach (var v in mesh.Faces[f].Vertices)
                    foreach (var other in topology.FacesOfVertex(v))
                        used |= assigned[other];
            int bit = -1;
            for (int b = 0; b < 32 && bit < 0; ++b)
                if ((used & (1u << b)) == 0)
                    bit = b;
            if (bit < 0)
                bit = Enumerable.Range(0, 32).OrderBy(b => usage[b]).First();
            ++usage[bit];
            foreach (var f in patch)
                assigned[f] = 1u << bit;
        }
        for (int f = 0; f < result.Length; ++f)
            if (picked.Contains(f))
                result[f] = result[f].WithSmoothingGroups(assigned[f]);
        return new OpResult(new PolyMesh(mesh.Positions, result), selection);
    }
}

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
        var adjacency = mesh.Topology.Adjacency;
        var patches = AutoSmoothing.FindPatches(adjacency, angleDegrees, picked);
        var groups = AutoSmoothing.AssignGroups(adjacency, patches, mesh.Faces.Select(f => f.SmoothingGroups).ToArray());
        var result = mesh.Faces.Select((f, i) => picked.Contains(i) ? f.WithSmoothingGroups(groups[i]) : f).ToList();
        return new OpResult(new PolyMesh(mesh.Positions, result), selection);
    }
}

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Material IDs of polygons (the shared material list is the document's).</summary>
public static class MaterialOps
{
    private static HashSet<int> Targets(PolyMesh mesh, IEnumerable<int>? faces) =>
        faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();

    /// <summary>Gives the polygons a material ID (1 based). <paramref name="faces"/> null means every polygon.</summary>
    public static OpResult SetMaterialId(PolyMesh mesh, IEnumerable<int>? faces, int id, SubSelection selection)
    {
        if (id < 1)
            return OpResult.Fail(mesh, selection, "A material ID starts at 1.");
        var picked = Targets(mesh, faces);
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to give a material ID.");
        var list = mesh.Faces.Select((f, i) => picked.Contains(i) ? f.WithMaterial(id) : f).ToList();
        return new OpResult(new PolyMesh(mesh.Positions, list), selection);
    }

    /// <summary>The polygons that use a material ID.</summary>
    /// <param name="materialCount">Number of materials in the list. IDs above it use the last material (as in the viewport and the export), so they count as that one; 0 = no limit.</param>
    public static OpResult SelectByMaterial(PolyMesh mesh, int id, SubSelection selection, int materialCount = 0)
    {
        var faces = Enumerable.Range(0, mesh.Faces.Count).Where(f => Effective(mesh.Faces[f].MaterialId, materialCount) == id).ToList();
        if (faces.Count == 0)
            return OpResult.Fail(mesh, selection, $"No polygon uses material ID {id}.");
        return new OpResult(mesh, SubSelection.Empty.WithFaces(faces));
    }

    /// <summary>How many polygons use each material ID.</summary>
    public static IReadOnlyDictionary<int, int> UsedMaterialIds(PolyMesh mesh, int materialCount = 0) =>
        mesh.Faces.GroupBy(f => Effective(f.MaterialId, materialCount)).ToDictionary(g => g.Key, g => g.Count());

    /// <summary>The material a polygon really uses: an ID above the number of materials falls back to the last one.</summary>
    public static int Effective(int id, int materialCount) => materialCount > 0 ? Math.Min(id, materialCount) : id;

    /// <summary>The mesh after material <paramref name="removed"/> left the list: its polygons use ID 1, higher IDs move down by one.</summary>
    public static PolyMesh AfterRemoval(PolyMesh mesh, int removed)
    {
        if (!mesh.Faces.Any(f => f.MaterialId >= removed))
            return mesh;
        var faces = mesh.Faces.Select(f => f.MaterialId == removed ? f.WithMaterial(1) : f.MaterialId > removed ? f.WithMaterial(f.MaterialId - 1) : f).ToList();
        return new PolyMesh(mesh.Positions, faces);
    }
}

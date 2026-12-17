namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Hide and unhide polygons (they stay in the mesh but are not shown or picked while editing).</summary>
public static class HideOps
{
    public static OpResult HideSelected(PolyMesh mesh, SubSelection selection)
    {
        var picked = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to hide.");
        return Apply(mesh, (f, face) => picked.Contains(f) ? face.WithHidden(true) : face);
    }

    public static OpResult HideUnselected(PolyMesh mesh, SubSelection selection)
    {
        var picked = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        if (picked.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to keep visible.");
        return Apply(mesh, (f, face) => picked.Contains(f) ? face : face.WithHidden(true));
    }

    public static OpResult UnhideAll(PolyMesh mesh, SubSelection selection)
    {
        if (!mesh.HasHidden)
            return OpResult.Fail(mesh, selection, "No polygons are hidden.");
        var faces = mesh.Faces.Select(f => f.WithHidden(false)).ToList();
        return new OpResult(new PolyMesh(mesh.Positions, faces), selection);
    }

    private static OpResult Apply(PolyMesh mesh, Func<int, PolyFace, PolyFace> change)
    {
        var faces = mesh.Faces.Select((f, i) => change(i, f)).ToList();
        return new OpResult(new PolyMesh(mesh.Positions, faces), SubSelection.Empty);
    }
}

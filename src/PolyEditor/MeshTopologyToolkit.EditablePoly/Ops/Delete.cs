namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Deleting vertices, edges and polygons together with the polygons that use them.</summary>
public static class DeleteOps
{
    public static OpResult Delete(PolyMesh mesh, SubLevel level, SubSelection selection)
    {
        var topology = mesh.Topology;
        var doomed = new HashSet<int>();
        switch (level.KindOf())
        {
            case SubKind.Vertices:
                foreach (var v in selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count))
                    doomed.UnionWith(topology.FacesOfVertex(v));
                break;
            case SubKind.Edges:
                foreach (var e in selection.Edges)
                    doomed.UnionWith(topology.FacesOfEdge(e));
                break;
            case SubKind.Faces:
                doomed.UnionWith(selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count));
                break;
        }
        if (doomed.Count == 0)
            return OpResult.Fail(mesh, selection, "Nothing is selected to delete.");

        var remaining = mesh.Faces.Where((_, f) => !doomed.Contains(f)).ToList();
        var compaction = MeshEdit.Compact(mesh.Positions, remaining);
        return new OpResult(compaction.Mesh, SubSelection.Empty);
    }
}

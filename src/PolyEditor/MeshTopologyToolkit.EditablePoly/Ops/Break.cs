namespace MeshTopologyToolkit.EditablePoly;

public static class BreakOps
{
    /// <summary>Gives each polygon around a selected vertex its own copy of it, so the polygons can be moved apart.</summary>
    public static OpResult Break(PolyMesh mesh, SubSelection selection)
    {
        var positions = mesh.Positions.ToList();
        var faces = mesh.Faces.ToList();
        var result = new List<int>();
        bool any = false;
        foreach (var v in selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count).OrderBy(v => v))
        {
            var around = mesh.Topology.FacesOfVertex(v);
            if (around.Count < 2)
                continue;
            any = true;
            result.Add(v);
            for (int k = 1; k < around.Count; ++k)
            {
                int copy = positions.Count;
                positions.Add(mesh.Positions[v]);
                result.Add(copy);
                var face = faces[around[k]];
                faces[around[k]] = face.WithVertices(face.Vertices.Select(c => c == v ? copy : c).ToList(), face.Uv);
            }
        }
        if (!any)
            return OpResult.Fail(mesh, selection, "Select vertices that are shared by more than one polygon.");
        return new OpResult(new PolyMesh(positions, faces), SubSelection.Empty.WithVertices(result));
    }
}

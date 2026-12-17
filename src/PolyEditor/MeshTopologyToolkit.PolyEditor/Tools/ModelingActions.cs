using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>Object-level modelling commands that act on the selected objects of the document.</summary>
internal static class ModelingActions
{
    /// <summary>
    /// Combines the selected objects: the first created is A, each later one is combined into it. With <paramref name="swap"/> the roles of
    /// A and the first B are exchanged (for Subtract). Returns a message for the status line.
    /// </summary>
    public static string Boolean(PolyDocument document, BooleanKind kind, bool swap)
    {
        var selected = document.SelectedObjects.ToList();
        if (selected.Count < 2)
            return "Select two or more objects.";
        if (swap)
            (selected[0], selected[1]) = (selected[1], selected[0]);
        var a = selected[0];
        var mesh = a.Mesh;
        foreach (var b in selected.Skip(1))
        {
            var result = BooleanOps.Combine(mesh, a.LocalToWorld, b.Mesh, b.LocalToWorld, kind);
            if (!result.Success)
                return $"{kind} with {b.Name}: {result.Message}";
            mesh = result.Mesh;
        }
        document.Combine(a.Id, mesh, selected.Skip(1).Select(o => o.Id), kind.ToString());
        return $"{kind}: {mesh.Faces.Count} polygons.";
    }
}

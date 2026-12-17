namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Applies a whole-mesh operation to every selected object as one undo step (for Object level).</summary>
public static class ObjectOps
{
    /// <summary>Returns the first failure message, or null when it worked for all objects.</summary>
    public static string? ApplyToSelected(PolyDocument document, string name, Func<PolyMesh, OpResult> run)
    {
        var changes = new List<(int, PolyMesh)>();
        string? failure = null;
        foreach (var o in document.SelectedObjects)
        {
            var result = run(o.Mesh);
            if (result.Success)
                changes.Add((o.Id, result.Mesh));
            else
                failure ??= result.Message;
        }
        if (changes.Count == 0)
            return failure ?? "Nothing is selected.";
        document.ReplaceMeshes(changes, name);
        return null;
    }
}

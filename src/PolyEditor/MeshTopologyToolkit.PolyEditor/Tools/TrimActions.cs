using MeshTopologyToolkit.EditablePoly;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>Runs Ultimate Trim operations on the selection: polygons at a polygon level, whole selected objects at Object level.</summary>
internal static class TrimActions
{
    public static TrimSheet DefaultSheet() => new(new[] { 8, 16, 32, 64, 128, 256, 448 }, 1024, 8, 5.0f);

    /// <summary>Runs the operation; returns a message when it could not run or failed, otherwise null.</summary>
    public static string? Run(PolyDocument document, OperationCaddy caddy, string name, Func<PolyMesh, IEnumerable<int>?, TrimSheet, SubSelection, OpResult> operation, bool giveTrimMaterial = true)
    {
        if (document.TrimSheet == null)
            document.SetTrimSheet(DefaultSheet());
        var sheet = document.TrimSheet!;
        int material = document.TrimMaterialId;

        OpResult Wrapped(PolyMesh mesh, IEnumerable<int>? faces, SubSelection selection)
        {
            var result = operation(mesh, faces, sheet, selection);
            if (!result.Success || !giveTrimMaterial || material < 1)
                return result;
            var corrected = result.Mesh.Faces.Select(f => f.Trim != null && f.MaterialId != material ? f.WithMaterial(material) : f).ToList();
            return result with { Mesh = new PolyMesh(result.Mesh.Positions, corrected) };
        }

        switch (document.Level)
        {
            case SubLevel.Object:
                return ObjectOps.ApplyToSelected(document, name, m => Wrapped(m, null, SubSelection.Empty));
            case SubLevel.Polygon:
            case SubLevel.Element:
                if (document.SubSelection.Faces.Count == 0)
                    return "Select polygons first.";
                caddy.Commit(name, (m, l, s) => Wrapped(m, s.Faces, s));
                return null;
            default:
                return "Switch to the Polygon level or leave the sub-object level.";
        }
    }
}

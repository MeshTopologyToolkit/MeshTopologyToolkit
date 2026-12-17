using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.PolyEditor.Tools;

/// <summary>The object being edited at a sub-object level and the vertices its sub-object selection affects.</summary>
internal sealed record SubObjectTarget(SceneObject Object, IReadOnlySet<int> Vertices)
{
    /// <summary>The target of the document, or null at Object level or when nothing is selected.</summary>
    public static SubObjectTarget? Of(PolyDocument document)
    {
        if (document.Level == SubLevel.Object || document.EditObject is not { } o)
            return null;
        var vertices = SubSelectionOps.VerticesOf(document.Level, document.SubSelection, o.Mesh);
        return vertices.Count == 0 ? null : new SubObjectTarget(o, vertices);
    }

    public Vector3 ToWorld(int vertex) => Vector3.Transform(Object.Mesh.Positions[vertex], Object.LocalToWorld);

    /// <summary>The average world position of the affected vertices.</summary>
    public Vector3 WorldCenter => Vertices.Aggregate(Vector3.Zero, (sum, v) => sum + ToWorld(v)) / Vertices.Count;
}

using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The mutable form of a <see cref="PolyMesh"/>, used to build or change one.</summary>
public sealed class PolyMeshBuilder
{
    public PolyMeshBuilder()
    {
    }

    public PolyMeshBuilder(PolyMesh mesh)
    {
        Positions.AddRange(mesh.Positions);
        Faces.AddRange(mesh.Faces);
    }

    public List<Vector3> Positions { get; } = new();

    public List<PolyFace> Faces { get; } = new();

    public int AddVertex(Vector3 position)
    {
        Positions.Add(position);
        return Positions.Count - 1;
    }

    public int AddFace(IReadOnlyList<int> vertices, IReadOnlyList<Vector2>? uv = null, int materialId = 1, uint smoothingGroups = 0)
    {
        Faces.Add(new PolyFace(vertices, uv, materialId, smoothingGroups));
        return Faces.Count - 1;
    }

    public PolyMesh ToMesh() => new(Positions, Faces);
}

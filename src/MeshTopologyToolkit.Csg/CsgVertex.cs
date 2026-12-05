namespace MeshTopologyToolkit.Csg;

/// <summary>
/// Polygon vertex: a double precision position and an index into the attribute pool.
/// </summary>
internal readonly struct CsgVertex
{
    public readonly Vector3d Position;
    public readonly int Index;

    public CsgVertex(Vector3d position, int index)
    {
        Position = position;
        Index = index;
    }
}

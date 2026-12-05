namespace MeshTopologyToolkit.Csg;

/// <summary>
/// Options of CSG operations.
/// </summary>
public class CsgOptions
{
    /// <summary>
    /// Distance from a plane below which a point is considered to lie on the plane,
    /// relative to the largest dimension of the meshes (the default is 1e-5 of their size).
    /// </summary>
    public double Epsilon { get; set; } = 1e-5;

    /// <summary>
    /// Run <see cref="MeshTopologyToolkit.Operators.MergeCoplanarTrianglesOperator"/> on the result to remove fragmentation caused by BSP splits.
    /// </summary>
    public bool MergeCoplanarTriangles { get; set; }
}

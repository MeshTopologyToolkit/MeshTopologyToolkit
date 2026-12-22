using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Normals as smoothing groups define them.</summary>
public static class Shading
{
    /// <summary>
    /// One unit normal per corner of every face. A corner takes the area-weighted average of the normals of the faces around its vertex that
    /// share a smoothing group bit with its face; a face without smoothing groups is flat.
    /// </summary>
    public static Vector3[][] CornerNormals(PolyMesh mesh) =>
        AutoSmoothing.CornerNormals(mesh.Topology.Adjacency, (face, other) => (mesh.Faces[face].SmoothingGroups & mesh.Faces[other].SmoothingGroups) != 0);
}

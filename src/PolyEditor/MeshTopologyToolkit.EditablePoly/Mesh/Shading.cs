using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Normals as smoothing groups define them.</summary>
public static class Shading
{
    /// <summary>
    /// One unit normal per corner of every face. A corner takes the area-weighted average of the normals of the faces around its vertex that
    /// share a smoothing group bit with its face; a face without smoothing groups is flat.
    /// </summary>
    public static Vector3[][] CornerNormals(PolyMesh mesh)
    {
        var topology = mesh.Topology;
        var result = new Vector3[mesh.Faces.Count][];
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            var normals = new Vector3[face.Count];
            var flat = topology.FaceNormal(f);
            for (int c = 0; c < face.Count; ++c)
            {
                if (face.SmoothingGroups == 0)
                {
                    normals[c] = flat;
                    continue;
                }
                var sum = Vector3.Zero;
                foreach (var other in topology.FacesOfVertex(face.Vertices[c]))
                    if ((mesh.Faces[other].SmoothingGroups & face.SmoothingGroups) != 0)
                        sum += topology.FaceNormalVector(other);
                float length = sum.Length();
                normals[c] = length > 1e-12f ? sum / length : flat;
            }
            result[f] = normals;
        }
        return result;
    }
}

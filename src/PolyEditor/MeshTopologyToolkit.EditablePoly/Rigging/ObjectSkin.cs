namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// The skin weights of one object: four bone IDs and four weights for each vertex of its <see cref="PolyMesh"/>.
/// They stay valid while the topology is unchanged (moving vertices is fine); a topology edit makes the skin stale.
/// </summary>
public sealed class ObjectSkin
{
    public const int Influences = 4;

    public ObjectSkin(int[] joints, float[] weights, int topologyHash)
    {
        if (joints.Length != weights.Length || joints.Length % Influences != 0)
            throw new ArgumentException("Joints and weights must have four entries per vertex.");
        Joints = joints;
        Weights = weights;
        TopologyHash = topologyHash;
    }

    /// <summary>Bone IDs, four per vertex.</summary>
    public int[] Joints { get; }

    /// <summary>Weights, four per vertex (zero for unused influences).</summary>
    public float[] Weights { get; }

    public int VertexCount => Joints.Length / Influences;

    public int TopologyHash { get; }

    /// <summary>A hash of the vertex count and the vertex lists of the polygons: it changes when the topology does, not when vertices move.</summary>
    public static int HashOf(PolyMesh mesh)
    {
        var hash = new HashCode();
        hash.Add(mesh.Positions.Count);
        hash.Add(mesh.Faces.Count);
        foreach (var face in mesh.Faces)
            foreach (var v in face.Vertices)
                hash.Add(v);
        return hash.ToHashCode();
    }

    public bool IsStale(PolyMesh mesh) => VertexCount != mesh.Positions.Count || TopologyHash != HashOf(mesh);

    public ObjectSkin With(int[] joints, float[] weights) => new(joints, weights, TopologyHash);
}

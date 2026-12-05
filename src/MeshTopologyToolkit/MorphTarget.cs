using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// A named deformation of a mesh: per-vertex offsets that are added, scaled by a weight, to the positions (and normals) of the mesh.
    /// The deltas are aligned element for element with the mesh's <see cref="MeshAttributeKey.Position"/> and <see cref="MeshAttributeKey.Normal"/> attributes
    /// (for a <see cref="UnifiedIndexedMesh"/> that is one delta per vertex).
    /// </summary>
    public sealed class MorphTarget
    {
        public MorphTarget(string? name = null)
        {
            Name = name;
        }

        public string? Name { get; set; }

        /// <summary>Position offsets, in the units of the mesh. Null when the target does not move positions.</summary>
        public IMeshVertexAttribute<Vector3>? PositionDeltas { get; set; }

        /// <summary>Normal offsets (not normalised). Null when the target does not change normals.</summary>
        public IMeshVertexAttribute<Vector3>? NormalDeltas { get; set; }

        public MorphTarget DeepCopy()
        {
            return new MorphTarget(Name)
            {
                PositionDeltas = PositionDeltas?.DeepCopy(),
                NormalDeltas = NormalDeltas?.DeepCopy(),
            };
        }

        public override string ToString() => Name != null ? $"Morph target \"{Name}\"" : "Morph target";
    }
}

using System;
using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>Applies morph targets to a mesh on the CPU.</summary>
    public static class MorphBlender
    {
        /// <summary>
        /// Writes the deformed positions (and normals) of a mesh: <c>base + sum(weight[i] * target[i].delta)</c>. Targets without a weight and weights of zero are skipped;
        /// the blended normals are normalised.
        /// </summary>
        /// <param name="mesh">The mesh with its <see cref="IMesh.MorphTargets"/>.</param>
        /// <param name="weights">One weight per target.</param>
        /// <param name="positions">Receives one position per vertex. Must be as long as the position attribute.</param>
        /// <param name="normals">Receives one normal per vertex, or is empty to skip normals.</param>
        public static void Blend(UnifiedIndexedMesh mesh, ReadOnlySpan<float> weights, Span<Vector3> positions, Span<Vector3> normals)
        {
            if (!mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var basePositions))
                throw new InvalidOperationException("The mesh has no positions.");
            if (positions.Length < basePositions.Count)
                throw new ArgumentException("Not enough room for the positions.", nameof(positions));

            for (int i = 0; i < basePositions.Count; ++i)
                positions[i] = basePositions[i];

            IMeshVertexAttribute<Vector3>? baseNormals = null;
            bool blendNormals = normals.Length > 0 && mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out baseNormals);
            if (blendNormals)
            {
                if (normals.Length < baseNormals!.Count)
                    throw new ArgumentException("Not enough room for the normals.", nameof(normals));
                for (int i = 0; i < baseNormals.Count; ++i)
                    normals[i] = baseNormals[i];
            }

            bool changedNormals = false;
            int count = Math.Min(weights.Length, mesh.MorphTargets.Count);
            for (int t = 0; t < count; ++t)
            {
                float weight = weights[t];
                if (weight == 0f)
                    continue;
                var target = mesh.MorphTargets[t];

                var positionDeltas = target.PositionDeltas;
                if (positionDeltas != null)
                {
                    int n = Math.Min(positionDeltas.Count, basePositions.Count);
                    for (int i = 0; i < n; ++i)
                        positions[i] += positionDeltas[i] * weight;
                }

                var normalDeltas = target.NormalDeltas;
                if (blendNormals && normalDeltas != null)
                {
                    int n = Math.Min(normalDeltas.Count, baseNormals!.Count);
                    for (int i = 0; i < n; ++i)
                        normals[i] += normalDeltas[i] * weight;
                    changedNormals = true;
                }
            }

            if (changedNormals)
            {
                for (int i = 0; i < baseNormals!.Count; ++i)
                    normals[i] = normals[i].NormalizedOrDefault(Vector3.UnitY);
            }
        }
    }
}

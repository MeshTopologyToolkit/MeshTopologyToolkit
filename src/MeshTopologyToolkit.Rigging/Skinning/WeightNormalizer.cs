namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// Makes every vertex's four skin weights sum to 1.
/// <para>
/// Deviation from the original: the TS code added <c>(1 - sum) / 3</c> to each non-zero slot, which only gives a sum of 1
/// when exactly three slots are non-zero. Here the non-zero slots are scaled proportionally instead, and a vertex whose
/// weights are all zero falls back to full weight on its first slot.
/// </para>
/// </summary>
public sealed class WeightNormalizer
{
    public const float Epsilon = 1e-4f;

    private readonly int _vertexCount;

    public WeightNormalizer(SkinGeometry geometry) : this(geometry.VertexCount) { }

    public WeightNormalizer(int vertexCount) => _vertexCount = vertexCount;

    /// <summary>Indices of vertices whose weights do not sum to 1 (within 1e-4).</summary>
    public List<int> FindVerticesWithIncorrectWeightSum(float[] skinWeights)
    {
        var result = new List<int>();
        for (int i = 0; i < _vertexCount; ++i)
        {
            int o = i * 4;
            float sum = skinWeights[o] + skinWeights[o + 1] + skinWeights[o + 2] + skinWeights[o + 3];
            if (MathF.Abs(sum - 1f) > Epsilon)
                result.Add(i);
        }
        return result;
    }

    public void NormalizeWeights(float[] skinWeights)
    {
        foreach (var vertex in FindVerticesWithIncorrectWeightSum(skinWeights))
        {
            int o = vertex * 4;
            float sum = skinWeights[o] + skinWeights[o + 1] + skinWeights[o + 2] + skinWeights[o + 3];
            if (sum > 0f)
            {
                for (int i = 0; i < 4; ++i)
                    skinWeights[o + i] /= sum;
            }
            else
            {
                skinWeights[o] = 1f;
            }
        }
    }
}

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// Post-processing for "chibi" style characters whose large heads get weighted to arm bones: vertices above a height
/// threshold that are owned by arm/hand bones are moved to the head bone.
/// </summary>
public sealed class HeadWeightCorrector
{
    private static readonly string[] HeadBoneNames = { "DEF-head", "head", "Head", "HEAD" };

    private static readonly string[] ArmBoneKeywords =
    {
        "arm", "shoulder", "hand", "finger", "thumb", "elbow", "forearm", "upperarm",
        "thumb", "index", "middle", "ring", "pinky",
    };

    private readonly SkinGeometry _geometry;
    private readonly IReadOnlyList<Node> _bones;
    private readonly float _planeHeight;

    public HeadWeightCorrector(SkinGeometry geometry, IReadOnlyList<Node> bones, float previewPlaneHeight)
    {
        _geometry = geometry;
        _bones = bones;
        _planeHeight = previewPlaneHeight;
    }

    /// <summary>Applies the correction to the 4-per-vertex index and weight arrays. Does nothing if there is no head or no arm bone.</summary>
    public void ApplyHeadWeightCorrection(int[] skinIndices, float[] skinWeights)
    {
        int head = FindHeadBoneIndex();
        if (head == -1)
            return;

        var arms = FindArmBoneIndices();
        if (arms.Count == 0)
            return;

        CorrectVertexWeights(skinIndices, skinWeights, head, arms);
    }

    private int FindHeadBoneIndex()
    {
        for (int i = 0; i < _bones.Count; ++i)
        {
            var name = _bones[i].Name ?? string.Empty;
            if (Array.IndexOf(HeadBoneNames, name) >= 0)
                return i;

            var lower = name.ToLowerInvariant();
            foreach (var headName in HeadBoneNames)
                if (lower.Contains(headName.ToLowerInvariant()))
                    return i;
        }
        return -1;
    }

    private HashSet<int> FindArmBoneIndices()
    {
        var result = new HashSet<int>();
        for (int i = 0; i < _bones.Count; ++i)
        {
            var name = (_bones[i].Name ?? string.Empty).ToLowerInvariant();
            foreach (var keyword in ArmBoneKeywords)
            {
                if (name.Contains(keyword))
                {
                    result.Add(i);
                    break;
                }
            }
        }
        return result;
    }

    private void CorrectVertexWeights(int[] skinIndices, float[] skinWeights, int head, HashSet<int> arms)
    {
        for (int v = 0; v < _geometry.VertexCount; ++v)
        {
            if (_geometry.Positions[v].Y <= _planeHeight)
                continue;

            int o = v * 4;

            // Primarily on an arm bone: reassign to the head with 100% weight.
            if (arms.Contains(skinIndices[o]) && skinWeights[o] > 0.5f)
            {
                skinIndices[o] = head;
                skinIndices[o + 1] = 0;
                skinIndices[o + 2] = 0;
                skinIndices[o + 3] = 0;
                skinWeights[o] = 1f;
                skinWeights[o + 1] = 0f;
                skinWeights[o + 2] = 0f;
                skinWeights[o + 3] = 0f;
                continue;
            }

            // Any arm slot with significant influence is swapped to the head, or merged into an existing head slot.
            for (int j = 0; j < 4; ++j)
            {
                int bone = skinIndices[o + j];
                float weight = skinWeights[o + j];
                if (!arms.Contains(bone) || weight <= 0.3f)
                    continue;

                int headSlot = -1;
                for (int k = 0; k < 4; ++k)
                {
                    if (skinIndices[o + k] == head)
                    {
                        headSlot = k;
                        break;
                    }
                }

                if (headSlot == -1)
                {
                    skinIndices[o + j] = head; // keep the same weight for a smooth transition
                }
                else
                {
                    skinWeights[o + headSlot] += weight;
                    skinWeights[o + j] = 0f;
                    skinIndices[o + j] = 0;
                }
            }

            // Renormalise, since the weights may have changed.
            float total = skinWeights[o] + skinWeights[o + 1] + skinWeights[o + 2] + skinWeights[o + 3];
            if (total > 0f)
            {
                for (int k = 0; k < 4; ++k)
                    skinWeights[o + k] /= total;
            }
        }
    }
}

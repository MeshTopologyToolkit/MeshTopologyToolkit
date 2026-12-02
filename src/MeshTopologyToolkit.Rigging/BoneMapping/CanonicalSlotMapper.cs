namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Matches two skeletons by canonical joint slot rather than by bone name. Chains of unequal length (a 4-bone spine
/// against Mesh2Motion's 3, a 3-segment finger against its 4) are paired instead of dropped.
/// </summary>
public static class CanonicalSlotMapper
{
    /// <param name="sourceBones">Mesh2Motion skeleton metadata.</param>
    /// <param name="targetBones">The other skeleton's metadata.</param>
    /// <param name="existingMappings">Mappings already made; bones used on either side are left out of the chain pairing.</param>
    /// <returns>Target bone name -> source bone name, including the existing ones.</returns>
    public static OrderedMap<string, string> MapBones(
        IReadOnlyList<BoneMetadata> sourceBones,
        IReadOnlyList<BoneMetadata> targetBones,
        OrderedMap<string, string>? existingMappings = null)
    {
        var mappings = new OrderedMap<string, string>(existingMappings ?? new OrderedMap<string, string>());
        var usedSourceNames = new HashSet<string>(mappings.Values);

        var sourceGroups = GroupBySlot(sourceBones.Where(b => !usedSourceNames.Contains(b.Name)));
        var targetGroups = GroupBySlot(targetBones.Where(b => !mappings.ContainsKey(b.Name)));

        foreach (var (groupKey, targetGroup) in targetGroups)
        {
            if (!sourceGroups.TryGetValue(groupKey, out var sourceGroup) || sourceGroup.Count == 0)
                continue;

            var pairs = PairChains(sourceGroup.Count, targetGroup.Count, targetGroup[0].Slot);
            foreach (var (sourceIndex, targetIndex) in pairs)
                mappings[targetGroup[targetIndex].Name] = sourceGroup[sourceIndex].Name;
        }

        return mappings;
    }

    /// <summary>Bucket bones by "slot|side" and order each bucket from the root outward. Unknown slots are dropped on purpose.</summary>
    private static OrderedMap<string, List<BoneMetadata>> GroupBySlot(IEnumerable<BoneMetadata> bones)
    {
        var groups = new OrderedMap<string, List<BoneMetadata>>();

        foreach (var bone in bones)
        {
            if (bone.Slot == BoneSlot.Unknown)
                continue;
            var key = bone.Slot.ToValue() + "|" + bone.Side.ToValue();
            if (!groups.TryGetValue(key, out var group))
                groups[key] = group = new List<BoneMetadata>();
            group.Add(bone);
        }

        foreach (var group in groups.Values)
            group.StableSort((a, b) => a.SlotOrdinal.CompareTo(b.SlotOrdinal));

        return groups;
    }

    /// <summary>
    /// Decide which source chain link drives which target chain link, as (sourceIndex, targetIndex) pairs.
    /// Spine/tail/wing chains are spread evenly; limbs and fingers align from the root and leave extra tip segments unmapped.
    /// </summary>
    private static List<(int Source, int Target)> PairChains(int sourceCount, int targetCount, BoneSlot slot)
    {
        int pairCount = System.Math.Min(sourceCount, targetCount);
        var pairs = new List<(int, int)>();

        if (pairCount == 0)
            return pairs;

        if (pairCount == 1)
        {
            pairs.Add((0, 0));
            return pairs;
        }

        if (BoneSlotVocabulary.IsProportionalChainSlot(slot))
        {
            for (int k = 0; k < pairCount; k++)
            {
                double ratio = (double)k / (pairCount - 1);
                // JS Math.round rounds half up; Math.Round would round half to even
                pairs.Add(((int)System.Math.Floor(ratio * (sourceCount - 1) + 0.5), (int)System.Math.Floor(ratio * (targetCount - 1) + 0.5)));
            }
            return pairs;
        }

        for (int k = 0; k < pairCount; k++)
            pairs.Add((k, k));

        return pairs;
    }
}

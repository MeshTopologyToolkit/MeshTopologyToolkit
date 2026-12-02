namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Name-based matching, run either side of <see cref="CanonicalSlotMapper"/>.
/// The exact pass runs BEFORE the slot pass (two rigs literally agreeing on a name is never overridden by inference);
/// the loose pass runs AFTER it, to catch bones whose anatomy the vocabulary has no word for.
/// </summary>
public static class BoneCategoryMapper
{
    /// <summary>Match target bones to source bones with the exact same name. Returns the existing mappings plus what this pass added.</summary>
    public static OrderedMap<string, string> MatchExactNames(
        IReadOnlyList<BoneMetadata> sourceBones, IReadOnlyList<BoneMetadata> targetBones, OrderedMap<string, string> existingMappings)
        => Match(sourceBones, targetBones, existingMappings, (s, t) => s.Name == t.Name);

    /// <summary>
    /// Match remaining target bones by normalized name, only across compatible sides so a left bone is never handed
    /// a right bone's animation. Returns the existing mappings plus what this pass added.
    /// </summary>
    public static OrderedMap<string, string> MatchLooseNames(
        IReadOnlyList<BoneMetadata> sourceBones, IReadOnlyList<BoneMetadata> targetBones, OrderedMap<string, string> existingMappings)
        => Match(sourceBones, targetBones, existingMappings,
            (s, t) => s.NormalizedName == t.NormalizedName && SidesCompatible(s.Side, t.Side));

    private static OrderedMap<string, string> Match(
        IReadOnlyList<BoneMetadata> sourceBones,
        IReadOnlyList<BoneMetadata> targetBones,
        OrderedMap<string, string> existingMappings,
        Func<BoneMetadata, BoneMetadata, bool> isMatch)
    {
        var mappings = new OrderedMap<string, string>(existingMappings);
        var usedSourceNames = new HashSet<string>(mappings.Values);

        foreach (var targetBone in targetBones)
        {
            if (mappings.ContainsKey(targetBone.Name))
                continue;

            var match = sourceBones.FirstOrDefault(s => !usedSourceNames.Contains(s.Name) && isMatch(s, targetBone));
            if (match != null)
            {
                mappings[targetBone.Name] = match.Name;
                usedSourceNames.Add(match.Name);
            }
        }

        return mappings;
    }

    private static bool SidesCompatible(BoneSide a, BoneSide b)
    {
        if (a == b) return true;
        // Unknown means the name carried no side marker, so it pairs with anything
        if (a == BoneSide.Unknown || b == BoneSide.Unknown) return true;
        // a midline bone must not be paired with a left or right one
        return false;
    }
}

namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>
/// Plain bone-mapping retargeting for non-human rigs or rigs identical to the source (the fallback branch of
/// AnimationRetargetService.retarget_animation_clip): every track is copied to each target bone that maps to its source bone
/// under the target bone's name. There is no rest-pose compensation.
/// </summary>
public static class TrackRenameRetargeter
{
    /// <summary>
    /// Copies tracks of <paramref name="source"/> onto the target bones that map to them.
    /// </summary>
    /// <param name="source">The animation to retarget.</param>
    /// <param name="targetToSource">Bone mapping of target bone name to source bone name (pairs in mapping order).</param>
    /// <param name="targetRoot">
    /// Optional target skeleton root (or scene); if given, the new tracks are bound to its nodes by name.
    /// </param>
    /// <returns>A new animation (the source is not modified). Tracks of unmapped source bones are dropped.</returns>
    public static Animation Retarget(Animation source, IEnumerable<KeyValuePair<string, string>> targetToSource, Node? targetRoot = null)
    {
        var mappings = targetToSource.ToList();
        var result = new Animation(source.Name);
        if (mappings.Count == 0)
        {
            // Nothing to retarget, so return a copy of the source (as the original does).
            foreach (var track in source.Tracks)
                result.Tracks.Add(CopyTrack(track, track.NodeName));
            return result;
        }

        var reverse = ReverseBoneMapping(mappings);
        foreach (var track in source.Tracks)
        {
            var name = track.NodeName;
            if (name == null || !reverse.TryGetValue(name, out var targets))
                continue; // unmapped bones are skipped

            // A source bone may drive several target bones.
            foreach (var target in targets)
                result.Tracks.Add(CopyTrack(track, target));
        }

        if (targetRoot != null)
            result.Bind(targetRoot);
        return result;
    }

    private static AnimationTrack CopyTrack(AnimationTrack track, string? targetName)
    {
        return new AnimationTrack(null, targetName)
        {
            Translation = track.Translation?.Map(v => v),
            Rotation = track.Rotation?.Map(q => q),
            Scale = track.Scale?.Map(v => v),
        };
    }

    /// <summary>Reverses a target-to-source mapping into source bone name to the target bone names that use it (one to many, in mapping order).</summary>
    public static Dictionary<string, List<string>> ReverseBoneMapping(IEnumerable<KeyValuePair<string, string>> targetToSource)
    {
        var reverse = new Dictionary<string, List<string>>();
        foreach (var pair in targetToSource)
        {
            if (!reverse.TryGetValue(pair.Value, out var list))
                reverse[pair.Value] = list = new List<string>();
            list.Add(pair.Key);
        }
        return reverse;
    }

    /// <summary>Reverses a mapping for one to one use: source bone name to target bone name. The first mapping wins.</summary>
    public static Dictionary<string, string> ReverseBoneMappingOneToOne(IEnumerable<KeyValuePair<string, string>> targetToSource)
    {
        var reverse = new Dictionary<string, string>();
        foreach (var pair in targetToSource)
            reverse.TryAdd(pair.Value, pair.Key);
        return reverse;
    }

    /// <summary>True when every bone of the target skeleton also exists, by name, in the source (so no bone mapping is needed).</summary>
    public static bool AreBoneNamesIdentical(Node sourceRoot, Node targetRoot)
    {
        var sourceNames = new HashSet<string>(
            Skeletons.BoneUtilities.BoneListFromHierarchy(sourceRoot).Select(_ => _.Name ?? string.Empty));
        return Skeletons.BoneUtilities.BoneListFromHierarchy(targetRoot).All(_ => sourceNames.Contains(_.Name ?? string.Empty));
    }
}

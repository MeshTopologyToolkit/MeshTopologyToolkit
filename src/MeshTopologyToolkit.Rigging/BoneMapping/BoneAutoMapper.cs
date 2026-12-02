using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Automatic bone mapping between a Mesh2Motion skeleton (source) and another rig (target).
/// Rigs matching a known template (Mixamo, Rigify) use that template's table; everything else goes through canonical
/// slot resolution (exact names, then (joint, side, position-in-chain), then loose names).
/// All results are target bone name -> source bone name, in insertion order. Stateless, so it works in either animation direction.
/// </summary>
public static class BoneAutoMapper
{
    /// <summary>Work out which known template, if any, the target rig follows.</summary>
    public static TargetBoneMappingType DetectMappingType(IEnumerable<string> sourceBoneNames, IEnumerable<string> targetBoneNames)
    {
        var source = sourceBoneNames.ToList();
        var target = targetBoneNames.ToList();

        if (MixamoMapper.IsTargetValidSkeleton(target))
            return TargetBoneMappingType.Mixamo;
        if (RigifyMapper.IsTargetValidSkeleton(target))
            return TargetBoneMappingType.Rigify;
        if (Mesh2MotionMapper.IsSourceBonesSameAsTarget(source, target))
            return TargetBoneMappingType.Mesh2Motion;
        return TargetBoneMappingType.Custom;
    }

    /// <summary>Detects the mapping type from two bone hierarchies (root bone of each, e.g. "root", not the "Armature" parent).</summary>
    public static TargetBoneMappingType DetectMappingType(Node sourceRoot, Node targetRoot)
        => DetectMappingType(NamesOf(sourceRoot), NamesOf(targetRoot));

    /// <summary>Map Mesh2Motion bones to another rig's bones given plain (name, parent) records.</summary>
    public static OrderedMap<string, string> MapBones(
        IReadOnlyList<RawBoneRecord> sourceBones, IReadOnlyList<RawBoneRecord> targetBones, TargetBoneMappingType mappingType)
    {
        var sourceMeta = BoneChainResolver.BuildMetadata(sourceBones);
        var targetMeta = BoneChainResolver.BuildMetadata(targetBones);

        if (mappingType == TargetBoneMappingType.Mixamo)
            return MixamoMapper.MapMixamoBones(sourceMeta, targetMeta);
        if (mappingType == TargetBoneMappingType.Rigify)
            return RigifyMapper.MapRigifyBones(sourceMeta, targetMeta);
        return MapByCanonicalSlots(sourceMeta, targetMeta);
    }

    /// <summary>Map two bone hierarchies (root bone of each). The mapping type is detected when not supplied.</summary>
    public static OrderedMap<string, string> MapBones(Node sourceRoot, Node targetRoot, TargetBoneMappingType? mappingType = null)
    {
        var type = mappingType ?? DetectMappingType(sourceRoot, targetRoot);
        return MapBones(RecordsOf(sourceRoot), RecordsOf(targetRoot), type);
    }

    /// <summary>
    /// Map an arbitrarily named rig in three passes: exact names, canonical slots, then loose names. Each pass carries
    /// the accumulated map forward, so a source bone claimed by one pass is never handed out again.
    /// </summary>
    public static OrderedMap<string, string> MapByCanonicalSlots(IReadOnlyList<BoneMetadata> sourceMeta, IReadOnlyList<BoneMetadata> targetMeta)
    {
        var exact = BoneCategoryMapper.MatchExactNames(sourceMeta, targetMeta, new OrderedMap<string, string>());
        var slot = CanonicalSlotMapper.MapBones(sourceMeta, targetMeta, exact);
        return BoneCategoryMapper.MatchLooseNames(sourceMeta, targetMeta, slot);
    }

    private static List<string> NamesOf(Node root) => BoneUtilities.BoneListFromHierarchy(root).Select(n => n.Name ?? string.Empty).ToList();

    private static List<RawBoneRecord> RecordsOf(Node root)
        => BoneUtilities.BoneListFromHierarchy(root).Select(n => new RawBoneRecord(n.Name ?? string.Empty, n.Parent?.Name)).ToList();
}

namespace MeshTopologyToolkit.Rigging.BoneMapping;

public static class Mesh2MotionMapper
{
    /// <summary>True if every source (Mesh2Motion) bone name also occurs in the target skeleton.</summary>
    public static bool IsSourceBonesSameAsTarget(IEnumerable<string> sourceBoneNames, IEnumerable<string> targetBoneNames)
    {
        var target = new HashSet<string>(targetBoneNames);
        return sourceBoneNames.All(target.Contains);
    }
}

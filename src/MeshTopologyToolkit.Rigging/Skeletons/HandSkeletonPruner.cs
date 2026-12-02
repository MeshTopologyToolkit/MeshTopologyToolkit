namespace MeshTopologyToolkit.Rigging.Skeletons;

public enum HandSkeletonType
{
    AllFingers,
    ThumbAndIndex,
    SimplifiedHand,
    SingleBone,
}

/// <summary>Removes finger bones from a skeleton to simplify hands (ported from HandHelper.ts).</summary>
public static class HandSkeletonPruner
{
    private static readonly string[] HandPatterns = { "hand", "finger", "thumb", "index", "middle", "ring", "pinky" };

    /// <summary>Detaches the finger bones (with their subtrees) that the chosen hand type does not keep. The palm ("hand") bones are always kept.</summary>
    public static void Prune(Node armature, HandSkeletonType handType)
    {
        if (handType == HandSkeletonType.AllFingers)
            return;

        var toRemove = new List<Node>();
        foreach (var bone in armature.VisitAllChildren().Where(NodeSpace.IsBone))
        {
            var name = (bone.Name ?? string.Empty).ToLowerInvariant();
            if (!IsHandBone(name) || IsPalmBone(name))
                continue;

            switch (handType)
            {
                case HandSkeletonType.ThumbAndIndex:
                    // The original keeps thumb and *middle* finger (despite the name) and drops leaf bones.
                    if (!name.Contains("thumb") && !name.Contains("middle"))
                        toRemove.Add(bone);
                    if (IsEndTipBone(name))
                        toRemove.Add(bone);
                    break;
                case HandSkeletonType.SimplifiedHand:
                    if (IsEndTipBone(name))
                        toRemove.Add(bone);
                    break;
                case HandSkeletonType.SingleBone:
                    if (!name.Contains("middle"))
                    {
                        toRemove.Add(bone);
                        break;
                    }
                    if (IsEndTipBone(name) || name.Contains("03") || name.Contains("04") || name.Contains("02"))
                        toRemove.Add(bone);
                    break;
            }
        }

        foreach (var bone in toRemove)
        {
            if (bone.Parent != null)
                bone.Detach();
        }
    }

    private static bool IsHandBone(string name) => HandPatterns.Any(name.Contains);
    private static bool IsPalmBone(string name) => name.Contains("hand");
    private static bool IsEndTipBone(string name) => name.Contains("leaf");
}

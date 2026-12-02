namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>Bone categories that determine smoothing behaviour.</summary>
public enum BoneCategory
{
    /// <summary>Spine, chest, neck: gets wider multi-ring smoothing.</summary>
    Torso,
    /// <summary>Arms, legs, head: gets directional child-only smoothing.</summary>
    Limb,
    /// <summary>Hands, feet, fingers, toes: no smoothing (stay rigid).</summary>
    Extremity,
    /// <summary>The rig driver above every anatomical bone; deforms nothing itself.</summary>
    Root,
    /// <summary>Unclassified: default smoothing.</summary>
    Other,
}

/// <summary>Classifies bones by name keywords (ported from BoneClassifier.ts; keywords are matched as substrings, in order).</summary>
public sealed class BoneClassifier
{
    private static readonly string[] ExtremityKeywords =
    {
        "hand", "foot", "feet", "toe", "ball",
        "thumb", "index", "middle", "ring", "pinky", "finger", "teeth",
        "eye", "tongue", "wing", "feather", "leaf", "ear", "horn",
    };

    private static readonly string[] LimbKeywords =
    {
        "arm", "upperarm", "lowerarm", "forearm", "elbow", "wrist", "nose",
        "shoulder", "clavicle", "ankle", "fin", "head", "chin", "jaw", "mouth",
        "thigh", "calf", "shin", "knee", "leg", "upleg", "lowleg", "neck", "humerus",
    };

    // Tails and feathers are not technically torso, but get more smoothing since they are not as rigid.
    private static readonly string[] TorsoKeywords =
    {
        "spine", "chest", "hips", "pelvis", "torso", "abdomen", "body",
        "tail", "stomach", "collar", "scapula", "ribcage",
    };

    private readonly BoneCategory[] _categories;

    public BoneClassifier(IReadOnlyList<Node> bones)
    {
        var boneSet = new HashSet<Node>(bones);
        _categories = new BoneCategory[bones.Count];
        for (int i = 0; i < bones.Count; ++i)
            _categories[i] = Classify(bones[i], boneSet);
    }

    public BoneCategory GetCategory(int boneIndex)
        => boneIndex >= 0 && boneIndex < _categories.Length ? _categories[boneIndex] : BoneCategory.Other;

    /// <summary>True when either side is a limb bone (smoothing then flows toward the child only).</summary>
    public bool IsLimbBoundary(int boneIndexA, int boneIndexB)
        => GetCategory(boneIndexA) == BoneCategory.Limb || GetCategory(boneIndexB) == BoneCategory.Limb;

    /// <summary>True when both sides are extremities (hand/finger, finger/finger, foot/toe): no smoothing.</summary>
    public bool IsExtremityBoundary(int boneIndexA, int boneIndexB)
        => GetCategory(boneIndexA) == BoneCategory.Extremity && GetCategory(boneIndexB) == BoneCategory.Extremity;

    /// <summary>True when at least one side is torso and neither is an extremity.</summary>
    public bool IsTorsoBoundary(int boneIndexA, int boneIndexB)
    {
        var a = GetCategory(boneIndexA);
        var b = GetCategory(boneIndexB);
        return (a == BoneCategory.Torso || b == BoneCategory.Torso) && a != BoneCategory.Extremity && b != BoneCategory.Extremity;
    }

    private static BoneCategory Classify(Node bone, HashSet<Node> boneSet)
    {
        var name = (bone.Name ?? string.Empty).ToLowerInvariant();

        if (ContainsAny(name, ExtremityKeywords))
            return BoneCategory.Extremity;
        if (ContainsAny(name, LimbKeywords))
            return BoneCategory.Limb;
        if (ContainsAny(name, TorsoKeywords))
            return BoneCategory.Torso;

        // Root: nothing anatomical in the name and no bone above it. Checked last on purpose, so a rig
        // whose topmost bone IS a body part (hips as root, common on Mixamo) keeps its anatomical category.
        if (bone.Parent == null || !boneSet.Contains(bone.Parent))
            return BoneCategory.Root;

        return BoneCategory.Other;
    }

    private static bool ContainsAny(string name, string[] keywords)
    {
        foreach (var keyword in keywords)
            if (name.Contains(keyword))
                return true;
        return false;
    }
}

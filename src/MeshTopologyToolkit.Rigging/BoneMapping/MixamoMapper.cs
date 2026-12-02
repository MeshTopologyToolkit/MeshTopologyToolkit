namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Direct bone name mapping for Mixamo rigs.
/// Source: Mesh2Motion skeleton (hardcoded names). Target: Mixamo skeleton (usually, but not always, with a mixamorig prefix).
/// </summary>
public static class MixamoMapper
{
    /// <summary>Mesh2Motion bone name -> Mixamo bone name.</summary>
    private static readonly Dictionary<string, string> BoneMap = new Dictionary<string, string>
    {
        // Torso
        ["pelvis"] = "mixamorigHips",
        ["spine_01"] = "mixamorigSpine",
        ["spine_02"] = "mixamorigSpine1",
        ["spine_03"] = "mixamorigSpine2",
        ["neck_01"] = "mixamorigNeck",
        ["head"] = "mixamorigHead",
        ["head_leaf"] = "mixamorigHeadTop_End",

        // Left Arm
        ["clavicle_l"] = "mixamorigLeftShoulder",
        ["upperarm_l"] = "mixamorigLeftArm",
        ["lowerarm_l"] = "mixamorigLeftForeArm",
        ["hand_l"] = "mixamorigLeftHand",

        // Right Arm
        ["clavicle_r"] = "mixamorigRightShoulder",
        ["upperarm_r"] = "mixamorigRightArm",
        ["lowerarm_r"] = "mixamorigRightForeArm",
        ["hand_r"] = "mixamorigRightHand",

        // Left Leg
        ["thigh_l"] = "mixamorigLeftUpLeg",
        ["calf_l"] = "mixamorigLeftLeg",
        ["foot_l"] = "mixamorigLeftFoot",
        ["ball_l"] = "mixamorigLeftToeBase",
        ["ball_leaf_l"] = "mixamorigLeftToe_End",

        // Right Leg
        ["thigh_r"] = "mixamorigRightUpLeg",
        ["calf_r"] = "mixamorigRightLeg",
        ["foot_r"] = "mixamorigRightFoot",
        ["ball_r"] = "mixamorigRightToeBase",
        ["ball_leaf_r"] = "mixamorigRightToe_End",

        // Left Hand Fingers
        ["thumb_01_l"] = "mixamorigLeftHandThumb1",
        ["thumb_02_l"] = "mixamorigLeftHandThumb2",
        ["thumb_03_l"] = "mixamorigLeftHandThumb3",
        ["thumb_04_leaf_l"] = "mixamorigLeftHandThumb4",
        ["index_01_l"] = "mixamorigLeftHandIndex1",
        ["index_02_l"] = "mixamorigLeftHandIndex2",
        ["index_03_l"] = "mixamorigLeftHandIndex3",
        ["index_04_leaf_l"] = "mixamorigLeftHandIndex4",
        ["middle_01_l"] = "mixamorigLeftHandMiddle1",
        ["middle_02_l"] = "mixamorigLeftHandMiddle2",
        ["middle_03_l"] = "mixamorigLeftHandMiddle3",
        ["middle_04_leaf_l"] = "mixamorigLeftHandMiddle4",
        ["ring_01_l"] = "mixamorigLeftHandRing1",
        ["ring_02_l"] = "mixamorigLeftHandRing2",
        ["ring_03_l"] = "mixamorigLeftHandRing3",
        ["ring_04_leaf_l"] = "mixamorigLeftHandRing4",
        ["pinky_01_l"] = "mixamorigLeftHandPinky1",
        ["pinky_02_l"] = "mixamorigLeftHandPinky2",
        ["pinky_03_l"] = "mixamorigLeftHandPinky3",
        ["pinky_04_leaf_l"] = "mixamorigLeftHandPinky4",

        // Right Hand Fingers
        ["thumb_01_r"] = "mixamorigRightHandThumb1",
        ["thumb_02_r"] = "mixamorigRightHandThumb2",
        ["thumb_03_r"] = "mixamorigRightHandThumb3",
        ["thumb_04_leaf_r"] = "mixamorigRightHandThumb4",
        ["index_01_r"] = "mixamorigRightHandIndex1",
        ["index_02_r"] = "mixamorigRightHandIndex2",
        ["index_03_r"] = "mixamorigRightHandIndex3",
        ["index_04_leaf_r"] = "mixamorigRightHandIndex4",
        ["middle_01_r"] = "mixamorigRightHandMiddle1",
        ["middle_02_r"] = "mixamorigRightHandMiddle2",
        ["middle_03_r"] = "mixamorigRightHandMiddle3",
        ["middle_04_leaf_r"] = "mixamorigRightHandMiddle4",
        ["ring_01_r"] = "mixamorigRightHandRing1",
        ["ring_02_r"] = "mixamorigRightHandRing2",
        ["ring_03_r"] = "mixamorigRightHandRing3",
        ["ring_04_leaf_r"] = "mixamorigRightHandRing4",
        ["pinky_01_r"] = "mixamorigRightHandPinky1",
        ["pinky_02_r"] = "mixamorigRightHandPinky2",
        ["pinky_03_r"] = "mixamorigRightHandPinky3",
        ["pinky_04_leaf_r"] = "mixamorigRightHandPinky4",
    };

    /// <summary>
    /// The distinctive core of the Mixamo skeleton. Fingers are left out on purpose (plenty of exports strip them),
    /// and so is anything whose name a non-Mixamo rig might plausibly share.
    /// </summary>
    private static readonly string[] CoreBones =
    {
        "mixamorigHips", "mixamorigSpine", "mixamorigNeck", "mixamorigHead",
        "mixamorigLeftShoulder", "mixamorigLeftArm", "mixamorigLeftForeArm", "mixamorigLeftHand",
        "mixamorigRightShoulder", "mixamorigRightArm", "mixamorigRightForeArm", "mixamorigRightHand",
        "mixamorigLeftUpLeg", "mixamorigLeftLeg", "mixamorigLeftFoot",
        "mixamorigRightUpLeg", "mixamorigRightLeg", "mixamorigRightFoot",
    };

    /// <summary>Fraction of <see cref="CoreBones"/> a rig must carry before it is treated as Mixamo.</summary>
    private const double CoreMatchThreshold = 0.8;

    /// <summary>
    /// True if the skeleton is a Mixamo skeleton. The "mixamorig" prefix is definitive; several FBX -> glTF pipelines
    /// strip it, so otherwise the distinctive core names are scored.
    /// </summary>
    public static bool IsTargetValidSkeleton(IEnumerable<string> boneNames)
    {
        var names = boneNames.ToList();
        if (names.Any(n => n.ToLowerInvariant().Contains("mixamorig")))
            return true;

        var targetKeys = new HashSet<string>(names.Select(BoneNameTokenizer.NormalizedLookupKey));
        int matched = CoreBones.Count(core => targetKeys.Contains(BoneNameTokenizer.NormalizedLookupKey(core)));
        return (double)matched / CoreBones.Length >= CoreMatchThreshold;
    }

    /// <summary>The expected Mixamo bone name for a Mesh2Motion bone name, or null.</summary>
    public static string? MapSourceBoneNameToMixamo(string sourceBoneName)
        => BoneMap.TryGetValue(sourceBoneName, out var name) ? name : null;

    /// <summary>Map Mesh2Motion bones to Mixamo bones. Returns target bone name -> source bone name.</summary>
    public static OrderedMap<string, string> MapMixamoBones(IReadOnlyList<BoneMetadata> sourceBones, IReadOnlyList<BoneMetadata> targetBones)
    {
        var mappings = new OrderedMap<string, string>();

        // Look targets up by loose key so a rig whose export dropped the prefix or the colon still resolves.
        var targetByLooseKey = new Dictionary<string, BoneMetadata>();
        foreach (var targetBone in targetBones)
        {
            var key = BoneNameTokenizer.NormalizedLookupKey(targetBone.Name);
            if (!targetByLooseKey.ContainsKey(key))
                targetByLooseKey[key] = targetBone;
        }

        foreach (var sourceBone in sourceBones)
        {
            if (!BoneMap.TryGetValue(sourceBone.Name, out var expected))
                continue;
            if (targetByLooseKey.TryGetValue(BoneNameTokenizer.NormalizedLookupKey(expected), out var targetBone))
                mappings[targetBone.Name] = sourceBone.Name;
        }

        return mappings;
    }
}

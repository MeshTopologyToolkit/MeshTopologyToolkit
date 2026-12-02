namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>
/// Human bone chain tables for the swing-twist retargeter (ported from HumanChainConfig.ts).
/// A "config" maps a chain name (pelvis, spine, head, armL, ..., fingersPinkyR) to its ordered bone names;
/// an empty string marks a slot with no bone.
/// </summary>
public static class HumanChainConfig
{
    /// <summary>Master list of Mesh2Motion human bone names; always the source config retargeting starts from.</summary>
    public static IReadOnlyDictionary<string, string[]> Mesh2MotionConfig { get; } = new Dictionary<string, string[]>
    {
        ["pelvis"] = new[] { "pelvis" },
        ["spine"] = new[] { "spine_01", "spine_02", "spine_03" },
        ["head"] = new[] { "neck_01", "head" },
        ["armL"] = new[] { "upperarm_l", "lowerarm_l", "hand_l" },
        ["armR"] = new[] { "upperarm_r", "lowerarm_r", "hand_r" },
        ["legL"] = new[] { "thigh_l", "calf_l", "foot_l" },
        ["legR"] = new[] { "thigh_r", "calf_r", "foot_r" },
        ["fingersThumbL"] = new[] { "thumb_01_l", "thumb_02_l", "thumb_03_l", "thumb_04_leaf_l" },
        ["fingersThumbR"] = new[] { "thumb_01_r", "thumb_02_r", "thumb_03_r", "thumb_04_leaf_r" },
        ["fingersIndexL"] = new[] { "index_01_l", "index_02_l", "index_03_l", "index_04_leaf_l" },
        ["fingersIndexR"] = new[] { "index_01_r", "index_02_r", "index_03_r", "index_04_leaf_r" },
        ["fingersMiddleL"] = new[] { "middle_01_l", "middle_02_l", "middle_03_l", "middle_04_leaf_l" },
        ["fingersMiddleR"] = new[] { "middle_01_r", "middle_02_r", "middle_03_r", "middle_04_leaf_r" },
        ["fingersRingL"] = new[] { "ring_01_l", "ring_02_l", "ring_03_l", "ring_04_leaf_l" },
        ["fingersRingR"] = new[] { "ring_01_r", "ring_02_r", "ring_03_r", "ring_04_leaf_r" },
        ["fingersPinkyL"] = new[] { "pinky_01_l", "pinky_02_l", "pinky_03_l", "pinky_04_leaf_l" },
        ["fingersPinkyR"] = new[] { "pinky_01_r", "pinky_02_r", "pinky_03_r", "pinky_04_leaf_r" },
    };

    public static IReadOnlyDictionary<string, string[]> MixamoConfig { get; } = new Dictionary<string, string[]>
    {
        ["pelvis"] = new[] { "mixamorigHips" },
        ["spine"] = new[] { "mixamorigSpine", "mixamorigSpine1", "mixamorigSpine2" },
        ["head"] = new[] { "mixamorigNeck", "mixamorigHead" },
        ["armL"] = new[] { "mixamorigLeftArm", "mixamorigLeftForeArm", "mixamorigLeftHand" },
        ["armR"] = new[] { "mixamorigRightArm", "mixamorigRightForeArm", "mixamorigRightHand" },
        ["legL"] = new[] { "mixamorigLeftUpLeg", "mixamorigLeftLeg", "mixamorigLeftFoot" },
        ["legR"] = new[] { "mixamorigRightUpLeg", "mixamorigRightLeg", "mixamorigRightFoot" },
        ["fingersThumbL"] = new[] { "mixamorigLeftHandThumb1", "mixamorigLeftHandThumb2", "mixamorigLeftHandThumb3", "mixamorigLeftHandThumb4" },
        ["fingersThumbR"] = new[] { "mixamorigRightHandThumb1", "mixamorigRightHandThumb2", "mixamorigRightHandThumb3", "mixamorigRightHandThumb4" },
        ["fingersIndexL"] = new[] { "mixamorigLeftHandIndex1", "mixamorigLeftHandIndex2", "mixamorigLeftHandIndex3", "mixamorigLeftHandIndex4" },
        ["fingersIndexR"] = new[] { "mixamorigRightHandIndex1", "mixamorigRightHandIndex2", "mixamorigRightHandIndex3", "mixamorigRightHandIndex4" },
        ["fingersMiddleL"] = new[] { "mixamorigLeftHandMiddle1", "mixamorigLeftHandMiddle2", "mixamorigLeftHandMiddle3", "mixamorigLeftHandMiddle4" },
        ["fingersMiddleR"] = new[] { "mixamorigRightHandMiddle1", "mixamorigRightHandMiddle2", "mixamorigRightHandMiddle3", "mixamorigRightHandMiddle4" },
        ["fingersRingL"] = new[] { "mixamorigLeftHandRing1", "mixamorigLeftHandRing2", "mixamorigLeftHandRing3", "mixamorigLeftHandRing4" },
        ["fingersRingR"] = new[] { "mixamorigRightHandRing1", "mixamorigRightHandRing2", "mixamorigRightHandRing3", "mixamorigRightHandRing4" },
        ["fingersPinkyL"] = new[] { "mixamorigLeftHandPinky1", "mixamorigLeftHandPinky2", "mixamorigLeftHandPinky3", "mixamorigLeftHandPinky4" },
        ["fingersPinkyR"] = new[] { "mixamorigRightHandPinky1", "mixamorigRightHandPinky2", "mixamorigRightHandPinky3", "mixamorigRightHandPinky4" },
    };

    /// <summary>
    /// Builds the chain configs for both sides of a bone mapping. The mapping is direction neutral; the caller decides
    /// which config drives the animation and which receives it.
    /// </summary>
    /// <param name="boneMapping">Pairs of (other rig bone name, Mesh2Motion bone name), in mapping order.</param>
    public static (Dictionary<string, string[]> Mesh2Motion, Dictionary<string, string[]> Other) BuildMappedChainConfigs(
        IEnumerable<KeyValuePair<string, string>> boneMapping)
    {
        var pairs = boneMapping.ToList();
        var mesh2Motion = BuildCustomSourceConfig(pairs);
        var other = BuildCustomTargetConfig(mesh2Motion, pairs);
        return (mesh2Motion, other);
    }

    /// <summary>Mesh2Motion chain config with unmapped bones replaced by empty strings. An exact-match set keeps "head" from matching "head_leaf".</summary>
    public static Dictionary<string, string[]> BuildCustomSourceConfig(IEnumerable<KeyValuePair<string, string>> boneMapping)
    {
        var mapped = new HashSet<string>(boneMapping.Select(_ => _.Value), StringComparer.Ordinal);
        var result = new Dictionary<string, string[]>();
        foreach (var chain in Mesh2MotionConfig)
        {
            var names = (string[])chain.Value.Clone();
            for (int i = 0; i < names.Length; i++)
                if (!mapped.Contains(names[i]))
                    names[i] = string.Empty;
            result[chain.Key] = names;
        }
        return result;
    }

    /// <summary>Source config with each Mesh2Motion name swapped for the mapped other-rig name (empty if none).</summary>
    public static Dictionary<string, string[]> BuildCustomTargetConfig(
        IReadOnlyDictionary<string, string[]> sourceConfig, IEnumerable<KeyValuePair<string, string>> boneMapping)
    {
        // Reverse one-to-one: first mapping entry wins for a given Mesh2Motion bone.
        var reverse = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kv in boneMapping)
            if (!reverse.ContainsKey(kv.Value))
                reverse[kv.Value] = kv.Key;

        var result = new Dictionary<string, string[]>();
        foreach (var chain in sourceConfig)
        {
            var names = (string[])chain.Value.Clone();
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].Length == 0)
                    continue;
                names[i] = reverse.TryGetValue(names[i], out var target) ? target : string.Empty;
            }
            result[chain.Key] = names;
        }
        return result;
    }
}

using MeshTopologyToolkit.Rigging.BoneMapping;
using MeshTopologyToolkit.Rigging.Retargeting;

namespace MeshTopologyToolkit.Tests.Rigging.BoneMapping;

public class BoneAutoMappingTests
{
    /// <summary>Run a target rig through the full canonical-slot pipeline against Mesh2Motion.</summary>
    private static OrderedMap<string, string> MapRig(List<RawBoneRecord> target)
        => BoneAutoMapper.MapByCanonicalSlots(
            BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig()),
            BoneChainResolver.BuildMetadata(target));

    private static BoneSlot SlotOf(List<BoneMetadata> metadata, string name) => metadata.First(b => b.Name == name).Slot;

    private static string? Get(OrderedMap<string, string> map, string key) => map.TryGetValue(key, out var v) ? v : null;

    // ---- BoneChainResolver ----

    [Fact]
    public void ResolvesTheMesh2MotionSourceRigToTheExpectedSlots()
    {
        var meta = BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig());

        Assert.Equal(BoneSlot.Pelvis, SlotOf(meta, "pelvis"));
        Assert.Equal(BoneSlot.Spine, SlotOf(meta, "spine_02"));
        Assert.Equal(BoneSlot.Neck, SlotOf(meta, "neck_01"));
        Assert.Equal(BoneSlot.Head, SlotOf(meta, "head_leaf"));
        Assert.Equal(BoneSlot.Clavicle, SlotOf(meta, "clavicle_l"));
        Assert.Equal(BoneSlot.UpperArm, SlotOf(meta, "upperarm_l"));
        Assert.Equal(BoneSlot.LowerArm, SlotOf(meta, "lowerarm_l"));
        Assert.Equal(BoneSlot.Ball, SlotOf(meta, "ball_leaf_r"));
        Assert.Equal(BoneSlot.FingerIndex, SlotOf(meta, "index_03_r"));
    }

    [Fact]
    public void NumbersChainsFromTheHierarchyNotFromDigitsInTheName()
    {
        // Mixamo's Spine/Spine1/Spine2 must line up with spine_01/spine_02/spine_03
        var mixamo = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig(""));
        int OrdinalOf(string name) => mixamo.First(b => b.Name == name).SlotOrdinal;

        Assert.Equal(1, OrdinalOf("Spine"));
        Assert.Equal(2, OrdinalOf("Spine1"));
        Assert.Equal(3, OrdinalOf("Spine2"));
        Assert.Equal(1, OrdinalOf("Head"));
        Assert.Equal(2, OrdinalOf("HeadTop_End"));
    }

    [Fact]
    public void SettlesShoulderAmbiguityFromTheHierarchyBothWaysRound()
    {
        // Mixamo: "LeftShoulder" is the clavicle, "LeftArm" is the upper arm
        var mixamo = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig(""));
        Assert.Equal(BoneSlot.Clavicle, SlotOf(mixamo, "LeftShoulder"));
        Assert.Equal(BoneSlot.UpperArm, SlotOf(mixamo, "LeftArm"));
        Assert.Equal(BoneSlot.LowerArm, SlotOf(mixamo, "LeftForeArm"));

        // DAZ: "lShldr" is the upper arm and "lCollar" is the clavicle
        var daz = BoneChainResolver.BuildMetadata(RigFixtures.DazRig());
        Assert.Equal(BoneSlot.Clavicle, SlotOf(daz, "lCollar"));
        Assert.Equal(BoneSlot.UpperArm, SlotOf(daz, "lShldr"));
        Assert.Equal(BoneSlot.LowerArm, SlotOf(daz, "lForeArm"));
    }

    [Fact]
    public void SettlesLegAmbiguityMixamoLeftLegIsTheCalf()
    {
        var mixamo = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig(""));
        Assert.Equal(BoneSlot.Thigh, SlotOf(mixamo, "LeftUpLeg"));
        Assert.Equal(BoneSlot.Calf, SlotOf(mixamo, "LeftLeg"));
        Assert.Equal(BoneSlot.Ball, SlotOf(mixamo, "LeftToeBase"));
    }

    [Fact]
    public void RejectsTwistIkAndRootBonesInsteadOfGuessing()
    {
        var unreal = BoneChainResolver.BuildMetadata(RigFixtures.UnrealRig());

        Assert.Equal(BoneSlot.Unknown, SlotOf(unreal, "root"));
        Assert.Equal(BoneSlot.Unknown, SlotOf(unreal, "upperarm_twist_01_l"));
        Assert.Equal(BoneSlot.Unknown, SlotOf(unreal, "lowerarm_twist_01_r"));
        Assert.Equal(BoneSlot.Unknown, SlotOf(unreal, "calf_twist_01_l"));

        // a twist bone between the hand and the forearm must not absorb the forearm's slot during the arm walk
        Assert.Equal(BoneSlot.LowerArm, SlotOf(unreal, "lowerarm_l"));
        Assert.Equal(BoneSlot.UpperArm, SlotOf(unreal, "upperarm_l"));
    }

    // ---- canonical slot mapping ----

    [Fact]
    public void MapsAMixamoRigWhosePrefixWasStripped()
    {
        var mappings = MapRig(RigFixtures.MixamoRig(""));

        Assert.Equal("pelvis", Get(mappings, "Hips"));
        Assert.Equal("spine_01", Get(mappings, "Spine"));
        Assert.Equal("spine_03", Get(mappings, "Spine2"));
        Assert.Equal("neck_01", Get(mappings, "Neck"));
        Assert.Equal("head", Get(mappings, "Head"));
        Assert.Equal("head_leaf", Get(mappings, "HeadTop_End"));

        Assert.Equal("clavicle_l", Get(mappings, "LeftShoulder"));
        Assert.Equal("upperarm_l", Get(mappings, "LeftArm"));
        Assert.Equal("lowerarm_l", Get(mappings, "LeftForeArm"));
        Assert.Equal("hand_l", Get(mappings, "LeftHand"));
        Assert.Equal("lowerarm_r", Get(mappings, "RightForeArm"));

        Assert.Equal("thigh_l", Get(mappings, "LeftUpLeg"));
        Assert.Equal("calf_l", Get(mappings, "LeftLeg"));
        Assert.Equal("foot_l", Get(mappings, "LeftFoot"));
        Assert.Equal("ball_l", Get(mappings, "LeftToeBase"));
        Assert.Equal("ball_leaf_l", Get(mappings, "LeftToe_End"));

        Assert.Equal("index_01_l", Get(mappings, "LeftHandIndex1"));
        Assert.Equal("index_04_leaf_l", Get(mappings, "LeftHandIndex4"));
        Assert.Equal("pinky_03_r", Get(mappings, "RightHandPinky3"));

        // every bone should map: it is the same skeleton, differently named
        Assert.Equal(RigFixtures.MixamoRig("").Count, mappings.Count);
    }

    [Fact]
    public void NeverAssignsOneSourceBoneToTwoTargets()
    {
        foreach (var rig in new[] { RigFixtures.MixamoRig(""), RigFixtures.UnrealRig(), RigFixtures.DazRig(), RigFixtures.VrmRig() })
        {
            var mappings = MapRig(rig);
            Assert.Equal(mappings.Count, new HashSet<string>(mappings.Values).Count);
        }
    }

    [Fact]
    public void MapsAnUnrealMannequinAndLeavesItsTwistBonesAlone()
    {
        var mappings = MapRig(RigFixtures.UnrealRig());

        Assert.Equal("pelvis", Get(mappings, "pelvis"));
        Assert.Equal("clavicle_l", Get(mappings, "clavicle_l"));
        Assert.Equal("lowerarm_r", Get(mappings, "lowerarm_r"));
        Assert.Equal("ball_l", Get(mappings, "ball_l"));
        Assert.Equal("index_03_l", Get(mappings, "index_03_l"));

        Assert.False(mappings.ContainsKey("root"));
        Assert.False(mappings.ContainsKey("upperarm_twist_01_l"));
        Assert.False(mappings.ContainsKey("thigh_twist_01_r"));
    }

    [Fact]
    public void MapsDazNamingIncludingItsInvertedShoulderConvention()
    {
        var mappings = MapRig(RigFixtures.DazRig());

        Assert.Equal("pelvis", Get(mappings, "hip"));
        Assert.Equal("clavicle_l", Get(mappings, "lCollar"));
        Assert.Equal("upperarm_l", Get(mappings, "lShldr"));
        Assert.Equal("lowerarm_l", Get(mappings, "lForeArm"));
        Assert.Equal("hand_l", Get(mappings, "lHand"));
        Assert.Equal("thigh_r", Get(mappings, "rThigh"));
        Assert.Equal("calf_r", Get(mappings, "rShin"));
        Assert.Equal("ball_r", Get(mappings, "rToe"));
        Assert.Equal("middle_02_l", Get(mappings, "lMid2"));

        // a 2-bone torso is spread across the 3-bone source spine rather than dropped
        Assert.Equal("spine_01", Get(mappings, "abdomen"));
        Assert.Equal("spine_03", Get(mappings, "chest"));
    }

    [Fact]
    public void MapsVrmNamingIncludingProximalIntermediateDistalFingers()
    {
        var mappings = MapRig(RigFixtures.VrmRig());

        Assert.Equal("pelvis", Get(mappings, "hips"));
        Assert.Equal("spine_03", Get(mappings, "upperChest"));
        Assert.Equal("clavicle_l", Get(mappings, "leftShoulder"));
        Assert.Equal("upperarm_l", Get(mappings, "leftUpperArm"));
        Assert.Equal("lowerarm_l", Get(mappings, "leftLowerArm"));
        Assert.Equal("thigh_r", Get(mappings, "rightUpperLeg"));
        Assert.Equal("calf_r", Get(mappings, "rightLowerLeg"));
        Assert.Equal("ball_l", Get(mappings, "leftToes"));
        Assert.Equal("index_01_l", Get(mappings, "leftIndexProximal"));
        Assert.Equal("index_03_l", Get(mappings, "leftIndexDistal"));
        Assert.Equal("pinky_01_r", Get(mappings, "rightLittleProximal"));
    }

    [Fact]
    public void LiteralNameAgreementWinsOverAnythingTheVocabularyInfers()
    {
        // a rig whose chain is shorter than the source must still map name-for-name, not proportionally
        var source = BoneChainResolver.BuildMetadata(new[]
        {
            new RawBoneRecord("pelvis", null),
            new RawBoneRecord("tail_01", "pelvis"),
            new RawBoneRecord("tail_02", "tail_01"),
            new RawBoneRecord("tail_03", "tail_02"),
            new RawBoneRecord("tail_04", "tail_03"),
            new RawBoneRecord("tail_05", "tail_04"),
        });
        var target = BoneChainResolver.BuildMetadata(new[]
        {
            new RawBoneRecord("pelvis", null),
            new RawBoneRecord("tail_01", "pelvis"),
            new RawBoneRecord("tail_02", "tail_01"),
            new RawBoneRecord("tail_03", "tail_02"),
        });

        var mappings = BoneAutoMapper.MapByCanonicalSlots(source, target);

        Assert.Equal("tail_01", Get(mappings, "tail_01"));
        Assert.Equal("tail_02", Get(mappings, "tail_02"));
        Assert.Equal("tail_03", Get(mappings, "tail_03"));
    }

    [Fact]
    public void SpreadsADifferentlyNamedChainOfUnequalLengthAlongTheSource()
    {
        var source = BoneChainResolver.BuildMetadata(new[]
        {
            new RawBoneRecord("pelvis", null),
            new RawBoneRecord("tail_01", "pelvis"),
            new RawBoneRecord("tail_02", "tail_01"),
            new RawBoneRecord("tail_03", "tail_02"),
        });
        var target = BoneChainResolver.BuildMetadata(new[]
        {
            new RawBoneRecord("Hips", null),
            new RawBoneRecord("Tail_A", "Hips"),
            new RawBoneRecord("Tail_B", "Tail_A"),
        });

        var mappings = BoneAutoMapper.MapByCanonicalSlots(source, target);

        Assert.Equal("pelvis", Get(mappings, "Hips"));
        Assert.Equal("tail_01", Get(mappings, "Tail_A"));
        Assert.Equal("tail_03", Get(mappings, "Tail_B"));
    }

    [Fact]
    public void LeavesAnUnrecognisableRigUnmappedRatherThanMappingItWrongly()
    {
        var nonsense = new List<RawBoneRecord>
        {
            new RawBoneRecord("zzz_00", null),
            new RawBoneRecord("zzz_01", "zzz_00"),
            new RawBoneRecord("zzz_02", "zzz_01"),
        };
        Assert.Equal(0, MapRig(nonsense).Count);
    }

    [Fact]
    public void SurvivesASkeletonWithAParentCycle()
    {
        var cyclic = new List<RawBoneRecord>
        {
            new RawBoneRecord("a", "c"),
            new RawBoneRecord("b", "a"),
            new RawBoneRecord("c", "b"),
        };
        var ex = Record.Exception(() => BoneChainResolver.BuildMetadata(cyclic));
        Assert.Null(ex);
    }

    // ---- template rig detection ----

    [Fact]
    public void DetectsAMixamoRigWithAndWithoutThePrefix()
    {
        Assert.True(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.MixamoRig())));
        Assert.True(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.MixamoRig(""))));
    }

    [Fact]
    public void DoesNotMistakeOtherRigsForMixamo()
    {
        Assert.False(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.UnrealRig())));
        Assert.False(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.DazRig())));
        Assert.False(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.VrmRig())));
        Assert.False(MixamoMapper.IsTargetValidSkeleton(RigFixtures.BoneNames(RigFixtures.Mesh2MotionRig())));
        Assert.False(MixamoMapper.IsTargetValidSkeleton(new string[0]));
    }

    [Fact]
    public void DetectMappingTypePicksTheTemplate()
    {
        var m2m = RigFixtures.BoneNames(RigFixtures.Mesh2MotionRig());
        Assert.Equal(TargetBoneMappingType.Mixamo, BoneAutoMapper.DetectMappingType(m2m, RigFixtures.BoneNames(RigFixtures.MixamoRig())));
        Assert.Equal(TargetBoneMappingType.Rigify, BoneAutoMapper.DetectMappingType(m2m, new[] { "DEF-spine", "DEF-hand.L" }));
        Assert.Equal(TargetBoneMappingType.Mesh2Motion, BoneAutoMapper.DetectMappingType(m2m, m2m));
        Assert.Equal(TargetBoneMappingType.Custom, BoneAutoMapper.DetectMappingType(m2m, RigFixtures.BoneNames(RigFixtures.DazRig())));
    }

    [Fact]
    public void MapsAPrefixStrippedMixamoRigThroughTheExactTemplateTable()
    {
        var source = BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig());
        var target = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig(""));
        var mappings = MixamoMapper.MapMixamoBones(source, target);

        Assert.Equal("lowerarm_l", Get(mappings, "LeftForeArm"));
        Assert.Equal("index_01_l", Get(mappings, "LeftHandIndex1"));
        Assert.Equal("head_leaf", Get(mappings, "HeadTop_End"));
        Assert.Equal(RigFixtures.MixamoRig("").Count, mappings.Count);
    }

    [Fact]
    public void StillMapsAPrefixedMixamoRigTheWayItAlwaysDid()
    {
        var source = BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig());
        var target = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig());
        var mappings = MixamoMapper.MapMixamoBones(source, target);

        Assert.Equal("lowerarm_l", Get(mappings, "mixamorigLeftForeArm"));
        Assert.Equal(RigFixtures.MixamoRig().Count, mappings.Count);
    }

    [Fact]
    public void BuildsRetargetChainsFromTheRigsRealBoneNamesNotTheTemplates()
    {
        // Regression: a detected Mixamo rig used to get a hardcoded chain config spelling every bone "mixamorigX".
        // A rig exported without the prefix resolved to no joints at all. Chains must come from the actual mapping.
        var source = BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig());
        var target = BoneChainResolver.BuildMetadata(RigFixtures.MixamoRig(""));
        var mappings = MixamoMapper.MapMixamoBones(source, target);

        var sourceConfig = HumanChainConfig.BuildCustomSourceConfig(mappings);
        var targetConfig = HumanChainConfig.BuildCustomTargetConfig(sourceConfig, mappings);

        Assert.Equal(new[] { "Hips" }, targetConfig["pelvis"]);
        Assert.Equal(new[] { "LeftArm", "LeftForeArm", "LeftHand" }, targetConfig["armL"]);
        Assert.Equal(new[] { "RightUpLeg", "RightLeg", "RightFoot" }, targetConfig["legR"]);
        Assert.Equal(new[] { "Spine", "Spine1", "Spine2" }, targetConfig["spine"]);

        // every configured bone must actually exist in the target skeleton
        var targetNames = new HashSet<string>(RigFixtures.BoneNames(RigFixtures.MixamoRig("")));
        foreach (var chain in targetConfig.Values)
            foreach (var name in chain)
                if (name.Length != 0)
                    Assert.Contains(name, targetNames);
    }

    [Fact]
    public void MatchesRigifyBonesAcrossExporterSeparatorVariations()
    {
        var source = BoneChainResolver.BuildMetadata(RigFixtures.Mesh2MotionRig());

        var dotted = new[] { new RawBoneRecord("DEF-upper_arm.L", null), new RawBoneRecord("DEF-f_index.01.L", "DEF-upper_arm.L") };
        var flattened = new[] { new RawBoneRecord("DEF-upper_armL", null), new RawBoneRecord("DEF-f_index01L", "DEF-upper_armL") };

        foreach (var variant in new[] { dotted, flattened })
        {
            var mappings = RigifyMapper.MapRigifyBones(source, BoneChainResolver.BuildMetadata(variant));
            var values = mappings.Values.OrderBy(v => v, StringComparer.Ordinal).ToArray();
            Assert.Equal(new[] { "index_01_l", "upperarm_l" }, values);
        }
    }

    // ---- Node-based entry point ----

    [Fact]
    public void MapsTwoNodeHierarchies()
    {
        Node Build(IEnumerable<RawBoneRecord> records)
        {
            var scene = new Scene();
            var armature = new Node { Name = "Armature" };
            scene.AddChild(armature);
            var nodes = new Dictionary<string, Node>();
            foreach (var r in records)
            {
                var n = new Node { Name = r.Name };
                nodes[r.Name] = n;
                (nodes.TryGetValue(r.ParentName ?? "", out var parent) ? parent : armature).AddChild(n);
            }
            return armature.Children[0];
        }

        var source = Build(RigFixtures.Mesh2MotionRig());
        var target = Build(RigFixtures.MixamoRig(""));

        var mappings = BoneAutoMapper.MapBones(source, target);

        Assert.Equal("lowerarm_l", Get(mappings, "LeftForeArm"));
        Assert.Equal("pelvis", Get(mappings, "Hips"));
    }
}

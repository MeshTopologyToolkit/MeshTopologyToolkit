using MeshTopologyToolkit.Rigging.BoneMapping;

namespace MeshTopologyToolkit.Tests.Rigging.BoneMapping;

/// <summary>
/// Skeleton fixtures for the auto-mapping tests (port of rig-fixtures.ts). Each builder returns a flat (bone, parent)
/// list, the same shape the mapper extracts from an armature, so the pipeline runs end to end without loading a model.
/// </summary>
internal static class RigFixtures
{
    private const string Armature = "Armature";

    private sealed class RigBuilder
    {
        public readonly List<RawBoneRecord> Bones = new List<RawBoneRecord>();

        public RigBuilder Add(string name, string parent)
        {
            Bones.Add(new RawBoneRecord(name, parent));
            return this;
        }

        /// <summary>Add a parent-to-child chain, returning the last bone's name.</summary>
        public string Chain(string parent, params string[] names)
        {
            var current = parent;
            foreach (var name in names)
            {
                Add(name, current);
                current = name;
            }
            return current;
        }
    }

    /// <summary>The Mesh2Motion human rig: always the source side of a mapping.</summary>
    public static List<RawBoneRecord> Mesh2MotionRig()
    {
        var rig = new RigBuilder();
        rig.Add("pelvis", Armature);
        rig.Chain("pelvis", "spine_01", "spine_02", "spine_03");
        rig.Chain("spine_03", "neck_01", "head", "head_leaf");

        foreach (var side in new[] { "l", "r" })
        {
            var hand = rig.Chain("spine_03", $"clavicle_{side}", $"upperarm_{side}", $"lowerarm_{side}", $"hand_{side}");
            foreach (var finger in new[] { "thumb", "index", "middle", "ring", "pinky" })
                rig.Chain(hand, $"{finger}_01_{side}", $"{finger}_02_{side}", $"{finger}_03_{side}", $"{finger}_04_leaf_{side}");
            rig.Chain("pelvis", $"thigh_{side}", $"calf_{side}", $"foot_{side}", $"ball_{side}", $"ball_leaf_{side}");
        }
        return rig.Bones;
    }

    /// <summary>A Mixamo rig. An empty prefix gives the stripped-name variant ("Hips", "LeftForeArm", "LeftHandIndex1").</summary>
    public static List<RawBoneRecord> MixamoRig(string prefix = "mixamorig")
    {
        var rig = new RigBuilder();
        string P(string name) => prefix + name;

        rig.Add(P("Hips"), Armature);
        rig.Chain(P("Hips"), P("Spine"), P("Spine1"), P("Spine2"));
        rig.Chain(P("Spine2"), P("Neck"), P("Head"), P("HeadTop_End"));

        foreach (var side in new[] { "Left", "Right" })
        {
            var hand = rig.Chain(P("Spine2"), P($"{side}Shoulder"), P($"{side}Arm"), P($"{side}ForeArm"), P($"{side}Hand"));
            foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" })
                rig.Chain(hand, new[] { 1, 2, 3, 4 }.Select(i => P($"{side}Hand{finger}{i}")).ToArray());
            rig.Chain(P("Hips"), P($"{side}UpLeg"), P($"{side}Leg"), P($"{side}Foot"), P($"{side}ToeBase"), P($"{side}Toe_End"));
        }
        return rig.Bones;
    }

    /// <summary>Unreal mannequin: shares Mesh2Motion's naming but adds twist bones, which must be rejected.</summary>
    public static List<RawBoneRecord> UnrealRig()
    {
        var rig = new RigBuilder();
        rig.Add("root", Armature);
        rig.Add("pelvis", "root");
        rig.Chain("pelvis", "spine_01", "spine_02", "spine_03");
        rig.Chain("spine_03", "neck_01", "head");

        foreach (var side in new[] { "l", "r" })
        {
            rig.Chain("spine_03", $"clavicle_{side}", $"upperarm_{side}");
            rig.Add($"upperarm_twist_01_{side}", $"upperarm_{side}");
            rig.Add($"lowerarm_{side}", $"upperarm_{side}");
            rig.Add($"lowerarm_twist_01_{side}", $"lowerarm_{side}");
            rig.Add($"hand_{side}", $"lowerarm_{side}");

            foreach (var finger in new[] { "thumb", "index", "middle", "ring", "pinky" })
                rig.Chain($"hand_{side}", $"{finger}_01_{side}", $"{finger}_02_{side}", $"{finger}_03_{side}");

            rig.Chain("pelvis", $"thigh_{side}", $"calf_{side}", $"foot_{side}", $"ball_{side}");
            rig.Add($"thigh_twist_01_{side}", $"thigh_{side}");
            rig.Add($"calf_twist_01_{side}", $"calf_{side}");
        }
        return rig.Bones;
    }

    /// <summary>DAZ / Poser naming, where "lShldr" is the upper arm (the opposite of Mixamo's "LeftShoulder" clavicle).</summary>
    public static List<RawBoneRecord> DazRig()
    {
        var rig = new RigBuilder();
        rig.Add("hip", Armature);
        rig.Chain("hip", "abdomen", "chest");
        rig.Chain("chest", "neck", "head");

        foreach (var side in new[] { "l", "r" })
        {
            var hand = rig.Chain("chest", $"{side}Collar", $"{side}Shldr", $"{side}ForeArm", $"{side}Hand");
            foreach (var finger in new[] { "Thumb", "Index", "Mid", "Ring", "Pinky" })
                rig.Chain(hand, new[] { 1, 2, 3 }.Select(i => $"{side}{finger}{i}").ToArray());
            rig.Chain("hip", $"{side}Thigh", $"{side}Shin", $"{side}Foot", $"{side}Toe");
        }
        return rig.Bones;
    }

    /// <summary>VRM humanoid naming, including its proximal/intermediate/distal finger segments.</summary>
    public static List<RawBoneRecord> VrmRig()
    {
        var rig = new RigBuilder();
        rig.Add("hips", Armature);
        rig.Chain("hips", "spine", "chest", "upperChest");
        rig.Chain("upperChest", "neck", "head");

        foreach (var side in new[] { "left", "right" })
        {
            var hand = rig.Chain("upperChest", $"{side}Shoulder", $"{side}UpperArm", $"{side}LowerArm", $"{side}Hand");
            foreach (var finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                rig.Chain(hand, new[] { "Proximal", "Intermediate", "Distal" }.Select(seg => $"{side}{finger}{seg}").ToArray());
            rig.Chain("hips", $"{side}UpperLeg", $"{side}LowerLeg", $"{side}Foot", $"{side}Toes");
        }
        return rig.Bones;
    }

    public static List<string> BoneNames(IEnumerable<RawBoneRecord> bones) => bones.Select(b => b.Name).ToList();
}

using System.Numerics;
using MeshTopologyToolkit.Rigging.BoneMapping;
using MeshTopologyToolkit.Rigging.Retargeting;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Tests.Rigging.Retargeting;

public class AnimationRetargeterTests
{
    private static Node HumanRoot() => RigTemplates.LoadSkeleton(SkeletonType.Human).VisitAllChildren().First(n => n.Name == "root");

    /// <summary>Raises the left upper arm by 60 degrees about its local X over one second.</summary>
    private static Animation ArmRaiseClip(Node root)
    {
        var arm = root.VisitAllChildren().First(n => n.Name == "upperarm_l");
        var rest = arm.Transform.ToTRS().Rotation;
        var curve = AnimationCurve.CreateQuaternion();
        curve.Add(0f, rest);
        curve.Add(1f, rest * Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 3));
        var anim = new Animation("raise");
        anim.Tracks.Add(new AnimationTrack(arm) { Rotation = curve });
        return anim;
    }

    [Fact]
    public void IdenticalRigsUseTrackRename()
    {
        var source = HumanRoot();
        var target = HumanRoot();
        var clip = ArmRaiseClip(source);
        var result = AnimationRetargeter.RetargetFromMesh2Motion(source, clip, target);
        var track = Assert.Single(result.Tracks, t => t.NodeName == "upperarm_l");
        Assert.NotNull(track.Rotation);
        Assert.Contains(target.VisitAllChildren(), n => ReferenceEquals(n, track.Target));
    }

    [Fact]
    public void SwingTwistOntoRenamedScaledRigKeepsArmDirection()
    {
        var source = HumanRoot();
        var target = HumanRoot();
        BoneUtilities.ScaleArmature(target, 1.5f);
        var mapping = new OrderedMap<string, string>();
        foreach (var bone in BoneUtilities.BoneListFromHierarchy(target))
        {
            var original = bone.Name!;
            bone.Name = "tgt_" + original;
            mapping[bone.Name] = original;
        }

        var clip = ArmRaiseClip(source);
        var result = AnimationRetargeter.RetargetFromMesh2Motion(source, clip, target,
            new RetargetOptions { Mode = RetargetMode.SwingTwist, Mapping = mapping, Fps = 30 });

        Assert.NotEmpty(result.Tracks);
        Assert.All(result.Tracks, t => Assert.Contains(target.VisitAllChildren().Prepend(target), n => ReferenceEquals(n, t.Target)));

        // At the end of the clip the lower arm should point the same way in both rigs.
        static Vector3 LowerArmDirection(Node root, string upper, string lower, Animation anim, float time)
        {
            var bones = BoneUtilities.BoneListFromHierarchy(root);
            var pose = new SkeletonPose(root);
            pose.Sample(anim, time);
            var up = pose.IndexOf(upper);
            var lo = pose.IndexOf(lower);
            return Vector3.Normalize(pose.World(lo).Position - pose.World(up).Position);
        }

        var expected = LowerArmDirection(source, "upperarm_l", "lowerarm_l", clip, 1f);
        var actual = LowerArmDirection(target, "tgt_upperarm_l", "tgt_lowerarm_l", result, 1f);
        float angle = MathF.Acos(Math.Clamp(Vector3.Dot(expected, actual), -1f, 1f)) * 180f / MathF.PI;
        Assert.True(angle < 1.5f, $"arm direction differs by {angle} degrees");
    }

    [Fact]
    public void ToMesh2MotionThrowsWhenChainsAreNotMapped()
    {
        var source = new Node { Name = "a" };
        source.AddChild(new Node { Name = "b" });
        var clip = new Animation("x");
        var ex = Assert.Throws<IncompatibleSkeletonException>(() =>
            AnimationRetargeter.RetargetToMesh2Motion(source, clip, HumanRoot()));
        Assert.Contains("pelvis", ex.Message);
    }

    [Fact]
    public void AutoWithoutHumanoidChainsFallsBackToTrackRename()
    {
        var source = new Node { Name = "root" };
        var sourceChild = new Node { Name = "wing_1" };
        source.AddChild(sourceChild);
        var target = new Node { Name = "root" };
        var targetChild = new Node { Name = "flap_1" };
        target.AddChild(targetChild);

        var curve = AnimationCurve.CreateQuaternion();
        curve.Add(0f, Quaternion.Identity);
        curve.Add(1f, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1f));
        var clip = new Animation("flap");
        clip.Tracks.Add(new AnimationTrack(sourceChild) { Rotation = curve });

        var mapping = new OrderedMap<string, string>();
        mapping["flap_1"] = "wing_1";
        var result = AnimationRetargeter.RetargetFromMesh2Motion(source, clip, target, new RetargetOptions { Mapping = mapping });
        var track = Assert.Single(result.Tracks);
        Assert.Same(targetChild, track.Target);
    }
}

using System.Numerics;
using MeshTopologyToolkit.Rigging.Retargeting;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Tests.Rigging.Retargeting;

public class SwingTwistRetargeterTests
{
    private const float MaxAngle = 0.5f * MathF.PI / 180f;

    private static float Angle(Quaternion a, Quaternion b)
        => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)))));

    private static Node LoadHumanRoot(float scale = 1f)
    {
        var scene = RigTemplates.LoadSkeleton(SkeletonType.Human);
        var root = scene.VisitAllChildren().First(_ => _.Name == "root");
        if (scale != 1f)
            BoneUtilities.ScaleArmature(root, scale);
        return root;
    }

    private static HumanRig BuildRig(Node root, IReadOnlyDictionary<string, string[]>? config = null)
        => new HumanRig(new SkeletonPose(root)).FromConfig(config ?? HumanChainConfig.Mesh2MotionConfig);

    private static Quaternion Rotated(SkeletonPose pose, string bone, Quaternion delta)
        => pose.Rest(pose.IndexOf(bone)).Rotation * delta;

    private static Quaternion Axis(Vector3 axis, float degrees) => Quaternion.CreateFromAxisAngle(axis, degrees * MathF.PI / 180f);

    /// <summary>Animation holding the rest pose at t=0 and a posed arm/leg/spine/hips at t=1.</summary>
    private static Animation MakeClip(SkeletonPose pose, bool animated)
    {
        var animation = new Animation("test");
        foreach (var (bone, delta) in new (string, Quaternion)[]
        {
            ("upperarm_l", Axis(Vector3.UnitZ, 40)),
            ("lowerarm_l", Axis(Vector3.UnitX, -50)),
            ("upperarm_r", Axis(Vector3.UnitX, 30)),
            ("thigh_r", Axis(Vector3.UnitX, 35)),
            ("calf_r", Axis(Vector3.UnitX, -45)),
            ("spine_02", Axis(Vector3.UnitY, 20)),
            ("head", Axis(Vector3.UnitZ, 25)),
            ("index_01_l", Axis(Vector3.UnitX, 30)),
        })
        {
            var rest = pose.Rest(pose.IndexOf(bone)).Rotation;
            animation.Tracks.Add(new AnimationTrack(null, bone)
            {
                Rotation = AnimationCurve.CreateQuaternion().Add(0, rest).Add(1, animated ? rest * delta : rest),
            });
        }

        var pelvis = pose.Rest(pose.IndexOf("pelvis"));
        animation.Tracks.Add(new AnimationTrack(null, "pelvis")
        {
            Rotation = AnimationCurve.CreateQuaternion().Add(0, pelvis.Rotation).Add(1, animated ? pelvis.Rotation * Axis(Vector3.UnitY, 15) : pelvis.Rotation),
            Translation = AnimationCurve.CreateVector3().Add(0, pelvis.Position).Add(1, animated ? pelvis.Position + new Vector3(0.05f, 0.1f, 0.2f) : pelvis.Position),
        });
        return animation;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IdentityRetarget_ReproducesSourceWorldRotations(bool animated)
    {
        var sourceRoot = LoadHumanRoot();
        var targetRoot = LoadHumanRoot();
        var sourceRig = BuildRig(sourceRoot);
        var targetRig = BuildRig(targetRoot);
        var clip = MakeClip(sourceRig.Skeleton, animated);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig, new HumanClipRetargetOptions { ClipName = "RT", Fps = 30 });

        Assert.Equal("RT", baked.Name);
        // The middle spine joint is interpolated between the first and last spine joints by design, so it is not reproduced exactly.
        var chainJoints = HumanChainConfig.Mesh2MotionConfig.Values.SelectMany(_ => _).Where(_ => _ != "spine_02").Select(sourceRig.Skeleton.IndexOf).ToList();
        Assert.All(chainJoints, i => Assert.True(i >= 0));

        var sourcePose = new SkeletonPose(LoadHumanRoot());
        var targetPose = new SkeletonPose(targetRoot);
        foreach (var time in new[] { 0f, 0.25f, 0.5f, 1f })
        {
            sourcePose.Sample(clip, time);
            targetPose.Sample(baked, time);
            foreach (var joint in chainJoints)
            {
                float angle = Angle(sourcePose.World(joint).Rotation, targetPose.World(joint).Rotation);
                Assert.True(angle < MaxAngle, $"{sourcePose.Name(joint)} at t={time}: {angle * 180 / MathF.PI} degrees off");
            }
            // Identical rig, so root motion is not scaled.
            Assert.True(Vector3.Distance(sourcePose.World(sourcePose.IndexOf("pelvis")).Position, targetPose.World(targetPose.IndexOf("pelvis")).Position) < 1e-3f);
        }
    }

    [Fact]
    public void RestPoseClip_KeepsEveryBoneAtItsRestRotation()
    {
        var sourceRig = BuildRig(LoadHumanRoot());
        var targetRoot = LoadHumanRoot();
        var targetRig = BuildRig(targetRoot);
        var clip = MakeClip(sourceRig.Skeleton, animated: false);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig);

        var restPose = new SkeletonPose(LoadHumanRoot());
        foreach (var track in baked.Tracks)
        {
            int joint = restPose.IndexOf(track.NodeName!);
            foreach (var key in track.Rotation!.Keys)
                Assert.True(Angle(key.Value, restPose.Rest(joint).Rotation) < MaxAngle, $"{track.NodeName} at {key.Time}");
        }
    }

    [Fact]
    public void RetargetOntoLargerRig_PreservesLimbDirectionsAndScalesRootMotion()
    {
        var sourceRoot = LoadHumanRoot();
        var targetRoot = LoadHumanRoot(scale: 2f);
        var sourceRig = BuildRig(sourceRoot);
        var targetRig = BuildRig(targetRoot);
        Assert.Equal(2f, targetRig.Scalar / sourceRig.Scalar, 2);
        var clip = MakeClip(sourceRig.Skeleton, animated: true);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig);

        var sourcePose = new SkeletonPose(LoadHumanRoot());
        var targetPose = new SkeletonPose(targetRoot);
        sourcePose.Sample(clip, 0.6f);
        targetPose.Sample(baked, 0.6f);

        foreach (var (from, to) in new[] { ("upperarm_l", "lowerarm_l"), ("lowerarm_l", "hand_l"), ("thigh_r", "calf_r"), ("calf_r", "foot_r"), ("spine_02", "spine_03") })
        {
            var s = Vector3.Normalize(sourcePose.World(sourcePose.IndexOf(to)).Position - sourcePose.World(sourcePose.IndexOf(from)).Position);
            var t = Vector3.Normalize(targetPose.World(targetPose.IndexOf(to)).Position - targetPose.World(targetPose.IndexOf(from)).Position);
            Assert.True(Vector3.Dot(s, t) > 0.9995f, $"{from}->{to} direction differs: {Vector3.Dot(s, t)}");
        }

        var restSource = new SkeletonPose(LoadHumanRoot());
        var restTarget = new SkeletonPose(LoadHumanRoot(scale: 2f));
        float sourceMove = Vector3.Distance(sourcePose.World(sourcePose.IndexOf("pelvis")).Position, restSource.World(restSource.IndexOf("pelvis")).Position);
        float targetMove = Vector3.Distance(targetPose.World(targetPose.IndexOf("pelvis")).Position, restTarget.World(restTarget.IndexOf("pelvis")).Position);
        Assert.True(sourceMove > 0.01f);
        Assert.Equal(2f, targetMove / sourceMove, 1);
    }

    [Fact]
    public void Bake_SamplesFrameKAtExactlyKOverFpsAndClampsAtTheEnd()
    {
        var sourceRig = BuildRig(LoadHumanRoot());
        var targetRig = BuildRig(LoadHumanRoot());
        var clip = MakeClip(sourceRig.Skeleton, animated: true);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig, new HumanClipRetargetOptions { Fps = 30 });

        var keys = baked.Tracks.First(_ => _.NodeName == "pelvis").Rotation!.Keys;
        Assert.Equal(31, keys.Count);
        for (int k = 0; k < keys.Count; ++k)
            Assert.Equal(MathF.Min(k / 30f, 1f), keys[k].Time);

        // Only the root-motion joint gets translation.
        Assert.Single(baked.Tracks, _ => _.Translation != null);
        Assert.NotNull(baked.Tracks.First(_ => _.NodeName == "pelvis").Translation);
        Assert.Equal(targetRig.Skeleton.Count, baked.Tracks.Count);
        Assert.All(baked.Tracks, t => Assert.NotNull(t.Target));
    }

    [Fact]
    public void OneJointTargetSpine_DoesNotProduceNaN()
    {
        var sourceRig = BuildRig(LoadHumanRoot());
        var config = HumanChainConfig.Mesh2MotionConfig.ToDictionary(_ => _.Key, _ => _.Value);
        config["spine"] = new[] { "spine_01" };
        var targetRig = BuildRig(LoadHumanRoot(), config);
        var clip = MakeClip(sourceRig.Skeleton, animated: true);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig);

        foreach (var track in baked.Tracks)
            foreach (var key in track.Rotation!.Keys)
                Assert.False(float.IsNaN(key.Value.X + key.Value.Y + key.Value.Z + key.Value.W), track.NodeName);
    }

    [Fact]
    public void UnmappedChains_AreSkipped()
    {
        var sourceRig = BuildRig(LoadHumanRoot());
        var config = HumanChainConfig.Mesh2MotionConfig.Where(_ => _.Key != "armL").ToDictionary(_ => _.Key, _ => _.Value);
        var targetRig = BuildRig(LoadHumanRoot(), config);
        var clip = MakeClip(sourceRig.Skeleton, animated: true);

        var baked = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig);

        // The left arm is not retargeted, so it stays at rest.
        var restPose = new SkeletonPose(LoadHumanRoot());
        var arm = baked.Tracks.First(_ => _.NodeName == "upperarm_l").Rotation!;
        Assert.All(arm.Keys, k => Assert.True(Angle(k.Value, restPose.Rest(restPose.IndexOf("upperarm_l")).Rotation) < MaxAngle));
    }

    [Fact]
    public void RootCorrection_RotatesTopLevelJointsOfTheOutput()
    {
        var sourceRig = BuildRig(LoadHumanRoot());
        var targetRoot = LoadHumanRoot();
        var targetRig = BuildRig(targetRoot);
        var clip = MakeClip(sourceRig.Skeleton, animated: false);

        var plain = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig);
        var corrected = HumanClipRetargeter.Retarget(clip, sourceRig, targetRig, new HumanClipRetargetOptions { RootCorrectionXDegrees = 90 });

        var a = plain.Tracks.First(_ => _.NodeName == "root").Rotation!.Keys[0].Value;
        var b = corrected.Tracks.First(_ => _.NodeName == "root").Rotation!.Keys[0].Value;
        Assert.True(Angle(Axis(Vector3.UnitX, 90) * a, b) < 1e-3f);
        // Non top-level joints are unchanged.
        var pa = plain.Tracks.First(_ => _.NodeName == "spine_01").Rotation!.Keys[0].Value;
        var pb = corrected.Tracks.First(_ => _.NodeName == "spine_01").Rotation!.Keys[0].Value;
        Assert.True(Angle(pa, pb) < 1e-3f);
    }
}

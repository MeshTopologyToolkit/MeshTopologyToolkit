using System.Numerics;
using MeshTopologyToolkit.Rigging.Clips;

namespace MeshTopologyToolkit.Tests.Rigging.Clips;

public class AnimationClipUtilitiesTests
{
    private static Quaternion Rot(float x, float y, float z) =>
        Quaternion.Normalize(Quaternion.CreateFromYawPitchRoll(y, x, z));

    private static AnimationTrack RotationTrack(string bone, params Quaternion[] values)
    {
        var curve = AnimationCurve.CreateQuaternion();
        for (int i = 0; i < values.Length; ++i)
            curve.Add(i * 0.5f, values[i]);
        return new AnimationTrack(null, bone) { Rotation = curve };
    }

    private static AnimationTrack Find(Animation a, string bone) => a.Tracks.Single(_ => _.NodeName == bone);

    private static bool Same(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > 0.99999f;

    private static Animation Sample()
    {
        var a = new Animation("run");
        a.Tracks.Add(RotationTrack("upperarm_l", Rot(0.1f, 0.2f, 0.3f), Rot(0.4f, 0.5f, 0.6f)));
        a.Tracks.Add(RotationTrack("upperarm_r", Rot(-0.1f, 0.3f, 0.2f), Rot(0.7f, -0.5f, 0.1f)));
        a.Tracks.Add(RotationTrack("spine_02", Rot(0.2f, 0.1f, -0.3f), Rot(0.3f, -0.2f, 0.4f)));
        a.Tracks.Add(new AnimationTrack(null, "pelvis")
        {
            Rotation = AnimationCurve.CreateQuaternion().Add(0, Rot(0.1f, 0.1f, 0.1f)).Add(1, Rot(0.2f, 0.3f, 0.1f)),
            Translation = AnimationCurve.CreateVector3().Add(0, new Vector3(0.5f, 1, 0.25f)).Add(1, new Vector3(1.5f, 1, 2)),
        });
        a.Tracks.Add(new AnimationTrack(null, "calf_l") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Rot(0.3f, 0, 0)).Add(1, Rot(0.5f, 0, 0)) });
        a.Tracks.Add(new AnimationTrack(null, "calf_r") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Rot(0.0f, 0.4f, 0)).Add(1, Rot(0.0f, 0.6f, 0)) });
        return a;
    }

    [Fact]
    public void MirroringTwiceRestoresTheOriginal()
    {
        var original = Sample();
        var mirrored = AnimationClipUtilities.Clone(original);

        AnimationClipUtilities.ApplyMirroring(mirrored);
        AnimationClipUtilities.ApplyMirroring(mirrored);

        foreach (var track in original.Tracks)
        {
            var other = Find(mirrored, track.NodeName!);
            for (int i = 0; i < track.Rotation!.Keys.Count; ++i)
            {
                Assert.Equal(track.Rotation.Keys[i].Time, other.Rotation!.Keys[i].Time);
                Assert.True(Quaternion.Dot(track.Rotation.Keys[i].Value, other.Rotation.Keys[i].Value) > 0.99999f);
            }
            if (track.Translation != null)
                Assert.Equal(track.Translation.Keys[1].Value, other.Translation!.Keys[1].Value);
        }
    }

    [Fact]
    public void MirroringSwapsLeftRightAndFlipsCenterBones()
    {
        var original = Sample();
        var mirrored = AnimationClipUtilities.CreateMirrored(original);

        Assert.Equal("run_mirror", mirrored.Name);
        Assert.Equal("run", original.Name);

        var rightKey = Find(original, "upperarm_r").Rotation!.Keys[1].Value;
        var leftOut = Find(mirrored, "upperarm_l").Rotation!.Keys[1].Value;
        Assert.True(Same(leftOut, new Quaternion(-rightKey.X, rightKey.Y, rightKey.Z, -rightKey.W)));

        // The center bone gets Y and Z negated; the hips position X is negated.
        var spine = Find(original, "spine_02").Rotation!.Keys[0].Value;
        Assert.True(Same(Find(mirrored, "spine_02").Rotation!.Keys[0].Value, new Quaternion(spine.X, -spine.Y, -spine.Z, spine.W)));
        Assert.Equal(-0.5f, Find(mirrored, "pelvis").Translation!.Keys[0].Value.X);
        Assert.Equal(0.25f, Find(mirrored, "pelvis").Translation!.Keys[0].Value.Z);
    }

    [Fact]
    public void Clone_IsIndependentOfTheOriginal()
    {
        var original = Sample();
        var clone = AnimationClipUtilities.Clone(original);

        AnimationClipUtilities.ScalePositionKeyframes(clone, 10f);
        AnimationClipUtilities.ApplyMirroring(clone);

        Assert.Equal(0.5f, Find(original, "pelvis").Translation!.Keys[0].Value.X);
        Assert.Equal(-5f, Find(clone, "pelvis").Translation!.Keys[0].Value.X);
    }

    [Fact]
    public void ArmExtensionWarp_PostMultipliesUpperArmsAroundZ()
    {
        var original = Sample();
        var warped = AnimationClipUtilities.Clone(original);

        AnimationClipUtilities.ApplyArmExtensionWarp(warped, 50f); // 0.5 rad

        var left = Find(original, "upperarm_l").Rotation!.Keys[0].Value;
        var expectedLeft = left * Quaternion.CreateFromAxisAngle(new Vector3(0, 0, -1), 0.5f);
        Assert.True(Same(Find(warped, "upperarm_l").Rotation!.Keys[0].Value, expectedLeft));

        var right = Find(original, "upperarm_r").Rotation!.Keys[1].Value;
        var expectedRight = right * Quaternion.CreateFromAxisAngle(new Vector3(0, 0, 1), 0.5f);
        Assert.True(Same(Find(warped, "upperarm_r").Rotation!.Keys[1].Value, expectedRight));

        // Other bones are untouched.
        Assert.True(Same(Find(warped, "spine_02").Rotation!.Keys[0].Value, Find(original, "spine_02").Rotation!.Keys[0].Value));
    }

    [Fact]
    public void ArmExtensionWarp_ZeroPercentChangesNothing()
    {
        var original = Sample();
        var warped = AnimationClipUtilities.Clone(original);
        AnimationClipUtilities.ApplyArmExtensionWarp(warped, 0f);
        Assert.True(Same(Find(warped, "upperarm_l").Rotation!.Keys[1].Value, Find(original, "upperarm_l").Rotation!.Keys[1].Value));
    }

    [Fact]
    public void CleanTrackData_KeepsRotationsAndTrackingBoneTranslationOnly()
    {
        var a = Sample();
        a.Tracks.Add(new AnimationTrack(null, "hand_l") { Translation = AnimationCurve.CreateVector3().Add(0, Vector3.One), Scale = AnimationCurve.CreateVector3().Add(0, Vector3.One) });
        Find(a, "calf_l").Translation = AnimationCurve.CreateVector3().Add(0, Vector3.One);
        Find(a, "calf_l").Scale = AnimationCurve.CreateVector3().Add(0, Vector3.One);

        AnimationClipUtilities.CleanTrackData(a, "pelvis");

        Assert.DoesNotContain(a.Tracks, _ => _.NodeName == "hand_l"); // only position/scale, so nothing left
        Assert.NotNull(Find(a, "pelvis").Translation);
        Assert.NotNull(Find(a, "pelvis").Rotation);
        Assert.Null(Find(a, "calf_l").Translation);
        Assert.Null(Find(a, "calf_l").Scale);
        Assert.NotNull(Find(a, "calf_l").Rotation);
    }

    [Fact]
    public void CleanTrackData_RootMotionClipsKeepRootPosition()
    {
        var a = new Animation("walk_RM");
        a.Tracks.Add(new AnimationTrack(null, "root") { Translation = AnimationCurve.CreateVector3().Add(0, Vector3.One) });
        var b = new Animation("walk");
        b.Tracks.Add(new AnimationTrack(null, "root") { Translation = AnimationCurve.CreateVector3().Add(0, Vector3.One) });

        AnimationClipUtilities.CleanTrackData(a, "pelvis");
        AnimationClipUtilities.CleanTrackData(b, "pelvis");

        Assert.Single(a.Tracks);
        Assert.Empty(b.Tracks);
    }

    [Fact]
    public void ScalePositionTrackingBone_ScalesOnlyThatBonesTranslation()
    {
        var a = Sample();
        AnimationClipUtilities.ScalePositionTrackingBone(a, "pelvis", 2f);
        Assert.Equal(new Vector3(1, 2, 0.5f), Find(a, "pelvis").Translation!.Keys[0].Value);

        var b = Sample();
        AnimationClipUtilities.ScalePositionTrackingBone(b, "pelvis", 1f);
        Assert.Equal(new Vector3(0.5f, 1, 0.25f), Find(b, "pelvis").Translation!.Keys[0].Value);
    }

    [Fact]
    public void ScalePositionKeyframes_ScalesEveryTranslation()
    {
        var a = Sample();
        AnimationClipUtilities.ScalePositionKeyframes(a, 0.5f);
        Assert.Equal(new Vector3(0.75f, 0.5f, 1), Find(a, "pelvis").Translation!.Keys[1].Value);
    }
}

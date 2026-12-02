using System.Numerics;
using MeshTopologyToolkit.Rigging.Clips;

namespace MeshTopologyToolkit.Tests.Rigging.Clips;

// Port of src/composer/ComposerClipBuilder.test.ts.
public class ClipComposerTests
{
    private const float Fps = 10f;
    private static readonly string[] AllBones = { "root", "pelvis", "spine_01", "upperarm_l", "thigh_l", "calf_l" };

    /// <summary>Small version of the human rig: root > pelvis > (spine_01 > upperarm_l), (thigh_l > calf_l).</summary>
    private static Node MakeSkeleton()
    {
        var nodes = AllBones.ToDictionary(n => n, n => new Node { Name = n });
        nodes["root"].AddChild(nodes["pelvis"]);
        nodes["pelvis"].AddChild(nodes["spine_01"]);
        nodes["pelvis"].AddChild(nodes["thigh_l"]);
        nodes["spine_01"].AddChild(nodes["upperarm_l"]);
        nodes["thigh_l"].AddChild(nodes["calf_l"]);
        return nodes["root"];
    }

    // A rotation around X by "marker" radians, so it is easy to tell which clip a track came from.
    private static Quaternion Marker(float marker) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, marker);

    private static AnimationTrack RotationTrack(string bone, Quaternion rotation, float duration)
    {
        var curve = AnimationCurve.CreateQuaternion().Add(0, rotation).Add(duration, rotation);
        return new AnimationTrack(null, bone) { Rotation = curve };
    }

    private static Animation ConstantRotations(string name, string[] bones, float marker, float duration)
    {
        var animation = new Animation(name);
        foreach (var bone in bones)
            animation.Tracks.Add(RotationTrack(bone, Marker(marker), duration));
        return animation;
    }

    private static Animation TranslationAnimation(string name, params (string Bone, float Duration, Vector3 From, Vector3 To)[] tracks)
    {
        var animation = new Animation(name);
        foreach (var (bone, duration, from, to) in tracks)
            animation.Tracks.Add(new AnimationTrack(null, bone) { Translation = AnimationCurve.CreateVector3().Add(0, from).Add(duration, to) });
        return animation;
    }

    private static AnimationTrack Find(Animation animation, string bone)
        => animation.Tracks.Single(_ => _.NodeName == bone);

    private static float Angle(Quaternion a, Quaternion b)
        => 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(Quaternion.Normalize(a), Quaternion.Normalize(b)))));

    private static ComposeClipOptions Options(Animation upper, Animation lower, ISet<string> names, UprightUpperBodyRig? rig = null)
        => new ComposeClipOptions(upper, lower, names, Fps, "combo") { UprightUpperBody = rig };

    private static readonly HashSet<string> UpperBodyBoneNames = ClipComposer.UpperBodyBoneNames(MakeSkeleton(), "spine_01");

    [Fact]
    public void UpperBodyBoneNames_IncludesRootAndEverythingBelow()
    {
        Assert.Equal(new[] { "spine_01", "upperarm_l" }, UpperBodyBoneNames.OrderBy(_ => _, StringComparer.Ordinal));
    }

    [Fact]
    public void UpperBodyBoneNames_EmptyWhenBoneMissing()
    {
        Assert.Empty(ClipComposer.UpperBodyBoneNames(MakeSkeleton(), "chest"));
    }

    [Fact]
    public void Compose_TakesUpperBonesFromUpperClipAndEverythingElseFromLowerClip()
    {
        var upper = ConstantRotations("wave", AllBones, 0.1f, 1);
        var lower = ConstantRotations("walk", AllBones, 0.9f, 1);

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));

        Assert.Equal(AllBones.Length, clip.Tracks.Count);
        Assert.True(Angle(Find(clip, "spine_01").Rotation!.Keys[0].Value, Marker(0.1f)) < 1e-3f);
        Assert.True(Angle(Find(clip, "upperarm_l").Rotation!.Keys[0].Value, Marker(0.1f)) < 1e-3f);
        Assert.True(Angle(Find(clip, "pelvis").Rotation!.Keys[0].Value, Marker(0.9f)) < 1e-3f);
        Assert.True(Angle(Find(clip, "calf_l").Rotation!.Keys[0].Value, Marker(0.9f)) < 1e-3f);
        Assert.Equal("combo", clip.Name);
    }

    [Fact]
    public void Compose_KeepsRootMotionAndHipHeightFromLowerClipOnly()
    {
        var upper = TranslationAnimation("wave", ("pelvis", 1, new Vector3(0, 5, 0), new Vector3(0, 5, 0)));
        var lower = TranslationAnimation("walk",
            ("root", 1, Vector3.Zero, new Vector3(0, 0, 2)),
            ("pelvis", 1, new Vector3(0, 1, 0), new Vector3(0, 1, 0)));

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));

        Assert.Equal(new[] { "pelvis", "root" }, clip.Tracks.Select(_ => _.NodeName!).OrderBy(_ => _, StringComparer.Ordinal));
        Assert.Equal(new Vector3(0, 1, 0), Find(clip, "pelvis").Translation!.Keys[0].Value);
        Assert.Equal(2f, Find(clip, "root").Translation!.Keys[10].Value.Z, 3);
    }

    [Fact]
    public void Compose_StretchesShorterUpperClipToLowerClipLength()
    {
        // The upper clip rises from 0 to 1 over half a second.
        var upper = TranslationAnimation("wave", ("spine_01", 0.5f, Vector3.Zero, new Vector3(1, 0, 0)));
        var lower = ConstantRotations("walk", new[] { "pelvis" }, 0f, 2);

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));
        var keys = Find(clip, "spine_01").Translation!.Keys;

        Assert.Equal(2f, clip.Duration);
        Assert.Equal(21, keys.Count); // 2 seconds at 10 fps, including the last frame
        Assert.Equal(0.25f, keys[5].Value.X, 3); // a quarter of the way through
        Assert.Equal(0.5f, keys[10].Value.X, 3); // halfway
        Assert.Equal(1f, keys[20].Value.X, 3); // ends together with the lower clip
    }

    [Fact]
    public void Compose_StretchesShorterLowerClipToUpperClipLength()
    {
        var upper = ConstantRotations("wave", new[] { "spine_01" }, 0.1f, 3);
        // The lower clip moves the root from 0 to 2 over one second.
        var lower = TranslationAnimation("walk", ("root", 1, Vector3.Zero, new Vector3(0, 0, 2)));

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));
        var keys = Find(clip, "root").Translation!.Keys;

        Assert.Equal(3f, clip.Duration);
        Assert.Equal(3f, keys[keys.Count - 1].Time, 3);
        Assert.Equal(1f, keys[15].Value.Z, 3); // halfway
        Assert.Equal(2f, keys[30].Value.Z, 3); // ends together with the upper clip
    }

    [Fact]
    public void Compose_UsesUpperClipLengthWhenLowerClipIsASinglePose()
    {
        var upper = ConstantRotations("wave", new[] { "spine_01" }, 0.1f, 1.5f);
        var lower = new Animation("pose");
        lower.Tracks.Add(new AnimationTrack(null, "pelvis") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Marker(0.9f)) });

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));

        Assert.Equal(1.5f, clip.Duration);
        Assert.True(Angle(Find(clip, "pelvis").Rotation!.Keys[15].Value, Marker(0.9f)) < 1e-3f);
    }

    [Fact]
    public void Compose_DoesNotChangeTheSourceClips()
    {
        var upper = ConstantRotations("wave", new[] { "spine_01" }, 0.1f, 1);
        var lower = ConstantRotations("walk", new[] { "pelvis" }, 0.9f, 1);

        ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames));

        Assert.Equal(new[] { 0f, 1f }, upper.Tracks[0].Rotation!.Keys.Select(_ => _.Time));
        Assert.Equal(new[] { 0f, 1f }, lower.Tracks[0].Rotation!.Keys.Select(_ => _.Time));
    }

    // ---- upright upper body ----

    // Turning the hips this far forward is roughly what a crouch does.
    private static readonly Quaternion HipsTilted = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 4);
    private static readonly Quaternion SpineTwist = Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 6);

    private static Quaternion FrameRotation(Animation clip, string bone, int frame) => Find(clip, bone).Rotation!.Keys[frame].Value;

    [Fact]
    public void Upright_FindsUpperBodyRootAndBonesBetweenItAndSkeletonRoot()
    {
        var rig = ClipComposer.CreateUprightUpperBodyRig(MakeSkeleton(), "spine_01");

        Assert.Equal("spine_01", rig!.UpperBodyRoot.Name);
        Assert.Equal(new[] { "pelvis" }, rig.ParentChain.Select(_ => _.Name));
        Assert.Null(ClipComposer.CreateUprightUpperBodyRig(MakeSkeleton(), "chest"));
    }

    [Fact]
    public void Upright_KeepsUpperBodyFacingTheWayItDidInTheUpperClip()
    {
        var rig = ClipComposer.CreateUprightUpperBodyRig(MakeSkeleton(), "spine_01");
        var upper = new Animation("wave");
        upper.Tracks.Add(RotationTrack("spine_01", SpineTwist, 1));
        var lower = new Animation("crouch");
        lower.Tracks.Add(RotationTrack("pelvis", HipsTilted, 1));

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames, rig));

        // The hips still tilt, but hips * spine ends up where the upper clip had it (upper clip hips are at rest).
        var pelvis = FrameRotation(clip, "pelvis", 5);
        var spine = FrameRotation(clip, "spine_01", 5);
        Assert.True(Angle(pelvis, HipsTilted) < 1e-3f);
        Assert.True(Angle(pelvis * spine, SpineTwist) < 1e-3f);
    }

    [Fact]
    public void Upright_MakesNoDifferenceWhenBothClipsHaveTheSameHips()
    {
        var rig = ClipComposer.CreateUprightUpperBodyRig(MakeSkeleton(), "spine_01");
        var upper = new Animation("wave");
        upper.Tracks.Add(RotationTrack("pelvis", HipsTilted, 1));
        upper.Tracks.Add(RotationTrack("spine_01", SpineTwist, 1));
        var lower = new Animation("walk");
        lower.Tracks.Add(RotationTrack("pelvis", HipsTilted, 1));

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames, rig));

        Assert.True(Angle(FrameRotation(clip, "spine_01", 3), SpineTwist) < 1e-3f);
    }

    [Fact]
    public void Upright_AddsUpperBodyRootTrackWhenUpperClipHasNone()
    {
        var rig = ClipComposer.CreateUprightUpperBodyRig(MakeSkeleton(), "spine_01");
        var upper = new Animation("wave");
        upper.Tracks.Add(RotationTrack("upperarm_l", SpineTwist, 1));
        var lower = new Animation("crouch");
        lower.Tracks.Add(RotationTrack("pelvis", HipsTilted, 1));

        var clip = ClipComposer.Compose(Options(upper, lower, UpperBodyBoneNames, rig));

        // The spine cancels the hip tilt, so the upper body stays at its rest orientation.
        Assert.True(Angle(FrameRotation(clip, "spine_01", 0), Quaternion.Inverse(HipsTilted)) < 1e-3f);
    }

    [Fact]
    public void FrameTimes_LastFrameLandsOnDuration()
    {
        // 10.5 frames rounds up (like JavaScript's Math.round), and the last frame is clamped to the duration.
        var times = ClipComposer.FrameTimes(1.05f, 10f);
        Assert.Equal(12, times.Length);
        Assert.Equal(1.05f, times[^1]);
        Assert.Equal(0f, times[0]);
    }
}

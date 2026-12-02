using System.Numerics;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Viewer.Playback;
using Animation = MeshTopologyToolkit.Animation;

namespace MeshTopologyToolkit.Tests.Viewer;

public class AnimationPlayerTests
{
    private const string SimpleSkinResource = "MeshTopologyToolkit.Tests.samples.kronos.SimpleSkin.gltf";

    internal static FileContainer ReadSimpleSkin()
    {
        var fileFormat = new GltfFileFormat();
        Assert.True(fileFormat.TryRead(StreamFileSystemEntry.FromEmbeddedResource(typeof(AnimationPlayerTests).Assembly, SimpleSkinResource), out var content));
        return content;
    }

    private static (FileContainer Content, AnimationPlayer Player, Node Bone) Create()
    {
        var content = ReadSimpleSkin();
        var player = new AnimationPlayer(content.Scenes[0], content.Animations.ToList());
        var bone = content.Animations[0].Tracks.Select(t => t.Target!).First();
        return (content, player, bone);
    }

    private static Quaternion Rot(Node n) => n.Transform.ToTRS().Rotation;

    [Fact]
    public void StartsStoppedWithNoClip()
    {
        var (_, player, _) = Create();
        Assert.Equal(-1, player.CurrentIndex);
        Assert.Null(player.Current);
        Assert.False(player.IsPlaying);
        Assert.Equal(0f, player.Duration);
        Assert.False(player.Update(0.1f));
    }

    [Fact]
    public void PlayStartsAtZeroAndAdvances()
    {
        var (_, player, bone) = Create();
        var rest = Rot(bone);
        int changed = 0;
        player.PoseChanged += () => changed++;

        player.Play(0);
        Assert.True(player.IsPlaying);
        Assert.Equal(0f, player.Time);
        Assert.True(player.Duration > 0f);
        Assert.Equal(1, changed);

        Assert.True(player.Update(player.Duration * 0.3f));
        Assert.Equal(player.Duration * 0.3f, player.Time, 4);
        Assert.Equal(2, changed);
        Assert.True(Quaternion.Dot(rest, Rot(bone)) < 0.9999f, "the bone should have rotated away from the rest pose");
    }

    [Fact]
    public void LoopWraps()
    {
        var (_, player, _) = Create();
        player.Loop = true;
        player.Play(0);
        float d = player.Duration;
        player.Update(d * 1.25f);
        Assert.True(player.IsPlaying);
        Assert.Equal(d * 0.25f, player.Time, 3);
    }

    [Fact]
    public void NoLoopClampsAndStops()
    {
        var (_, player, bone) = Create();
        player.Loop = false;
        player.Play(0);
        float d = player.Duration;
        Assert.True(player.Update(d * 3f));
        Assert.Equal(d, player.Time);
        Assert.False(player.IsPlaying);
        var endRotation = Rot(bone);
        Assert.False(player.Update(1f));
        Assert.Equal(endRotation, Rot(bone));

        // Resume from the end restarts.
        player.Resume();
        Assert.True(player.IsPlaying);
        Assert.Equal(0f, player.Time);
    }

    [Fact]
    public void SeekClampsOrWraps()
    {
        var (_, player, _) = Create();
        player.Play(0);
        player.Pause();
        float d = player.Duration;

        player.Loop = false;
        player.Seek(d + 5f);
        Assert.Equal(d, player.Time);
        player.Seek(-1f);
        Assert.Equal(0f, player.Time);

        player.Loop = true;
        player.Seek(d * 1.5f);
        Assert.Equal(d * 0.5f, player.Time, 3);
        player.Seek(-d * 0.25f);
        Assert.Equal(d * 0.75f, player.Time, 3);
        player.Seek(d);
        Assert.Equal(d, player.Time);
    }

    [Fact]
    public void SpeedScalesTimeAndNegativeReverses()
    {
        var (_, player, _) = Create();
        player.Speed = 0.5f;
        player.Play(0);
        player.Update(1f);
        Assert.Equal(0.5f, player.Time, 4);

        player.Speed = -1f;
        player.Loop = false;
        player.Update(0.25f);
        Assert.Equal(0.25f, player.Time, 4);
        player.Update(10f);
        Assert.Equal(0f, player.Time);
        Assert.False(player.IsPlaying);
    }

    [Fact]
    public void PauseStopsAdvancing()
    {
        var (_, player, _) = Create();
        player.Play(0);
        player.Update(0.3f);
        player.Pause();
        Assert.False(player.Update(0.3f));
        Assert.Equal(0.3f, player.Time, 4);
        player.Resume();
        Assert.True(player.Update(0.1f));
        Assert.Equal(0.4f, player.Time, 4);
    }

    [Fact]
    public void StopRestoresRestPoseExactly()
    {
        var (_, player, bone) = Create();
        var restTransform = bone.Transform;
        var restTrs = restTransform.ToTRS();
        player.Play(0);
        player.Update(player.Duration * 0.4f);
        Assert.NotEqual(restTrs.Rotation, Rot(bone));

        int changed = 0;
        player.PoseChanged += () => changed++;
        player.Stop();
        Assert.Equal(1, changed);
        Assert.Same(restTransform, bone.Transform);
        Assert.Equal(-1, player.CurrentIndex);
        Assert.False(player.IsPlaying);
        Assert.Equal(0f, player.Time);
    }

    [Fact]
    public void SwitchingClipsRestoresRestPoseFirst()
    {
        var content = ReadSimpleSkin();
        var original = content.Animations[0];
        var bone = original.Tracks[0].Target!;
        var restTransform = bone.Transform;
        var restTrs = restTransform.ToTRS();

        // A second clip that animates only translation: the rotation must come back to rest.
        var second = new Animation("move");
        var track = new AnimationTrack(bone);
        var curve = AnimationCurve.CreateVector3();
        curve.Add(0f, new Vector3(0, 1, 0));
        curve.Add(1f, new Vector3(0, 2, 0));
        track.Translation = curve;
        second.Tracks.Add(track);

        var player = new AnimationPlayer(content.Scenes[0], new[] { original, second });
        player.Play(0);
        player.Update(original.Duration * 0.3f);
        Assert.NotEqual(restTrs.Rotation, Rot(bone));

        player.Play(1);
        Assert.Equal(1, player.CurrentIndex);
        Assert.Equal(0f, player.Time);
        Assert.Equal(restTrs.Rotation, Rot(bone));

        player.Update(0.5f);
        Assert.Equal(1.5f, bone.Transform.ToTRS().Translation.Y, 4);
        Assert.Equal(restTrs.Rotation, Rot(bone));
    }

    [Fact]
    public void PlayRejectsBadIndex()
    {
        var (_, player, _) = Create();
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Play(5));
        Assert.Throws<ArgumentOutOfRangeException>(() => player.Play(-1));
    }
}

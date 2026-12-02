using System.Numerics;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Viewer.Playback;
using Animation = MeshTopologyToolkit.Animation;

namespace MeshTopologyToolkit.Tests.Viewer;

public class AnimationImportExportTests
{
    private static Quaternion Rot(Node n) => n.Transform.ToTRS().Rotation;

    /// <summary>A small named rig (the Kronos SimpleSkin sample has unnamed nodes, which cannot be matched by name).</summary>
    private static FileContainer MakeRig(params string[] clipNames)
    {
        var scene = new Scene("rig");
        var hip = new Node("hip");
        var spine = new Node("spine") { Transform = new TRSTransform(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One) };
        var head = new Node("head") { Transform = new TRSTransform(new Vector3(0, 1, 0), Quaternion.Identity, Vector3.One) };
        scene.AddChild(hip);
        hip.AddChild(spine);
        spine.AddChild(head);

        var container = new FileContainer();
        container.Add(scene);
        foreach (var name in clipNames)
        {
            var clip = new Animation(name);
            foreach (var bone in new[] { hip, spine })
            {
                clip.Tracks.Add(new AnimationTrack(bone)
                {
                    Rotation = AnimationCurve.CreateQuaternion()
                        .Add(0, Quaternion.Identity)
                        .Add(1, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 1f)),
                });
            }
            container.Add(clip);
        }
        return container;
    }

    [Fact]
    public void DetachKeepsNamesAndClearsTargets()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var source = content.Animations[0];
        Assert.All(source.Tracks, t => Assert.NotNull(t.Target));

        var detached = AnimationImport.Detach(source, "Copy");

        Assert.Equal("Copy", detached.Name);
        Assert.Equal(source.Tracks.Count, detached.Tracks.Count);
        Assert.All(detached.Tracks, t => Assert.Null(t.Target));
        Assert.Equal(source.Tracks.Select(t => t.NodeName), detached.Tracks.Select(t => t.NodeName));
        Assert.Equal(source.Duration, detached.Duration, 5);
        // The source stays bound.
        Assert.All(source.Tracks, t => Assert.NotNull(t.Target));
    }

    [Fact]
    public void AddClipsBindsToTheNodesOfTheTarget()
    {
        var source = MakeRig("walk", "run");
        var target = MakeRig("idle");
        int before = target.Animations.Count;

        var result = AnimationImport.AddClips(target, target.Scenes[0], source.Animations, "walk");

        Assert.Equal(source.Animations.Count, result.ClipsAdded);
        Assert.Equal(before + result.ClipsAdded, target.Animations.Count);
        Assert.Equal(0, result.TracksUnmatched);
        var added = result.Added[0];
        var targetNodes = new HashSet<Node>(new[] { target.Scenes[0] }.Concat(target.Scenes[0].VisitAllChildren()));
        Assert.All(added.Tracks, t => Assert.Contains(t.Target!, targetNodes));
    }

    [Fact]
    public void AddedClipNamesAreUnique()
    {
        var source = MakeRig("walk");
        var target = MakeRig("walk");

        AnimationImport.AddClips(target, target.Scenes[0], source.Animations);
        AnimationImport.AddClips(target, target.Scenes[0], source.Animations);

        var names = target.Animations.Select(a => a.Name).ToList();
        Assert.Equal(new[] { "walk", "walk (2)", "walk (3)" }, names);
    }

    [Fact]
    public void UnmatchedTracksAreDroppedAndReported()
    {
        var target = MakeRig();
        var clip = new Animation("mixed");
        clip.Tracks.Add(new AnimationTrack(null, "spine") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Quaternion.Identity).Add(1, Quaternion.Identity) });
        clip.Tracks.Add(new AnimationTrack(null, "NoSuchBone") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Quaternion.Identity) });

        var result = AnimationImport.AddClips(target, target.Scenes[0], new[] { clip });

        Assert.Equal(1, result.ClipsAdded);
        Assert.Equal(1, result.TracksMatched);
        Assert.Equal(1, result.TracksUnmatched);
        Assert.Equal(new[] { "NoSuchBone" }, result.UnmatchedNodes);
        Assert.Single(result.Added[0].Tracks);
    }

    [Fact]
    public void ClipWithoutMatchingTracksIsSkipped()
    {
        var target = MakeRig("idle");
        int before = target.Animations.Count;
        var clip = new Animation("alien");
        clip.Tracks.Add(new AnimationTrack(null, "NoSuchBone") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Quaternion.Identity) });

        var result = AnimationImport.AddClips(target, target.Scenes[0], new[] { clip });

        Assert.Equal(0, result.ClipsAdded);
        Assert.Equal(new[] { "alien" }, result.Skipped);
        Assert.Equal(before, target.Animations.Count);
        Assert.Contains("No clips imported", result.Describe("x.fbx"));
    }

    [Fact]
    public void SkeletonContainerHasNoMeshesAndRetargetsTracks()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();

        var container = AnimationExport.BuildSkeletonContainer(content.Scenes[0], content.Animations);

        Assert.Single(container.Scenes);
        Assert.Empty(container.Meshes);
        var original = new[] { content.Scenes[0] }.Concat(content.Scenes[0].VisitAllChildren()).ToList();
        var copy = new[] { container.Scenes[0] }.Concat(container.Scenes[0].VisitAllChildren()).ToList();
        Assert.Equal(original.Select(n => n.Name), copy.Select(n => n.Name));
        Assert.All(copy, n => Assert.Null(n.Mesh));
        Assert.Equal(content.Animations.Count, container.Animations.Count);
        Assert.Equal(content.Animations[0].Tracks.Count, container.Animations[0].Tracks.Count);
        var copySet = new HashSet<Node>(copy);
        Assert.All(container.Animations[0].Tracks, t => Assert.Contains(t.Target!, copySet));
        // The original scene is untouched.
        Assert.All(content.Animations[0].Tracks, t => Assert.Contains(t.Target!, new HashSet<Node>(original)));
    }

    [Fact]
    public void SkeletonRoundTripsThroughGlb()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var container = AnimationExport.BuildSkeletonContainer(content.Scenes[0], content.Animations);
        var path = Path.Combine(Path.GetTempPath(), $"mtk-anim-{Guid.NewGuid():N}.glb");
        try
        {
            var format = new GltfFileFormat();
            Assert.True(format.TryWrite(new FileSystemEntry(path), container));
            Assert.True(format.TryRead(new FileSystemEntry(path), out var back));

            Assert.Equal(content.Animations.Count, back.Animations.Count);
            Assert.Equal(content.Animations[0].Tracks.Count, back.Animations[0].Tracks.Count);
            Assert.Equal(content.Animations[0].Duration, back.Animations[0].Duration, 3);
            Assert.Empty(back.Meshes);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void ExportedClipCanBeImportedBackOntoTheModel()
    {
        var content = MakeRig("walk");
        var container = AnimationExport.BuildSkeletonContainer(content.Scenes[0], content.Animations);
        var target = MakeRig();

        var result = AnimationImport.AddClips(target, target.Scenes[0], container.Animations);

        Assert.Equal(container.Animations.Count, result.ClipsAdded);
        Assert.Equal(2, result.TracksMatched);
        Assert.Equal(0, result.TracksUnmatched);
    }

    [Fact]
    public void UnnamedNodesAreReportedAsUnmatched()
    {
        var source = AnimationPlayerTests.ReadSimpleSkin();
        var target = AnimationPlayerTests.ReadSimpleSkin();

        var result = AnimationImport.AddClips(target, target.Scenes[0], source.Animations);

        Assert.Equal(0, result.ClipsAdded);
        Assert.Contains("(unnamed)", result.UnmatchedNodes);
    }

    [Fact]
    public void WithRestPoseRestoresThePoseAfterwards()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var player = new AnimationPlayer(content.Scenes[0], content.Animations.ToList());
        var bone = content.Animations[0].Tracks.Select(t => t.Target!).First();
        var rest = Rot(bone);

        player.Play(0);
        player.Seek(player.Duration * 0.3f);
        var animated = Rot(bone);
        Assert.NotEqual(rest, animated);
        float time = player.Time;

        Quaternion during = default;
        player.WithRestPose(() => during = Rot(bone));

        Assert.Equal(rest, during);
        Assert.Equal(animated, Rot(bone));
        Assert.Equal(time, player.Time);
        Assert.True(player.IsPlaying);
    }

    [Fact]
    public void WithRestPoseRestoresThePoseWhenTheActionThrows()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var player = new AnimationPlayer(content.Scenes[0], content.Animations.ToList());
        var bone = content.Animations[0].Tracks.Select(t => t.Target!).First();
        player.Play(0);
        player.Seek(player.Duration * 0.3f);
        var animated = Rot(bone);

        Assert.Throws<InvalidOperationException>(() => player.WithRestPose(() => throw new InvalidOperationException()));

        Assert.Equal(animated, Rot(bone));
    }
}

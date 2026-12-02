using System.Numerics;
using MeshTopologyToolkit.Rigging.Retargeting;

namespace MeshTopologyToolkit.Tests.Rigging.Retargeting;

public class TrackRenameRetargeterTests
{
    private static Animation Source()
    {
        var a = new Animation("clip");
        a.Tracks.Add(new AnimationTrack(null, "x")
        {
            Rotation = AnimationCurve.CreateQuaternion().Add(0, Quaternion.Identity).Add(1, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1)),
            Translation = AnimationCurve.CreateVector3().Add(0, Vector3.Zero).Add(1, Vector3.One),
        });
        a.Tracks.Add(new AnimationTrack(null, "unmapped") { Rotation = AnimationCurve.CreateQuaternion().Add(0, Quaternion.Identity) });
        return a;
    }

    [Fact]
    public void RenamesTracksAndDropsUnmappedBones()
    {
        var mapping = new Dictionary<string, string> { ["A"] = "x" };

        var result = TrackRenameRetargeter.Retarget(Source(), mapping);

        var track = Assert.Single(result.Tracks);
        Assert.Equal("A", track.NodeName);
        Assert.Equal(2, track.Rotation!.Keys.Count);
        Assert.Equal(Vector3.One, track.Translation!.Keys[1].Value);
    }

    [Fact]
    public void OneSourceBoneCanDriveSeveralTargetBones()
    {
        var mapping = new List<KeyValuePair<string, string>> { new("A", "x"), new("B", "x") };

        var result = TrackRenameRetargeter.Retarget(Source(), mapping);

        Assert.Equal(new[] { "A", "B" }, result.Tracks.Select(_ => _.NodeName!));
        Assert.NotSame(result.Tracks[0].Rotation, result.Tracks[1].Rotation);
    }

    [Fact]
    public void BindsToTargetSkeletonWhenGiven()
    {
        var root = new Node { Name = "A" };

        var result = TrackRenameRetargeter.Retarget(Source(), new Dictionary<string, string> { ["A"] = "x" }, root);

        Assert.Same(root, result.Tracks[0].Target);
    }

    [Fact]
    public void WithoutMappingsReturnsACopyOfTheSource()
    {
        var source = Source();

        var result = TrackRenameRetargeter.Retarget(source, new Dictionary<string, string>());

        Assert.Equal(2, result.Tracks.Count);
        Assert.NotSame(source.Tracks[0].Rotation, result.Tracks[0].Rotation);
    }

    [Fact]
    public void ReverseMappingHelpers()
    {
        var mapping = new List<KeyValuePair<string, string>> { new("A", "x"), new("B", "x"), new("C", "y") };

        var oneToMany = TrackRenameRetargeter.ReverseBoneMapping(mapping);
        Assert.Equal(new[] { "A", "B" }, oneToMany["x"]);
        Assert.Equal(new[] { "C" }, oneToMany["y"]);

        var oneToOne = TrackRenameRetargeter.ReverseBoneMappingOneToOne(mapping);
        Assert.Equal("A", oneToOne["x"]); // first wins
    }

    [Fact]
    public void AreBoneNamesIdentical()
    {
        var a = new Node { Name = "root" };
        a.AddChild(new Node { Name = "hips" });
        a.AddChild(new Node { Name = "extra" });
        var b = new Node { Name = "root" };
        b.AddChild(new Node { Name = "hips" });
        var c = new Node { Name = "root" };
        c.AddChild(new Node { Name = "other" });

        Assert.True(TrackRenameRetargeter.AreBoneNamesIdentical(a, b));
        Assert.False(TrackRenameRetargeter.AreBoneNamesIdentical(a, c));
    }
}

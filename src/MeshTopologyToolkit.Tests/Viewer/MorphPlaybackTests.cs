using System.Numerics;
using MeshTopologyToolkit.Tests.Morph;
using MeshTopologyToolkit.Viewer.Playback;
using MeshTopologyToolkit.Viewer.Rendering;
using Animation = MeshTopologyToolkit.Animation;

namespace MeshTopologyToolkit.Tests.Viewer;

public class MorphPlaybackTests
{
    [Fact]
    public void VertexDataIsDeformedLikeTheBlender()
    {
        var mesh = MorphTargetTests.BuildMesh();
        var data = MeshVertexData.Build(mesh);
        Assert.True(data.HasMorph);

        var vertices = new float[data.Vertices.Length];
        var weights = new float[] { 0.5f, 1f };
        data.ApplyMorph(weights, vertices);

        var positions = new Vector3[4];
        var normals = new Vector3[4];
        MorphBlender.Blend(mesh, weights, positions, normals);
        for (int i = 0; i < 4; i++)
        {
            int o = i * MeshVertexData.FloatsPerVertex;
            var position = new Vector3(vertices[o + MeshVertexData.PositionOffset], vertices[o + MeshVertexData.PositionOffset + 1], vertices[o + MeshVertexData.PositionOffset + 2]);
            var normal = new Vector3(vertices[o + MeshVertexData.NormalOffset], vertices[o + MeshVertexData.NormalOffset + 1], vertices[o + MeshVertexData.NormalOffset + 2]);
            Assert.True(Vector3.Distance(positions[i], position) < 1e-6f);
            Assert.True(Vector3.Distance(normals[i], normal) < 1e-6f);
        }

        // Everything but positions and normals is copied from the bind pose.
        Assert.Equal(data.Vertices[MeshVertexData.WeightsOffset], vertices[MeshVertexData.WeightsOffset]);
    }

    [Fact]
    public void MeshWithoutTargetsHasNoMorph()
    {
        var mesh = new UnifiedIndexedMesh(new[] { 0, 1, 2 }, (MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { Vector3.Zero, Vector3.UnitX, Vector3.UnitY })).WithTriangleList();
        Assert.False(MeshVertexData.Build(mesh).HasMorph);
    }

    private static (AnimationPlayer Player, Node Node) CreatePlayer()
    {
        var content = new FileContainer();
        content.AddSingleMeshScene(MorphTargetTests.BuildMesh());
        var node = content.Scenes[0].Children[0];
        var animation = new Animation("Wobble");
        animation.Tracks.Add(new AnimationTrack(node, node.Name) { MorphWeights = new MorphWeightCurve().Add(0f, 0f, 0f).Add(2f, 1f, 0.5f) });
        content.Add(animation);
        return (new AnimationPlayer(content.Scenes[0], content.Animations.ToList()), node);
    }

    [Fact]
    public void PlayerWritesMorphWeightsOfTheNode()
    {
        var (player, node) = CreatePlayer();
        Assert.Null(node.MorphWeights);

        player.Play(0);
        player.Seek(1f);
        Assert.NotNull(node.MorphWeights);
        Assert.Equal(0.5f, node.MorphWeights![0], 1e-5f);
        Assert.Equal(0.25f, node.MorphWeights[1], 1e-5f);

        player.Seek(2f);
        Assert.Equal(new[] { 1f, 0.5f }, node.MorphWeights);
    }

    [Fact]
    public void StopRestoresTheRestWeights()
    {
        var (player, node) = CreatePlayer();
        player.Play(0);
        player.Seek(1f);
        Assert.NotNull(node.MorphWeights);

        player.Stop();
        Assert.Null(node.MorphWeights);
    }

    [Fact]
    public void RestWeightsTheNodeHadBeforePlaybackComeBack()
    {
        var (player, node) = CreatePlayer();
        node.MorphWeights = new[] { 0.25f, 0.75f };
        // The player remembered the weights when it was created, so rebuild it the way the viewer does after loading.
        var content = new FileContainer();
        var clip = new Animation("Clip");
        clip.Tracks.Add(new AnimationTrack(node, node.Name) { MorphWeights = new MorphWeightCurve().Add(0f, 1f, 1f).Add(1f, 0f, 0f) });
        var rebuilt = new AnimationPlayer(node, new[] { clip });

        rebuilt.Play(0);
        rebuilt.Seek(1f);
        Assert.Equal(new[] { 0f, 0f }, node.MorphWeights);
        rebuilt.Stop();
        Assert.Equal(new[] { 0.25f, 0.75f }, node.MorphWeights);
    }
}

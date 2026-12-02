using System.Numerics;
using MeshTopologyToolkit.Viewer.Playback;

namespace MeshTopologyToolkit.Tests.Viewer;

public class ScenePoseTests
{
    private static bool Near(Matrix4x4 a, Matrix4x4 b, float eps = 1e-5f)
    {
        return MathF.Abs(a.M11 - b.M11) < eps && MathF.Abs(a.M12 - b.M12) < eps && MathF.Abs(a.M13 - b.M13) < eps && MathF.Abs(a.M14 - b.M14) < eps
            && MathF.Abs(a.M21 - b.M21) < eps && MathF.Abs(a.M22 - b.M22) < eps && MathF.Abs(a.M23 - b.M23) < eps && MathF.Abs(a.M24 - b.M24) < eps
            && MathF.Abs(a.M31 - b.M31) < eps && MathF.Abs(a.M32 - b.M32) < eps && MathF.Abs(a.M33 - b.M33) < eps && MathF.Abs(a.M34 - b.M34) < eps
            && MathF.Abs(a.M41 - b.M41) < eps && MathF.Abs(a.M42 - b.M42) < eps && MathF.Abs(a.M43 - b.M43) < eps && MathF.Abs(a.M44 - b.M44) < eps;
    }

    private static List<Vector3> Skinned(FileContainer content, ScenePose pose)
    {
        var result = new List<Vector3>();
        foreach (var node in content.Scenes[0].VisitAllChildren())
        {
            var reference = node.Mesh;
            if (reference?.Skin == null)
                continue;
            var mesh = reference.Mesh;
            var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
            var joints = mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
            var weights = mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
            var pi = mesh.GetAttributeIndices(MeshAttributeKey.Position);
            var ji = mesh.GetAttributeIndices(MeshAttributeKey.Joints);
            var wi = mesh.GetAttributeIndices(MeshAttributeKey.Weights);
            var matrices = new Matrix4x4[reference.Skin.Joints.Count];
            Assert.True(pose.TryGetSkinMatrices(reference.Skin, matrices));
            for (int c = 0; c < pi.Count; ++c)
                result.Add(SkinningMath.SkinPosition(positions[pi[c]], joints[ji[c]], weights[wi[c]], matrices));
        }
        return result;
    }

    [Fact]
    public void WorldMatricesMatchNodeWorldTransform()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var scene = content.Scenes[0];
        var player = new AnimationPlayer(scene, content.Animations.ToList());
        player.Play(0);
        player.Update(player.Duration * 0.37f);

        var pose = new ScenePose(scene);
        int count = 0;
        foreach (var node in scene.VisitAllChildren())
        {
            Assert.True(Near(node.GetWorldSpaceTransform().ToMatrix(), pose.GetWorld(node)), $"node {node.Name}");
            ++count;
        }
        Assert.True(count >= 3);
    }

    [Fact]
    public void CacheChangesOnlyOnUpdate()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var scene = content.Scenes[0];
        var pose = new ScenePose(scene);
        var joint = content.Skins[0].Joints[1];
        var before = pose.GetWorld(joint);

        joint.Transform = new TRSTransform(new Vector3(3, 4, 5), Quaternion.Identity, Vector3.One);
        Assert.True(Near(before, pose.GetWorld(joint)), "cache must not change until Update");

        pose.Update();
        Assert.True(Near(joint.GetWorldSpaceTransform().ToMatrix(), pose.GetWorld(joint)));
        Assert.False(Near(before, pose.GetWorld(joint)));
    }

    [Fact]
    public void SkinMatricesTooSmallDestinationIsRejected()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var pose = new ScenePose(content.Scenes[0]);
        Assert.False(pose.TryGetSkinMatrices(content.Skins[0], new Matrix4x4[1]));
    }

    [Fact]
    public void BindPoseSkinMatricesAreIdentityAndVerticesUnchanged()
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var skin = content.Skins[0];
        var pose = new ScenePose(content.Scenes[0]);
        var matrices = new Matrix4x4[skin.Joints.Count];
        Assert.True(pose.TryGetSkinMatrices(skin, matrices));
        foreach (var m in matrices)
            Assert.True(Near(m, Matrix4x4.Identity), m.ToString());

        // glTF: the transform of the skinned mesh node is ignored; at the bind pose the skinned vertices are the stored positions.
        var skinnedNode = content.Scenes[0].VisitAllChildren().Single(n => n.Mesh?.Skin != null);
        var mesh = skinnedNode.Mesh!.Mesh;
        var positions = mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var pi = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var skinned = Skinned(content, pose);
        Assert.Equal(pi.Count, skinned.Count);
        for (int c = 0; c < pi.Count; ++c)
            Assert.True(Vector3.Distance(positions[pi[c]], skinned[c]) < 1e-5f, $"corner {c}");
    }

    [Theory]
    [InlineData(0.25f)]
    [InlineData(0.3f)]
    [InlineData(0.9f)]
    public void AnimatedSkinMatchesReferenceLinearBlendSkinning(float fraction)
    {
        var content = AnimationPlayerTests.ReadSimpleSkin();
        var scene = content.Scenes[0];
        var animation = content.Animations[0];
        var player = new AnimationPlayer(scene, content.Animations.ToList());
        player.Play(0);
        player.Pause();
        float t = animation.Duration * fraction;
        player.Seek(t);
        var pose = new ScenePose(scene);

        var actual = Skinned(content, pose);

        // The reference evaluates the original (un-animated) nodes through the track curves.
        var referenceContent = AnimationPlayerTests.ReadSimpleSkin();
        var referenceClip = referenceContent.Animations[0];
        var reference = FbxSkinAnimationTests.SkinnedPositions(referenceContent, referenceClip, referenceClip.StartTime + t);

        Assert.Equal(reference.Count, actual.Count);
        float max = 0f;
        for (int i = 0; i < actual.Count; ++i)
            max = MathF.Max(max, Vector3.Distance(reference[i], actual[i]));
        Assert.True(max < 1e-4f, $"max deviation {max}");

        // And the pose really deformed the mesh compared to the bind pose.
        var bindContent = AnimationPlayerTests.ReadSimpleSkin();
        var bind = Skinned(bindContent, new ScenePose(bindContent.Scenes[0]));
        float moved = 0f;
        for (int i = 0; i < bind.Count; ++i)
            moved = MathF.Max(moved, Vector3.Distance(bind[i], actual[i]));
        Assert.True(moved > 1e-3f, "animation should move vertices");
    }

    [Fact]
    public void PackBoneRowsMatchesMatrixTransform()
    {
        var matrices = new[]
        {
            Matrix4x4.CreateFromYawPitchRoll(0.3f, -0.7f, 1.1f) * Matrix4x4.CreateScale(1.5f, 0.5f, 2f) * Matrix4x4.CreateTranslation(1, -2, 3),
            Matrix4x4.CreateRotationX(2f) * Matrix4x4.CreateTranslation(-4, 5, 0.5f),
        };
        var packed = new float[matrices.Length * ScenePose.FloatsPerBone];
        ScenePose.PackBoneRows(matrices, packed);
        Assert.Equal(12, ScenePose.FloatsPerBone);

        var p = new Vector3(0.3f, -1.2f, 2.5f);
        for (int b = 0; b < matrices.Length; ++b)
        {
            Vector4 Row(int r) => new Vector4(packed[b * 12 + r * 4], packed[b * 12 + r * 4 + 1], packed[b * 12 + r * 4 + 2], packed[b * 12 + r * 4 + 3]);
            var p4 = new Vector4(p, 1f);
            var viaRows = new Vector3(Vector4.Dot(p4, Row(0)), Vector4.Dot(p4, Row(1)), Vector4.Dot(p4, Row(2)));
            Assert.True(Vector3.Distance(viaRows, Vector3.Transform(p, matrices[b])) < 1e-4f, $"bone {b}");
        }
    }

    [Fact]
    public void PackBoneRowsRejectsSmallDestination()
    {
        Assert.Throws<ArgumentException>(() => ScenePose.PackBoneRows(new[] { Matrix4x4.Identity }, new float[11]));
    }

    [Fact]
    public void SkinPositionSkipsZeroWeightsAndBlends()
    {
        var m = new[] { Matrix4x4.CreateTranslation(2, 0, 0), Matrix4x4.CreateTranslation(0, 4, 0) };
        // Joint index 99 has zero weight and must not be touched.
        var r = SkinningMath.SkinPosition(Vector3.Zero, new Vector4(0, 1, 99, 99), new Vector4(0.5f, 0.5f, 0, 0), m);
        Assert.True(Vector3.Distance(r, new Vector3(1, 2, 0)) < 1e-6f);
    }
}

using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Tests.Rigging.Skeletons;

public class SkeletonHelperTests
{
    private static Node Human() => RigTemplates.LoadSkeleton(SkeletonType.Human);

    private static Node FindRootBone(Node scene) => scene.VisitAllChildren().First(n => n.Name == "root");

    [Fact]
    public void QuaternionMultiplyIsHamiltonProduct()
    {
        // 90 degrees about Z, then 90 degrees about X (applied to a vector: first Z, then X) is a * b with a = X, b = Z.
        var rz = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2);
        var rx = Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2);
        var v = Vector3.Transform(Vector3.UnitX, rx * rz);
        // Z first: X -> Y; then X axis rotation: Y -> Z.
        Assert.True(Vector3.Distance(v, Vector3.UnitZ) < 1e-5f, v.ToString());
    }

    [Fact]
    public void EulerRoundTrip()
    {
        var e = new Vector3(0.3f, -0.7f, 1.1f);
        var back = EulerXyz.FromQuaternion(EulerXyz.ToQuaternion(e));
        Assert.True(Vector3.Distance(e, back) < 1e-5f, back.ToString());
    }

    [Fact]
    public void FromSwingMapsVectors()
    {
        foreach (var (a, b) in new[]
        {
            (Vector3.UnitX, Vector3.UnitY),
            (Vector3.UnitY, -Vector3.UnitY),
            (Vector3.Normalize(new Vector3(1, 2, 3)), Vector3.Normalize(new Vector3(-3, 1, 0.5f))),
            (Vector3.UnitZ, Vector3.UnitZ),
        })
        {
            var r = Vector3.Transform(a, QuaternionUtils.FromSwing(a, b));
            Assert.True(Vector3.Distance(r, b) < 1e-4f, $"{a} -> {r}, expected {b}");
        }
    }

    [Fact]
    public void RigTransformInverseRoundTrips()
    {
        var t = new RigTransform(Quaternion.Normalize(new Quaternion(0.1f, 0.5f, -0.3f, 0.8f)), new Vector3(1, 2, 3), new Vector3(2, 2, 2));
        var p = new Vector3(0.3f, -1f, 4f);
        var local = t.ToLocalPosition(t.TransformPoint(p));
        Assert.True(Vector3.Distance(p, local) < 1e-4f, local.ToString());
    }

    [Fact]
    public void BoneListIsParentsFirstDepthFirst()
    {
        var root = FindRootBone(Human());
        var list = BoneUtilities.BoneListFromHierarchy(root);
        Assert.Same(root, list[0]);
        Assert.Equal("pelvis", list[1].Name);
        for (int i = 0; i < list.Count; ++i)
        {
            if (list[i].Parent != null && i > 0)
                Assert.True(list.IndexOf(list[i].Parent!) < i);
        }
    }

    [Fact]
    public void LeafAndPrimaryChild()
    {
        var root = FindRootBone(Human());
        var bones = BoneUtilities.BoneListFromHierarchy(root);
        var leaf = bones.First(b => b.Name == "index_04_leaf_l");
        Assert.True(BoneUtilities.IsLeafBone(leaf));
        Assert.False(BoneUtilities.IsLeafBone(bones.First(b => b.Name == "index_03_l")));
        Assert.Same(leaf, BoneUtilities.PrimaryChildBone(bones.First(b => b.Name == "index_03_l")));
        var mid = BoneUtilities.MidpointToChild(bones.First(b => b.Name == "index_03_l"));
        var expected = (BoneUtilities.WorldPosition(bones.First(b => b.Name == "index_03_l")) + BoneUtilities.WorldPosition(leaf)) / 2;
        Assert.True(Vector3.Distance(mid, expected) < 1e-6f);
    }

    [Theory]
    [InlineData("Upperarm_L", "upperarm")]
    [InlineData("l_hand", "hand")]
    [InlineData("right_foot", "foot")]
    [InlineData("spine_01", "spine_01")]
    public void BoneBaseName(string name, string expected) => Assert.Equal(expected, BoneUtilities.BoneBaseName(name));

    [Fact]
    public void ScaleArmatureScalesPositions()
    {
        var root = FindRootBone(Human());
        var pelvis = root.Children.First(c => c.Name == "pelvis");
        var before = pelvis.Transform.ToTRS().Translation;
        BoneUtilities.ScaleArmature(root, 2f);
        Assert.True(Vector3.Distance(pelvis.Transform.ToTRS().Translation, before * 2) < 1e-6f);
    }

    [Fact]
    public void MirrorFindsCounterpartAndTranslateMirrorsX()
    {
        var bones = BoneUtilities.BoneListFromHierarchy(FindRootBone(Human()));
        var left = bones.First(b => b.Name == "upperarm_l");
        var right = bones.First(b => b.Name == "upperarm_r");
        Assert.Same(right, BoneMirroring.FindMirrorBone(left, bones));
        Assert.Null(BoneMirroring.FindMirrorBone(bones.First(b => b.Name == "spine_01"), bones));
        Assert.True(BoneMirroring.IsRightSideBone(right));
        Assert.False(BoneMirroring.IsRightSideBone(left));

        left.Transform = new TRSTransform(new Vector3(0.1f, 0.2f, 0.3f), left.Transform.ToTRS().Rotation, Vector3.One);
        BoneMirroring.ApplyMirror(left, bones, MirrorTransformType.Translate);
        Assert.True(Vector3.Distance(right.Transform.ToTRS().Translation, new Vector3(-0.1f, 0.2f, 0.3f)) < 1e-6f);
    }

    [Fact]
    public void MirrorRotateTwiceRestoresOriginal()
    {
        var bones = BoneUtilities.BoneListFromHierarchy(FindRootBone(Human()));
        var left = bones.First(b => b.Name == "upperarm_l");
        var right = bones.First(b => b.Name == "upperarm_r");
        var original = left.Transform.ToTRS().Rotation;
        BoneMirroring.ApplyMirror(left, bones, MirrorTransformType.Rotate);
        BoneMirroring.ApplyMirror(right, bones, MirrorTransformType.Rotate);
        var restored = left.Transform.ToTRS().Rotation;
        Assert.True(MathF.Abs(Quaternion.Dot(original, restored)) > 0.99999f);
    }

    [Theory]
    [InlineData(HandSkeletonType.AllFingers)]
    [InlineData(HandSkeletonType.SimplifiedHand)]
    public void HandPrunerRemovesLeafBones(HandSkeletonType type)
    {
        var scene = Human();
        int before = scene.VisitAllChildren().Count(n => n.Name!.Contains("leaf") && n.Name.EndsWith("_l") && IsFinger(n));
        HandSkeletonPruner.Prune(FindRootBone(scene), type);
        int after = scene.VisitAllChildren().Count(n => n.Name!.Contains("leaf") && n.Name.EndsWith("_l") && IsFinger(n));
        Assert.Equal(5, before);
        Assert.Equal(type == HandSkeletonType.AllFingers ? 5 : 0, after);
    }

    private static bool IsFinger(Node n) => new[] { "thumb", "index", "middle", "ring", "pinky" }.Any(n.Name!.Contains);

    [Fact]
    public void HandPrunerSingleBoneKeepsOnlyMiddleFirstBone()
    {
        var scene = Human();
        HandSkeletonPruner.Prune(FindRootBone(scene), HandSkeletonType.SingleBone);
        var names = scene.VisitAllChildren().Select(n => n.Name!).Where(IsFingerName).ToList();
        Assert.Contains("middle_01_l", names);
        Assert.DoesNotContain("middle_02_l", names);
        Assert.DoesNotContain("index_01_l", names);
        Assert.Contains("hand_l", scene.VisitAllChildren().Select(n => n.Name!));
    }

    private static bool IsFingerName(string name) => new[] { "thumb", "index", "middle", "ring", "pinky" }.Any(name.Contains);

    [Fact]
    public void IndependentMovementKeepsChildrenInPlace()
    {
        var bones = BoneUtilities.BoneListFromHierarchy(FindRootBone(Human()));
        var upper = bones.First(b => b.Name == "upperarm_l");
        var lower = bones.First(b => b.Name == "lowerarm_l");
        var hand = bones.First(b => b.Name == "hand_l");

        var movement = new IndependentBoneMovement { Enabled = true };
        movement.SetRestPose(bones);
        var handBefore = BoneUtilities.WorldPosition(hand);
        var lowerBefore = BoneUtilities.WorldPosition(lower);

        movement.RecordDragStart(lower);
        // Move the elbow in its local frame, then re-pin its children.
        var t = lower.Transform.ToTRS();
        lower.Transform = new TRSTransform(t.Translation + new Vector3(0.05f, 0.02f, 0f), t.Rotation, t.Scale);
        movement.Apply(lower);
        Assert.True(Vector3.Distance(BoneUtilities.WorldPosition(hand), handBefore) < 1e-4f, "hand must stay put while the elbow moves");
        Assert.True(Vector3.Distance(BoneUtilities.WorldPosition(lower), lowerBefore) > 1e-3f, "the elbow must have moved");

        movement.FinalizeDrop(lower);
        Assert.True(Vector3.Distance(BoneUtilities.WorldPosition(hand), handBefore) < 1e-3f, "hand must stay put after the drop");
        _ = upper;
    }

    // ---- MultiRootSkeletonResolver ----

    private static (Scene Scene, Node KeptRoot, Node OtherRoot, Node MeshA, Node MeshB, UnifiedIndexedMesh Mesh) BuildTwoRootModel()
    {
        var scene = new Scene();
        var rootA = new Node { Name = "rootA" };
        var childA = new Node { Name = "childA", Transform = new TRSTransform(new Vector3(0, 1, 0)) };
        rootA.AddChild(childA);
        var rootB = new Node { Name = "rootB" };
        scene.AddChild(rootA);
        scene.AddChild(rootB);

        // Mesh bound to joints [rootA, childA, rootB]. Vertex 0 is split between rootA and rootB, vertex 1 is fully childA.
        var mesh = new UnifiedIndexedMesh();
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { Vector3.Zero, Vector3.UnitY, Vector3.UnitX });
        mesh.AddAttribute(MeshAttributeKey.Joints, new ListMeshVertexAttribute<Vector4> { new Vector4(0, 2, 0, 0), new Vector4(1, 0, 0, 0), new Vector4(2, 0, 0, 0) });
        mesh.AddAttribute(MeshAttributeKey.Weights, new ListMeshVertexAttribute<Vector4> { new Vector4(0.5f, 0.5f, 0, 0), new Vector4(1, 0, 0, 0), new Vector4(1, 0, 0, 0) });
        mesh.Indices.Add(0); mesh.Indices.Add(1); mesh.Indices.Add(2);
        mesh.DrawCalls.Add(new MeshDrawCall(0, 0, MeshTopology.TriangleList, 0, 3));

        var skin = new Skin();
        skin.Joints.Add(rootA); skin.Joints.Add(childA); skin.Joints.Add(rootB);
        for (int i = 0; i < 3; ++i) skin.InverseBindMatrices.Add(Matrix4x4.Identity);

        var meshNodeA = new Node { Name = "meshA", Mesh = new MeshReference(mesh) { Skin = skin } };
        scene.AddChild(meshNodeA);

        // A second mesh bound only to rootB.
        var meshB = new UnifiedIndexedMesh();
        meshB.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { Vector3.Zero });
        meshB.AddAttribute(MeshAttributeKey.Joints, new ListMeshVertexAttribute<Vector4> { Vector4.Zero });
        meshB.AddAttribute(MeshAttributeKey.Weights, new ListMeshVertexAttribute<Vector4> { new Vector4(1, 0, 0, 0) });
        meshB.Indices.Add(0);
        var skinB = new Skin();
        skinB.Joints.Add(rootB);
        skinB.InverseBindMatrices.Add(Matrix4x4.Identity);
        var meshNodeB = new Node { Name = "meshB", Mesh = new MeshReference(meshB) { Skin = skinB } };
        scene.AddChild(meshNodeB);

        return (scene, rootA, rootB, meshNodeA, meshNodeB, mesh);
    }

    [Fact]
    public void MultiRootDetectsTwoChains()
    {
        var m = BuildTwoRootModel();
        Assert.True(MultiRootSkeletonResolver.HasMultipleRootBones(m.Scene));
        var chains = MultiRootSkeletonResolver.FindRootBoneChains(m.Scene);
        Assert.Equal(2, chains.Count);
        Assert.Equal(2, chains.First(c => c.RootBone == m.KeptRoot).BoneCount);
        Assert.Equal(1, chains.First(c => c.RootBone == m.OtherRoot).BoneCount);
        Assert.Contains(m.MeshA, chains.First(c => c.RootBone == m.OtherRoot).SkinnedMeshNodes);
    }

    [Fact]
    public void MultiRootKeepRemapsAndRenormalisesWeights()
    {
        var m = BuildTwoRootModel();
        Assert.True(MultiRootSkeletonResolver.KeepSingleRootBone(m.Scene, m.KeptRoot));

        Assert.False(MultiRootSkeletonResolver.HasMultipleRootBones(m.Scene));
        Assert.Null(m.MeshB.Parent);          // bound only to the removed hierarchy
        Assert.Null(m.OtherRoot.Parent);
        Assert.Same(m.Scene, m.MeshA.Parent);

        var skin = m.MeshA.Mesh!.Skin!;
        Assert.Equal(2, skin.Joints.Count);
        Assert.Equal(2, skin.InverseBindMatrices.Count);

        Assert.True(m.MeshA.Mesh.Mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var w));
        Assert.True(m.MeshA.Mesh.Mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var j));
        // Vertex 0: half of its weight pointed at the removed rootB, so rootA must be renormalised back to 1.
        Assert.Equal(1f, w[0].X, 4);
        Assert.Equal(0f, w[0].Y, 4);
        Assert.Equal(0f, j[0].X);
        // Vertex 1 stays on childA (index 1 in both old and new lists).
        Assert.Equal(1f, j[1].X);
        // Vertex 2 was bound only to rootB: all influences removed.
        Assert.Equal(0f, w[2].X + w[2].Y + w[2].Z + w[2].W, 4);
    }

    [Fact]
    public void MultiRootRejectsNonRootBone()
    {
        var m = BuildTwoRootModel();
        Assert.False(MultiRootSkeletonResolver.KeepSingleRootBone(m.Scene, m.KeptRoot.Children[0]));
    }
}

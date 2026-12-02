using System.Numerics;
using MeshTopologyToolkit.Gltf;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Skinning;
using MeshTopologyToolkit.Rigging.Templates;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Rigging.Skinning;

public class AutoSkinnerTests
{
    private const string HumanSmallResource = "MeshTopologyToolkit.Tests.samples.rigging.human-small.glb";

    private readonly ITestOutputHelper _output;
    public AutoSkinnerTests(ITestOutputHelper output) => _output = output;

    private static FileContainer ReadHumanSmall()
    {
        var format = new GltfFileFormat();
        Assert.True(format.TryRead(StreamFileSystemEntry.FromEmbeddedResource(typeof(AutoSkinnerTests).Assembly, HumanSmallResource), out var content));
        return content;
    }

    private static Node FindMeshNode(FileContainer content)
        => content.Scenes.SelectMany(_ => _.VisitAllChildren()).First(_ => _.Mesh != null);

    /// <summary>Everything needed to skin the sample: the mesh scene with the (scaled) human template armature added to it.</summary>
    private sealed class SkinnedSample
    {
        public FileContainer Content = null!;
        public Node MeshNode = null!;
        public Node RootBone = null!;
        public Skin Skin = null!;
        public IMesh Mesh => MeshNode.Mesh!.Mesh;
        public IReadOnlyList<Node> Bones = null!;
    }

    private static SkinnedSample SkinHumanSmall(bool unified = false, SkinningOptions? options = null)
    {
        var content = ReadHumanSmall();
        var meshNode = FindMeshNode(content);
        if (unified)
            meshNode.Mesh!.Mesh = meshNode.Mesh.Mesh.AsUnified();

        // The sample mannequin is much smaller than the template rig, so scale the skeleton to the mesh height
        // (the app does this in its skeleton editing step).
        var template = RigTemplates.LoadSkeleton(SkeletonType.Human);
        var root = template.VisitAllChildren().First(_ => _.Name == "root");
        float boneTop = BoneUtilities.BoneListFromHierarchy(root).Max(b => BoneUtilities.WorldPosition(b).Y);
        var world = meshNode.GetWorldSpaceTransform().ToMatrix();
        float meshTop = meshNode.Mesh!.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Max(p => Vector3.Transform(p, world).Y);
        BoneUtilities.ScaleArmature(root, meshTop / boneTop);

        var skinner = new AutoSkinner(root, SkeletonType.Human);
        var skin = skinner.Skin(meshNode, options);

        // Put the armature in the same scene as the mesh so the file can be evaluated and written.
        var armature = root.Parent!;
        content.Scenes[0].AddChild(armature);
        content.Skins.Add(skin);

        return new SkinnedSample { Content = content, MeshNode = meshNode, RootBone = root, Skin = skin, Bones = skinner.Bones };
    }

    private static (Vector4 joints, Vector4 weights)[] ReadPerPosition(IMesh mesh)
    {
        var joints = mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weights = mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        var corners = mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var jointCorners = mesh.GetAttributeIndices(MeshAttributeKey.Joints);
        var weightCorners = mesh.GetAttributeIndices(MeshAttributeKey.Weights);
        var result = new (Vector4, Vector4)[corners.Count];
        for (int c = 0; c < corners.Count; ++c)
            result[c] = (joints[jointCorners[c]], weights[weightCorners[c]]);
        return result;
    }

    [Fact]
    public void WeightsAreValid()
    {
        var sample = SkinHumanSmall();
        var joints = sample.Mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var weights = sample.Mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        Assert.Equal(sample.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count, weights.Count);
        Assert.Equal(sample.Bones.Count, sample.Skin.Joints.Count);
        Assert.Equal(sample.Bones.Count, sample.Skin.InverseBindMatrices.Count);
        Assert.Same(sample.Skin, sample.MeshNode.Mesh!.Skin);

        int multiInfluence = 0;
        for (int i = 0; i < weights.Count; ++i)
        {
            var w = weights[i];
            var j = joints[i];
            Assert.InRange(w.X + w.Y + w.Z + w.W, 1f - 1e-4f, 1f + 1e-4f);
            Assert.True(w.X >= 0 && w.Y >= 0 && w.Z >= 0 && w.W >= 0);
            foreach (var index in new[] { j.X, j.Y, j.Z, j.W })
            {
                Assert.Equal(MathF.Floor(index), index);
                Assert.InRange((int)index, 0, sample.Bones.Count - 1);
            }
            if (w.Y > 0f)
                ++multiInfluence;
        }
        _output.WriteLine($"{multiInfluence} of {weights.Count} vertices have more than one influence");
        Assert.True(multiInfluence > 0, "smoothing should blend at least some boundary vertices");
    }

    [Fact]
    public void BindPoseSkinningReproducesVertices()
    {
        var sample = SkinHumanSmall();
        var skinned = FbxSkinAnimationTests.SkinnedPositions(sample.Content, null, 0f);

        var positions = sample.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var corners = sample.Mesh.GetAttributeIndices(MeshAttributeKey.Position);
        var world = sample.MeshNode.GetWorldSpaceTransform().ToMatrix();
        Assert.Equal(corners.Count, skinned.Count);
        for (int c = 0; c < corners.Count; ++c)
        {
            var expected = Vector3.Transform(positions[corners[c]], world);
            Assert.True(Vector3.Distance(expected, skinned[c]) < 1e-4f, $"corner {c}: expected {expected}, got {skinned[c]}");
        }
    }

    [Fact]
    public void RotatingAJointMovesOnlyItsVertices()
    {
        var sample = SkinHumanSmall();
        int index = sample.Bones.ToList().FindIndex(b => b.Name == "hand_l");
        Assert.True(index > 0);
        var hand = sample.Bones[index];

        // Rotate the left hand by 90 degrees and compare world-space results with the bind pose.
        var bind = FbxSkinAnimationTests.SkinnedPositions(sample.Content, null, 0f);
        var t = hand.Transform.ToTRS();
        hand.Transform = new TRSTransform(t.Translation, Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2) * t.Rotation, t.Scale);
        var posed = FbxSkinAnimationTests.SkinnedPositions(sample.Content, null, 0f);

        // The hand and its descendants (fingers) move when the hand rotates.
        var moving = new HashSet<int>();
        for (int i = 0; i < sample.Bones.Count; ++i)
        {
            for (Node? n = sample.Bones[i]; n != null; n = n.Parent)
            {
                if (ReferenceEquals(n, hand))
                {
                    moving.Add(i);
                    break;
                }
            }
        }

        var perCorner = ReadPerPosition(sample.Mesh);
        int moved = 0;
        for (int c = 0; c < bind.Count; ++c)
        {
            bool influenced = new[] { perCorner[c].joints.X, perCorner[c].joints.Y, perCorner[c].joints.Z, perCorner[c].joints.W }
                .Zip(new[] { perCorner[c].weights.X, perCorner[c].weights.Y, perCorner[c].weights.Z, perCorner[c].weights.W }, (j, w) => (j, w))
                .Any(_ => moving.Contains((int)_.j) && _.w > 0f);
            bool changed = Vector3.Distance(bind[c], posed[c]) > 1e-5f;
            if (changed) ++moved;
            if (!influenced)
                Assert.False(changed, $"corner {c} is not influenced by the hand but moved");
        }
        Assert.True(moved > 20, $"only {moved} corners moved");
    }

    [Fact]
    public void HandAndFootVerticesAreOnTheRightBones()
    {
        var sample = SkinHumanSmall();
        var positions = sample.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var joints = sample.Mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var world = sample.MeshNode.GetWorldSpaceTransform().ToMatrix();

        string Primary(int i) => sample.Bones[(int)joints[i].X].Name ?? "";
        static bool IsHandBone(string n) => new[] { "hand", "thumb", "index", "middle", "ring", "pinky" }.Any(n.Contains);
        static bool IsFootBone(string n) => n.Contains("foot") || n.Contains("ball") || n.Contains("toe");

        int fingers = 0, fingersOk = 0, feet = 0, feetOk = 0;
        for (int i = 0; i < positions.Count; ++i)
        {
            var p = Vector3.Transform(positions[i], world);
            if (MathF.Abs(p.X) > 0.38f) // beyond the wrist/palm
            {
                ++fingers;
                if (IsHandBone(Primary(i)))
                    ++fingersOk;
            }
            if (p.Y < 0.02f)
            {
                ++feet;
                if (IsFootBone(Primary(i)))
                    ++feetOk;
            }
        }
        _output.WriteLine($"fingers {fingersOk}/{fingers}, feet {feetOk}/{feet}");
        Assert.True(fingers > 0 && feet > 0);
        Assert.True(fingersOk >= fingers * 0.8, $"{fingersOk}/{fingers} finger-region vertices are on hand bones");
        Assert.True(feetOk >= feet * 0.8, $"{feetOk}/{feet} sole vertices are on foot bones");
    }

    [Fact]
    public void LegVerticesAreNeverAssignedToThePelvis()
    {
        // Regression for the hips rule: the original compared a distance to the vertex height, so it did not reliably
        // keep leg vertices off the pelvis. Everything in the lower legs must be on leg/foot bones.
        var sample = SkinHumanSmall();
        var positions = sample.Mesh.GetAttribute<Vector3>(MeshAttributeKey.Position);
        var joints = sample.Mesh.GetAttribute<Vector4>(MeshAttributeKey.Joints);
        var world = sample.MeshNode.GetWorldSpaceTransform().ToMatrix();

        int checkedVertices = 0;
        for (int i = 0; i < positions.Count; ++i)
        {
            if (Vector3.Transform(positions[i], world).Y > 0.25f)
                continue;
            ++checkedVertices;
            var name = sample.Bones[(int)joints[i].X].Name ?? "";
            Assert.DoesNotContain("pelvis", name);
            Assert.DoesNotContain("spine", name);
        }
        Assert.True(checkedVertices > 100);
    }

    [Fact]
    public void UnifiedAndSeparatedMeshesAgree()
    {
        var separated = SkinHumanSmall(unified: false);
        var unified = SkinHumanSmall(unified: true);
        Assert.IsType<SeparatedIndexedMesh>(separated.Mesh);
        Assert.IsType<UnifiedIndexedMesh>(unified.Mesh);

        var a = ReadPerPosition(separated.Mesh);
        var b = ReadPerPosition(unified.Mesh);
        Assert.Equal(a.Length, b.Length);

        // Unified conversion splits vertices at attribute seams, so the adjacency graph differs slightly there
        // (the original has the same property for its BufferGeometry). Away from seams the results must match.
        int same = 0;
        for (int c = 0; c < a.Length; ++c)
        {
            if (a[c].joints == b[c].joints && Vector4.Distance(a[c].weights, b[c].weights) < 1e-5f)
                ++same;
        }
        _output.WriteLine($"{same}/{a.Length} corners identical");
        Assert.True(same >= a.Length * 0.95, $"only {same}/{a.Length} corners agree");
    }

    [Fact]
    public void GltfRoundTripKeepsSkinning()
    {
        var sample = SkinHumanSmall();

        // The sample material references a normal texture that the reader does not keep, which the glTF writer then
        // rejects. That is unrelated to skinning, so use a plain material for the round trip.
        sample.MeshNode.Mesh!.Materials.Clear();
        sample.MeshNode.Mesh.Materials.Add(new Material("plain"));
        var before = FbxSkinAnimationTests.SkinnedPositions(sample.Content, null, 0f);

        var format = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "skinned.glb"), sample.Content));
        Assert.True(format.TryRead(new InMemoryFileSystemEntry("skinned.glb", stream!.ToArray()), out var restored));

        var skinned = restored.Scenes.SelectMany(_ => _.VisitAllChildren()).First(_ => _.Mesh?.Skin != null);
        Assert.Equal(sample.Bones.Count, skinned.Mesh!.Skin!.Joints.Count);
        Assert.True(skinned.Mesh.Mesh.HasAttribute(MeshAttributeKey.Joints));
        Assert.True(skinned.Mesh.Mesh.HasAttribute(MeshAttributeKey.Weights));

        var after = FbxSkinAnimationTests.SkinnedPositions(restored, null, 0f);
        Assert.Equal(before.Count, after.Count);
        for (int c = 0; c < before.Count; ++c)
            Assert.True(Vector3.Distance(before[c], after[c]) < 1e-3f, $"corner {c}: {before[c]} vs {after[c]}");

        // The weights themselves survive too.
        var weights = ReadPerPosition(skinned.Mesh.Mesh);
        Assert.All(weights, w => Assert.InRange(w.weights.X + w.weights.Y + w.weights.Z + w.weights.W, 1f - 1e-3f, 1f + 1e-3f));
    }

    [Fact]
    public void HeadCorrectionOptionRuns()
    {
        var sample = SkinHumanSmall(options: new SkinningOptions { HeadWeightCorrection = true, PreviewPlaneHeight = 0.6f });
        var weights = sample.Mesh.GetAttribute<Vector4>(MeshAttributeKey.Weights);
        for (int i = 0; i < weights.Count; ++i)
        {
            var w = weights[i];
            Assert.InRange(w.X + w.Y + w.Z + w.W, 1f - 1e-4f, 1f + 1e-4f);
        }
    }
}

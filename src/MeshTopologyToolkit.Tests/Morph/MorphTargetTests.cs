using MeshTopologyToolkit.Gltf;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Morph;

public class MorphTargetTests
{
    private static readonly Vector3 Up = Vector3.UnitZ;

    /// <summary>
    /// A quad of two triangles with two targets: "raise" lifts the two vertices of one edge by one unit along Z (and tilts their normals),
    /// "shift" moves every vertex by half a unit along X. Vertices 0 and 1 share a position but have different deltas.
    /// </summary>
    internal static UnifiedIndexedMesh BuildMesh()
    {
        var positions = new ListMeshVertexAttribute<Vector3> { new(0, 0, 0), new(0, 0, 0), new(1, 1, 0), new(0, 1, 0) };
        var normals = new ListMeshVertexAttribute<Vector3> { Up, Up, Up, Up };
        var mesh = new UnifiedIndexedMesh(new[] { 0, 2, 3, 1, 2, 3 },
            (MeshAttributeKey.Position, positions),
            (MeshAttributeKey.Normal, normals)).WithTriangleList();
        mesh.Name = "quad";

        mesh.MorphTargets.Add(new MorphTarget("raise")
        {
            PositionDeltas = new ListMeshVertexAttribute<Vector3> { new(0, 0, 1), Vector3.Zero, new(0, 0, 1), Vector3.Zero },
            NormalDeltas = new ListMeshVertexAttribute<Vector3> { new(1, 0, 0), Vector3.Zero, Vector3.Zero, Vector3.Zero },
        });
        mesh.MorphTargets.Add(new MorphTarget("shift")
        {
            PositionDeltas = new ListMeshVertexAttribute<Vector3> { new(0.5f, 0, 0), new(0.5f, 0, 0), new(0.5f, 0, 0), new(0.5f, 0, 0) },
        });
        return mesh;
    }

    /// <summary>The blended position of every index of the mesh, so meshes with different vertex orders can be compared.</summary>
    internal static List<Vector3> PositionsPerIndex(UnifiedIndexedMesh mesh, params float[] weights)
    {
        var positions = new Vector3[mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count];
        MorphBlender.Blend(mesh, weights, positions, Span<Vector3>.Empty);
        return mesh.Indices.Select(i => positions[i]).ToList();
    }

    private static void AssertSame(IReadOnlyList<Vector3> expected, IReadOnlyList<Vector3> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; ++i)
            Assert.True(Vector3.Distance(expected[i], actual[i]) < 1e-5f, $"index {i}: {expected[i]} against {actual[i]}");
    }

    [Fact]
    public void BlendAddsWeightedDeltas()
    {
        var mesh = BuildMesh();
        var positions = new Vector3[4];
        var normals = new Vector3[4];

        MorphBlender.Blend(mesh, new float[] { 0, 0 }, positions, normals);
        Assert.Equal(new Vector3(1, 1, 0), positions[2]);
        Assert.Equal(Up, normals[0]);

        MorphBlender.Blend(mesh, new float[] { 1, 0 }, positions, normals);
        Assert.Equal(new Vector3(1, 1, 1), positions[2]);
        Assert.Equal(new Vector3(0, 1, 0), positions[3]);

        MorphBlender.Blend(mesh, new float[] { 0.5f, 2 }, positions, normals);
        Assert.Equal(new Vector3(2, 1, 0.5f), positions[2]);
    }

    [Fact]
    public void BlendedNormalsAreNormalised()
    {
        var mesh = BuildMesh();
        var positions = new Vector3[4];
        var normals = new Vector3[4];
        MorphBlender.Blend(mesh, new float[] { 1, 0 }, positions, normals);

        // (1,0,1) normalised.
        Assert.Equal(1f, normals[0].Length(), 1e-5f);
        Assert.Equal(MathF.Sqrt(0.5f), normals[0].X, 1e-5f);
        Assert.Equal(Up, normals[1]);
    }

    [Fact]
    public void WeightCurveInterpolatesAndClamps()
    {
        var curve = new MorphWeightCurve().Add(1f, 0f, 1f).Add(2f, 1f, 0f);
        var weights = new float[2];

        curve.Evaluate(0f, weights);
        Assert.Equal(new[] { 0f, 1f }, weights);
        curve.Evaluate(1.25f, weights);
        Assert.Equal(0.25f, weights[0], 1e-6f);
        Assert.Equal(0.75f, weights[1], 1e-6f);
        curve.Evaluate(5f, weights);
        Assert.Equal(new[] { 1f, 0f }, weights);

        curve.Interpolation = AnimationInterpolation.Step;
        curve.Evaluate(1.75f, weights);
        Assert.Equal(new[] { 0f, 1f }, weights);

        Assert.Equal(1f, curve.StartTime);
        Assert.Equal(2f, curve.EndTime);
    }

    [Fact]
    public void TrackTimesIncludeMorphWeights()
    {
        var track = new AnimationTrack { MorphWeights = new MorphWeightCurve().Add(0.5f, 0f).Add(3f, 1f) };
        Assert.Equal(0.5f, track.StartTime);
        Assert.Equal(3f, track.EndTime);
    }

    [Fact]
    public void TargetsSurviveUnifiedSeparatedUnifiedConversion()
    {
        var mesh = BuildMesh();
        var separated = mesh.AsSeparated();
        Assert.Equal(2, separated.MorphTargets.Count);
        Assert.Equal("raise", separated.MorphTargets[0].Name);

        var back = separated.AsUnified();
        Assert.Equal(2, back.MorphTargets.Count);
        foreach (var weights in new[] { new float[] { 1, 0 }, new float[] { 0, 1 }, new float[] { 0.5f, 0.25f } })
            AssertSame(PositionsPerIndex(mesh, weights), PositionsPerIndex(back, weights));
    }

    [Fact]
    public void WeldingDoesNotMergeVerticesThatMoveDifferently()
    {
        // Vertices 0 and 1 have the same position, but only vertex 0 is lifted by "raise".
        var mesh = BuildMesh();
        var back = mesh.AsSeparated().AsUnified();
        var lifted = PositionsPerIndex(back, 1, 0);
        // Index 0 is vertex 0 (lifted), index 3 is vertex 1 (not lifted).
        Assert.Equal(1f, lifted[0].Z, 1e-5f);
        Assert.Equal(0f, lifted[3].Z, 1e-5f);
    }

    [Fact]
    public void DeepCopyCopiesTargets()
    {
        var mesh = BuildMesh();
        var copy = (UnifiedIndexedMesh)mesh.DeepCopy();
        mesh.MorphTargets[0].PositionDeltas = null;

        Assert.Equal(2, copy.MorphTargets.Count);
        Assert.NotNull(copy.MorphTargets[0].PositionDeltas);
        Assert.Equal("raise", copy.MorphTargets[0].Name);
    }

    [Fact]
    public void SpaceTransformScalesAndRotatesDeltas()
    {
        var content = new FileContainer { FileToGltfTransform = new SpaceTransform(SpaceTransform.X_ZY, 0.5f) };
        content.AddSingleMeshScene(BuildMesh());

        var converted = content.ToGltfSpace();
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(converted.Meshes));
        var raise = mesh.MorphTargets[0];

        // Z-up (0,0,1) becomes Y-up (0,1,0), times the unit scale.
        Assert.True(Vector3.Distance(new Vector3(0, 0.5f, 0), raise.PositionDeltas![0]) < 1e-6f);
        // Normal deltas are rotated but not scaled: (1,0,0) stays (1,0,0).
        Assert.True(Vector3.Distance(new Vector3(1, 0, 0), raise.NormalDeltas![0]) < 1e-6f);
    }

    [Fact]
    public void GltfRoundTripKeepsTargetsNamesAndWeights()
    {
        var content = new FileContainer();
        var source = BuildMesh();
        var reference = content.AddSingleMeshScene(source);
        var node = content.Scenes[0].Children[0];

        var animation = new Animation("Wobble");
        animation.Tracks.Add(new AnimationTrack(node, node.Name)
        {
            Translation = AnimationCurve.CreateVector3().Add(0f, Vector3.Zero).Add(1f, new Vector3(0, 0, 2)),
            MorphWeights = new MorphWeightCurve().Add(0f, 0f, 0f).Add(0.5f, 1f, 0f).Add(1f, 0f, 1f),
        });
        content.Add(animation);

        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "wobble.glb"), content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("wobble.glb", stream!.ToArray()), out var restored));

        var mesh = restored.Meshes[0].AsUnified();
        Assert.Equal(2, mesh.MorphTargets.Count);
        Assert.Equal("raise", mesh.MorphTargets[0].Name);
        Assert.Equal("shift", mesh.MorphTargets[1].Name);
        foreach (var weights in new[] { new float[] { 1, 0 }, new float[] { 0, 1 }, new float[] { 0.5f, 0.25f } })
            AssertSame(PositionsPerIndex(source, weights), PositionsPerIndex(mesh, weights));

        // The normal deltas follow the same vertices.
        var normals = new Vector3[mesh.GetAttribute<Vector3>(MeshAttributeKey.Position).Count];
        var positions = new Vector3[normals.Length];
        MorphBlender.Blend(mesh, new float[] { 1, 0 }, positions, normals);
        Assert.Equal(MathF.Sqrt(0.5f), normals[mesh.Indices[0]].X, 1e-4f);
        Assert.Equal(1f, normals[mesh.Indices[3]].Z, 1e-4f);

        // One animation holds both the node transform and the weights.
        var restoredAnimation = Assert.Single(restored.Animations);
        var track = Assert.Single(restoredAnimation.Tracks);
        Assert.NotNull(track.Translation);
        Assert.NotNull(track.MorphWeights);
        Assert.Equal(3, track.MorphWeights!.Keys.Count);
        var evaluated = new float[2];
        track.MorphWeights.Evaluate(0.25f, evaluated);
        Assert.Equal(0.5f, evaluated[0], 1e-5f);
        track.MorphWeights.Evaluate(1f, evaluated);
        Assert.Equal(new[] { 0f, 1f }, evaluated);
    }

    [Fact]
    public void GltfRoundTripOfSkinnedAndMorphedMeshKeepsBoth()
    {
        // A mesh with joints and weights and a target: both must survive.
        var mesh = BuildMesh();
        var joints = new ListMeshVertexAttribute<Vector4>();
        var jointWeights = new ListMeshVertexAttribute<Vector4>();
        for (int i = 0; i < 4; ++i)
        {
            joints.Add(Vector4.Zero);
            jointWeights.Add(new Vector4(1, 0, 0, 0));
        }
        mesh.AddAttribute(MeshAttributeKey.Joints, joints);
        mesh.AddAttribute(MeshAttributeKey.Weights, jointWeights);

        var content = new FileContainer();
        var reference = content.AddSingleMeshScene(mesh);
        var bone = new Node("bone");
        content.Scenes[0].AddChild(bone);
        var skin = new Skin("skin");
        skin.Joints.Add(bone);
        skin.InverseBindMatrices.Add(Matrix4x4.Identity);
        reference.Skin = skin;
        content.Add(skin);

        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "skinned.glb"), content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("skinned.glb", stream!.ToArray()), out var restored));

        Assert.Single(restored.Skins);
        var restoredMesh = restored.Meshes[0].AsUnified();
        Assert.Equal(2, restoredMesh.MorphTargets.Count);
        Assert.True(restoredMesh.HasAttribute(MeshAttributeKey.Joints));
    }
}

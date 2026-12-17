using System.Numerics;
using MeshTopologyToolkit.EditablePoly;

namespace MeshTopologyToolkit.Tests.EditablePoly;

public class SkinOpsTests
{
    private static (PolyMesh Mesh, ObjectSkin Skin) Setup()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        int n = mesh.Positions.Count;
        var joints = new int[n * 4];
        var weights = new float[n * 4];
        for (int v = 0; v < n; ++v)
        {
            joints[v * 4] = 0;
            joints[v * 4 + 1] = 1;
            weights[v * 4] = 0.7f;
            weights[v * 4 + 1] = 0.3f;
        }
        return (mesh, new ObjectSkin(joints, weights, ObjectSkin.HashOf(mesh)));
    }

    private static void AssertNormalized(ObjectSkin skin)
    {
        for (int v = 0; v < skin.VertexCount; ++v)
            Assert.InRange(skin.Weights.Skip(v * 4).Take(4).Sum(), 0.999f, 1.001f);
    }

    [Fact]
    public void NormalizeMakesWeightsSumToOne()
    {
        var (_, skin) = Setup();
        var scaled = skin.With(skin.Joints, skin.Weights.Select(w => w * 3f).ToArray());
        AssertNormalized(SkinOps.Normalize(scaled));
    }

    [Fact]
    public void PruneAndLimitKeepTheStrongest()
    {
        var (_, skin) = Setup();
        var pruned = SkinOps.Prune(skin, 0.5f);
        Assert.Equal(1f, SkinOps.WeightOf(pruned, 0, 0), 3);
        Assert.Equal(0f, SkinOps.WeightOf(pruned, 0, 1), 3);
        var limited = SkinOps.Limit(skin, 1);
        Assert.Equal(1f, SkinOps.WeightOf(limited, 3, 0), 3);
        AssertNormalized(limited);
    }

    [Fact]
    public void SetWeightTakesFromOthers()
    {
        var (_, skin) = Setup();
        var changed = SkinOps.SetWeight(skin, new[] { 2 }, 1, 0.8f);
        Assert.Equal(0.8f, SkinOps.WeightOf(changed, 2, 1), 3);
        Assert.Equal(0.2f, SkinOps.WeightOf(changed, 2, 0), 3);
        Assert.Equal(0.3f, SkinOps.WeightOf(changed, 1, 1), 3);
    }

    [Fact]
    public void PaintOnlyChangesBrushedVertices()
    {
        var (mesh, skin) = Setup();
        var amounts = new Dictionary<int, float> { [0] = 0.2f };
        var added = SkinOps.Paint(skin, mesh, amounts, 1, WeightPaintMode.Add);
        Assert.Equal(0.5f, SkinOps.WeightOf(added, 0, 1), 3);
        Assert.Equal(0.3f, SkinOps.WeightOf(added, 1, 1), 3);
        var replaced = SkinOps.Paint(skin, mesh, new Dictionary<int, float> { [0] = 1f }, 1, WeightPaintMode.Replace);
        Assert.Equal(1f, SkinOps.WeightOf(replaced, 0, 1), 3);
        var subtracted = SkinOps.Paint(skin, mesh, amounts, 1, WeightPaintMode.Subtract);
        Assert.Equal(0.1f, SkinOps.WeightOf(subtracted, 0, 1), 3);
        AssertNormalized(added);
        AssertNormalized(subtracted);
    }

    [Fact]
    public void SmoothMovesTowardTheNeighbors()
    {
        var (mesh, skin) = Setup();
        // Vertex 0 has bone 1 at full weight, the neighbors keep 0.3: smoothing pulls it down.
        var spiky = SkinOps.SetWeight(skin, new[] { 0 }, 1, 1f);
        var smooth = SkinOps.Paint(spiky, mesh, new Dictionary<int, float> { [0] = 1f }, 1, WeightPaintMode.Smooth);
        Assert.InRange(SkinOps.WeightOf(smooth, 0, 1), 0.29f, 0.31f);
    }

    [Fact]
    public void MirrorCopiesWeightsAcrossWithCounterpartBones()
    {
        var mesh = PrimitiveBuilder.Build(new BoxParams());
        var min = mesh.Positions.Aggregate(new Vector3(float.MaxValue), Vector3.Min);
        var max = mesh.Positions.Aggregate(new Vector3(float.MinValue), Vector3.Max);
        mesh = new PolyMesh(mesh.Positions.Select(p => p - (min + max) * 0.5f).ToList(), mesh.Faces);
        var rig = new Rig(new[]
        {
            new RigBone(0, "arm_l", -1, Vector3.Zero, Quaternion.Identity),
            new RigBone(1, "arm_r", -1, Vector3.Zero, Quaternion.Identity),
        });
        var joints = new int[mesh.Positions.Count * 4];
        var weights = new float[joints.Length];
        for (int v = 0; v < mesh.Positions.Count; ++v)
        {
            joints[v * 4] = mesh.Positions[v].X > 0 ? 0 : 1;
            weights[v * 4] = 1f;
        }
        var skin = new ObjectSkin(joints, weights, ObjectSkin.HashOf(mesh));
        // Give the +X side a different bone to see the swap: left side vertices follow arm_l, so the mirrored side must follow arm_r.
        var result = SkinOps.MirrorPositiveToNegative(skin, mesh, Matrix4x4.Identity, rig);
        for (int v = 0; v < mesh.Positions.Count; ++v)
            Assert.Equal(mesh.Positions[v].X > 0 ? 0 : 1, result.Joints[v * 4] == 0 && result.Weights[v * 4] > 0.5f ? 0 : 1);
        for (int v = 0; v < mesh.Positions.Count; ++v)
            if (mesh.Positions[v].X < 0)
                Assert.Equal(1, result.Joints[v * 4]);
    }
}

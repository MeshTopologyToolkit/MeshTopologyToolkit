using System.Numerics;
using MeshTopologyToolkit.Rigging.Skinning;

namespace MeshTopologyToolkit.Tests.Rigging.Skinning;

public class SolverTests
{
    /// <summary>Builds a parent-child chain (each bone a child of the previous) under a non-bone "Armature" parent. Returns the bones.</summary>
    private static List<Node> Chain(params (string name, Vector3 position)[] bones)
    {
        var armature = new Node { Name = "Armature" };
        var list = new List<Node>();
        Node parent = armature;
        foreach (var (name, position) in bones)
        {
            var node = new Node { Name = name, Transform = new TRSTransform(position) };
            parent.AddChild(node);
            list.Add(node);
            parent = node;
        }
        return list;
    }

    private static SkinGeometry Geometry(Vector3[] positions, params int[] triangles) => new SkinGeometry(positions, triangles);

    private static (int[] indices, float[] weights) Assignments(params int[] bones)
    {
        var indices = new int[bones.Length * 4];
        var weights = new float[bones.Length * 4];
        for (int i = 0; i < bones.Length; ++i)
        {
            indices[i * 4] = bones[i];
            weights[i * 4] = 1f;
        }
        return (indices, weights);
    }

    // ---- BoneClassifier ----

    [Fact]
    public void ClassifiesBonesByName()
    {
        var bones = Chain(
            ("root", Vector3.Zero),
            ("spine_01", Vector3.UnitY),
            ("upperarm_l", Vector3.UnitY),
            ("hand_l", Vector3.UnitY),
            ("index_01_l", Vector3.UnitY),
            ("mystery", Vector3.UnitY));
        var classifier = new BoneClassifier(bones);

        Assert.Equal(BoneCategory.Root, classifier.GetCategory(0)); // nothing anatomical and no bone above it
        Assert.Equal(BoneCategory.Torso, classifier.GetCategory(1));
        Assert.Equal(BoneCategory.Limb, classifier.GetCategory(2));
        Assert.Equal(BoneCategory.Extremity, classifier.GetCategory(3));
        Assert.Equal(BoneCategory.Extremity, classifier.GetCategory(4));
        Assert.Equal(BoneCategory.Other, classifier.GetCategory(5)); // has a bone parent
        Assert.Equal(BoneCategory.Other, classifier.GetCategory(99));
    }

    [Fact]
    public void AnatomicalTopBoneKeepsItsCategory()
    {
        // Mixamo style: the top bone is the hips, which must stay Torso rather than become Root.
        var bones = Chain(("hips", Vector3.Zero), ("spine", Vector3.UnitY));
        Assert.Equal(BoneCategory.Torso, new BoneClassifier(bones).GetCategory(0));
    }

    [Fact]
    public void ClassifiesBoundaries()
    {
        var bones = Chain(("root", Vector3.Zero), ("spine_01", Vector3.UnitY), ("upperarm_l", Vector3.UnitY), ("hand_l", Vector3.UnitY), ("index_01_l", Vector3.UnitY));
        var c = new BoneClassifier(bones);
        Assert.True(c.IsTorsoBoundary(1, 2));      // torso <-> limb
        Assert.False(c.IsTorsoBoundary(1, 3));     // torso <-> extremity is excluded
        Assert.True(c.IsLimbBoundary(2, 3));       // limb <-> extremity (wrist) keeps limb smoothing
        Assert.True(c.IsExtremityBoundary(3, 4));  // hand <-> finger stays rigid
        Assert.False(c.IsExtremityBoundary(2, 3));
    }

    // ---- WeightNormalizer ----

    [Fact]
    public void NormalizerScalesWeightsProportionally()
    {
        var normalizer = new WeightNormalizer(3);
        var weights = new float[]
        {
            0.5f, 0.25f, 0f, 0f,  // sums to 0.75
            1f, 0f, 0f, 0f,       // already correct
            0f, 0f, 0f, 0f,       // nothing at all
        };
        Assert.Equal(new[] { 0, 2 }, normalizer.FindVerticesWithIncorrectWeightSum(weights));

        normalizer.NormalizeWeights(weights);

        Assert.Equal(2f / 3f, weights[0], 5);
        Assert.Equal(1f / 3f, weights[1], 5);
        Assert.Equal(0f, weights[2]);
        Assert.Equal(1f, weights[4]);
        Assert.Equal(1f, weights[8]); // falls back to the first slot
        Assert.Empty(normalizer.FindVerticesWithIncorrectWeightSum(weights));
    }

    [Fact]
    public void NormalizerAlsoFixesWeightsAboveOne()
    {
        var normalizer = new WeightNormalizer(1);
        var weights = new float[] { 0.8f, 0.6f, 0f, 0f };
        normalizer.NormalizeWeights(weights);
        Assert.Equal(1f, weights.Sum(), 5);
        Assert.Equal(0.8f / 1.4f, weights[0], 5);
    }

    // ---- ExtremityWeightCorrector ----

    [Fact]
    public void ExtremityCorrectorMovesParentSideVerticesToParent()
    {
        // root(0) -> arm_l(1) at x=1 -> index_01_l(2) at x=2 -> index_02_l(3) at x=3, the finger runs along +X.
        var bones = Chain(("root", Vector3.Zero), ("arm_l", Vector3.UnitX), ("index_01_l", Vector3.UnitX), ("index_02_l", Vector3.UnitX));
        var geometry = Geometry(new[]
        {
            new Vector3(1.5f, 0, 0), // behind the finger start joint (x=2), but nearest to the finger: must move to the arm
            new Vector3(2.5f, 0, 0), // in front of the joint: stays on the finger
            new Vector3(1.5f, 1, 0), // owned by the arm: untouched
            new Vector3(3.5f, 0, 0), // on the last finger bone, which has no child: axis comes from its parent
        });
        var (indices, weights) = Assignments(2, 2, 1, 3);

        new ExtremityWeightCorrector(geometry, bones).ApplyExtremityWeightCorrection(indices, weights);

        Assert.Equal(1, indices[0]);
        Assert.Equal(2, indices[4]);
        Assert.Equal(1, indices[8]);
        Assert.Equal(3, indices[12]);
    }

    [Fact]
    public void ExtremityCorrectorIgnoresBonesWhoseParentIsNotABone()
    {
        // index_01_l is the first bone, so its parent (the Armature) is not a skinning bone: no correction possible.
        var bones = Chain(("index_01_l", Vector3.UnitX), ("index_02_l", Vector3.UnitX));
        var geometry = Geometry(new[] { new Vector3(-5, 0, 0) });
        var (indices, weights) = Assignments(0);
        new ExtremityWeightCorrector(geometry, bones).ApplyExtremityWeightCorrection(indices, weights);
        Assert.Equal(0, indices[0]);
    }

    // ---- WeightSmoother ----

    /// <summary>Two rows of <paramref name="columns"/> vertices (x = column, y = row) joined into quads, 2 triangles each.</summary>
    private static SkinGeometry Ladder(int columns)
    {
        var positions = new List<Vector3>();
        for (int row = 0; row < 2; ++row)
            for (int col = 0; col < columns; ++col)
                positions.Add(new Vector3(col, row, 0));

        var triangles = new List<int>();
        for (int col = 0; col + 1 < columns; ++col)
        {
            int a = col, b = col + 1, c = columns + col, d = columns + col + 1;
            triangles.AddRange(new[] { a, b, c, b, d, c });
        }
        return new SkinGeometry(positions.ToArray(), triangles.ToArray());
    }

    private static (int[] indices, float[] weights) LadderAssignments(int columns, int splitColumn, int boneLeft, int boneRight)
    {
        var bones = new int[columns * 2];
        for (int row = 0; row < 2; ++row)
            for (int col = 0; col < columns; ++col)
                bones[row * columns + col] = col < splitColumn ? boneLeft : boneRight;
        return Assignments(bones);
    }

    [Fact]
    public void SmootherBlendsStandardBoundaryFiftyFifty()
    {
        // Bone categories: both Other (a bone parent but no anatomical name) -> standard smoothing.
        var bones = Chain(("root", Vector3.Zero), ("aaa", Vector3.UnitY), ("bbb", Vector3.UnitY));
        var geometry = Ladder(4);
        var (indices, weights) = LadderAssignments(4, 2, 1, 2);

        new WeightSmoother(geometry, bones).SmoothBoneWeightBoundaries(indices, weights);

        for (int row = 0; row < 2; ++row)
        {
            int Vertex(int col) => row * 4 + col;
            // Columns 1|2 are the boundary: 50/50 on both sides, the primary slot being the vertex own bone.
            Assert.Equal((1, 2, 0.5f, 0.5f), Slot(indices, weights, Vertex(1)));
            Assert.Equal((2, 1, 0.5f, 0.5f), Slot(indices, weights, Vertex(2)));
            // Columns 0 and 3 are untouched.
            Assert.Equal((1, 0, 1f, 0f), Slot(indices, weights, Vertex(0)));
            Assert.Equal((2, 0, 1f, 0f), Slot(indices, weights, Vertex(3)));
        }
    }

    private static (int, int, float, float) Slot(int[] indices, float[] weights, int vertex)
        => (indices[vertex * 4], indices[vertex * 4 + 1], weights[vertex * 4], weights[vertex * 4 + 1]);

    [Fact]
    public void SmootherTorsoBoundaryTapersOverThreeRings()
    {
        var bones = Chain(("root", Vector3.Zero), ("spine_01", Vector3.UnitY), ("spine_02", Vector3.UnitY));
        var geometry = Ladder(6);
        var (indices, weights) = LadderAssignments(6, 3, 1, 2);

        new WeightSmoother(geometry, bones).SmoothBoneWeightBoundaries(indices, weights);

        for (int row = 0; row < 2; ++row)
        {
            int V(int col) => row * 6 + col;
            Assert.Equal((1, 2, 0.9f, 0.1f), Slot(indices, weights, V(0)), SlotComparer.Instance); // ring 2
            Assert.Equal((1, 2, 0.75f, 0.25f), Slot(indices, weights, V(1)), SlotComparer.Instance); // ring 1
            Assert.Equal((1, 2, 0.5f, 0.5f), Slot(indices, weights, V(2)), SlotComparer.Instance); // ring 0
            Assert.Equal((2, 1, 0.5f, 0.5f), Slot(indices, weights, V(3)), SlotComparer.Instance); // ring 0
            Assert.Equal((2, 1, 0.75f, 0.25f), Slot(indices, weights, V(4)), SlotComparer.Instance);
            Assert.Equal((2, 1, 0.9f, 0.1f), Slot(indices, weights, V(5)), SlotComparer.Instance);
        }
    }

    [Fact]
    public void SmootherLimbBoundaryOnlyBlendsTheChildSide()
    {
        // lowerarm_l is a child of upperarm_l; only the child-side vertices blend toward the parent.
        var bones = Chain(("root", Vector3.Zero), ("upperarm_l", Vector3.UnitY), ("lowerarm_l", Vector3.UnitY));
        var geometry = Ladder(4);
        var (indices, weights) = LadderAssignments(4, 2, 1, 2);

        new WeightSmoother(geometry, bones).SmoothBoneWeightBoundaries(indices, weights);

        for (int row = 0; row < 2; ++row)
        {
            int V(int col) => row * 4 + col;
            Assert.Equal((1, 0, 1f, 0f), Slot(indices, weights, V(1))); // parent side stays rigid
            Assert.Equal((2, 1, 0.5f, 0.5f), Slot(indices, weights, V(2))); // child side blends
            Assert.Equal((2, 0, 1f, 0f), Slot(indices, weights, V(3)));
        }
    }

    [Fact]
    public void SmootherLeavesExtremityBoundariesRigid()
    {
        var bones = Chain(("root", Vector3.Zero), ("hand_l", Vector3.UnitY), ("index_01_l", Vector3.UnitY));
        var geometry = Ladder(4);
        var (indices, weights) = LadderAssignments(4, 2, 1, 2);
        var indicesBefore = (int[])indices.Clone();
        var weightsBefore = (float[])weights.Clone();

        new WeightSmoother(geometry, bones).SmoothBoneWeightBoundaries(indices, weights);

        Assert.Equal(indicesBefore, indices);
        Assert.Equal(weightsBefore, weights);
    }

    [Fact]
    public void SmootherBlendsVerticesSharingAPositionTogether()
    {
        // Vertex 4 duplicates the position of vertex 2 (a seam). Blending vertex 2 must update the duplicate as well.
        var bones = Chain(("root", Vector3.Zero), ("aaa", Vector3.UnitY), ("bbb", Vector3.UnitY));
        var geometry = Geometry(new[]
        {
            new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0), // triangle on bone 1 (vertices 0,1) / bone 2 (vertex 2)
            new Vector3(0, 1, 0),                                               // duplicate of vertex 2, not connected to any triangle
        }, 0, 1, 2);
        var (indices, weights) = Assignments(1, 1, 2, 2);

        new WeightSmoother(geometry, bones).SmoothBoneWeightBoundaries(indices, weights);

        Assert.Equal(Slot(indices, weights, 2), Slot(indices, weights, 3));
        Assert.Equal(0.5f, weights[2 * 4]);
    }

    private sealed class SlotComparer : IEqualityComparer<(int, int, float, float)>
    {
        public static readonly SlotComparer Instance = new SlotComparer();

        public bool Equals((int, int, float, float) x, (int, int, float, float) y)
            => x.Item1 == y.Item1 && x.Item2 == y.Item2 && MathF.Abs(x.Item3 - y.Item3) < 1e-5f && MathF.Abs(x.Item4 - y.Item4) < 1e-5f;

        public int GetHashCode((int, int, float, float) obj) => obj.Item1;
    }

    // ---- HeadWeightCorrector ----

    [Fact]
    public void HeadCorrectorMovesArmVerticesAboveThePlane()
    {
        var bones = Chain(("root", Vector3.Zero), ("head", Vector3.UnitY), ("upperarm_l", Vector3.UnitY));
        var geometry = Geometry(new[]
        {
            new Vector3(0, 2, 0), // above the plane, on the arm: moves to the head
            new Vector3(0, 0.5f, 0), // below the plane: untouched
            new Vector3(0, 2, 0), // above the plane, not on an arm: untouched
        });
        var (indices, weights) = Assignments(2, 2, 1);

        new HeadWeightCorrector(geometry, bones, 1.4f).ApplyHeadWeightCorrection(indices, weights);

        Assert.Equal((1, 0, 1f, 0f), Slot(indices, weights, 0));
        Assert.Equal((2, 0, 1f, 0f), Slot(indices, weights, 1));
        Assert.Equal((1, 0, 1f, 0f), Slot(indices, weights, 2));
    }

    // ---- WeightCalculator ----

    [Fact]
    public void CalculatorAssignsNearestBoneMidpointAndSkipsRootAndLeafBones()
    {
        // root(0) -> bone_a(1) at y=1 -> bone_b(2) at y=+2 above it -> bone_tip(3) leaf at y=+1.
        var bones = Chain(("root", Vector3.Zero), ("bone_a", Vector3.UnitY), ("bone_b", new Vector3(0, 2, 0)), ("bone_tip", Vector3.UnitY));
        var geometry = Geometry(new[]
        {
            new Vector3(0, 0, 0), // right at the root: the root is never assigned, so the nearest allowed midpoint wins (bone_a)
            new Vector3(0, 3.2f, 0), // near bone_b / tip: the tip is skipped
        });
        var calculator = new WeightCalculator(bones, geometry, null);
        calculator.InitializeCaches();
        var indices = new int[8];
        var weights = new float[8];

        calculator.CalculateMedianBoneWeights(indices, weights);

        Assert.Equal(1, indices[0]);
        Assert.Equal(2, indices[4]);
        Assert.Equal(1f, weights[0]);
        Assert.Equal(1f, weights[4]);
        Assert.Equal(0f, weights[1] + weights[2] + weights[3] + weights[5] + weights[6] + weights[7]);
    }
}

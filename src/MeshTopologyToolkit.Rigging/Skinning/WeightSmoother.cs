using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// Smooths skin weights at bone boundaries using vertex adjacency, with behaviour per bone category:
/// torso boundaries get a 3-ring tapering gradient, limb boundaries blend toward the parent from the child side only,
/// other boundaries get a 50/50 blend and extremity boundaries stay rigid.
/// <para>
/// The result depends on iteration order (adjacency, boundary pairs and rings are processed in insertion order and
/// later blends overwrite earlier ones), so every collection here is insertion ordered, like the JS Sets/Maps of the original.
/// </para>
/// </summary>
public sealed class WeightSmoother
{
    private enum SmoothingType { Torso, Limb, Extremity, Standard }

    private readonly struct BoundaryPair
    {
        public BoundaryPair(int vertexA, int vertexB, int boneA, int boneB, SmoothingType type)
        {
            VertexA = vertexA;
            VertexB = vertexB;
            BoneA = boneA;
            BoneB = boneB;
            Type = type;
        }

        public int VertexA { get; }
        public int VertexB { get; }
        public int BoneA { get; }
        public int BoneB { get; }
        public SmoothingType Type { get; }
    }

    private readonly SkinGeometry _geometry;
    private readonly IReadOnlyList<Node> _bones;
    private readonly BoneClassifier _classifier;

    public WeightSmoother(SkinGeometry geometry, IReadOnlyList<Node> bones)
    {
        _geometry = geometry;
        _bones = bones;
        _classifier = new BoneClassifier(bones);
    }

    public void SmoothBoneWeightBoundaries(int[] skinIndices, float[] skinWeights)
    {
        var adjacency = BuildVertexAdjacency();
        var positionToIndices = BuildPositionMap();

        // Pass 1: find all boundary vertex pairs and classify them.
        var pairs = FindBoundaryPairs(skinIndices, skinWeights, adjacency);

        // Pass 2: torso multi-ring smoothing. Pass 3: limb directional smoothing. Pass 4: standard smoothing.
        ApplyTorsoSmoothing(skinIndices, skinWeights, adjacency, positionToIndices, pairs);
        ApplyLimbSmoothing(skinIndices, skinWeights, positionToIndices, pairs);
        ApplyStandardSmoothing(skinIndices, skinWeights, positionToIndices, pairs);

        // Pass 5: extremity boundaries are intentionally left untouched.
    }

    /// <summary>Adjacent vertices that are each 100% on a different bone. Exact equality with 1.0 is intended (weights are assigned, not computed).</summary>
    private List<BoundaryPair> FindBoundaryPairs(int[] skinIndices, float[] skinWeights, List<int>[] adjacency)
    {
        var visited = new HashSet<(int, int)>();
        var pairs = new List<BoundaryPair>();

        for (int i = 0; i < _geometry.VertexCount; ++i)
        {
            int boneA = skinIndices[i * 4];
            if (skinWeights[i * 4] != 1.0f)
                continue;

            foreach (int j in adjacency[i])
            {
                int boneB = skinIndices[j * 4];
                if (boneA == boneB || skinWeights[j * 4] != 1.0f)
                    continue;

                var key = i < j ? (i, j) : (j, i);
                if (!visited.Add(key))
                    continue;

                var type = SmoothingType.Standard;
                if (_classifier.IsTorsoBoundary(boneA, boneB))
                    type = SmoothingType.Torso;
                else if (_classifier.IsLimbBoundary(boneA, boneB))
                    type = SmoothingType.Limb;
                else if (_classifier.IsExtremityBoundary(boneA, boneB))
                    type = SmoothingType.Extremity;

                pairs.Add(new BoundaryPair(i, j, boneA, boneB, type));
            }
        }
        return pairs;
    }

    /// <summary>
    /// Ring 0 (boundary) blends 50/50; ring 1 and ring 2 expand over same-bone neighbours with a secondary weight of 0.25 and 0.10.
    /// </summary>
    private void ApplyTorsoSmoothing(int[] skinIndices, float[] skinWeights, List<int>[] adjacency,
        Dictionary<(long, long, long), List<int>> positionToIndices, List<BoundaryPair> pairs)
    {
        var torsoPairs = pairs.Where(p => p.Type == SmoothingType.Torso).ToList();
        if (torsoPairs.Count == 0)
            return;

        float[] ringWeights = { 0.5f, 0.25f, 0.10f };
        var processed = new HashSet<int>();
        var currentRing = new OrderedSet<int>();

        foreach (var pair in torsoPairs)
        {
            BlendVertexPair(skinIndices, skinWeights, positionToIndices, pair.VertexA, pair.VertexB, pair.BoneA, pair.BoneB, ringWeights[0]);
            processed.Add(pair.VertexA);
            processed.Add(pair.VertexB);
            currentRing.Add(pair.VertexA);
            currentRing.Add(pair.VertexB);
        }

        for (int ring = 1; ring < ringWeights.Length; ++ring)
        {
            var nextRing = new OrderedSet<int>();
            float secondaryWeight = ringWeights[ring];

            foreach (int vertex in currentRing)
            {
                int primaryBone = skinIndices[vertex * 4];

                foreach (int neighbor in adjacency[vertex])
                {
                    if (processed.Contains(neighbor))
                        continue;

                    int neighborBone = skinIndices[neighbor * 4];

                    // Only expand into vertices that share the same primary bone.
                    if (neighborBone != primaryBone)
                        continue;
                    if (skinWeights[neighbor * 4] != 1.0f)
                        continue;

                    // The bone to blend with is the secondary influence the current ring vertex already received.
                    int otherBone = FindNeighborBoneFromBoundary(vertex, skinIndices, primaryBone);
                    if (otherBone == -1)
                        continue;

                    foreach (int shared in GetSharedVertices(neighbor, positionToIndices))
                        WriteBlend(skinIndices, skinWeights, shared, neighborBone, otherBone, secondaryWeight);

                    processed.Add(neighbor);
                    nextRing.Add(neighbor);
                }
            }
            currentRing = nextRing;
        }
    }

    /// <summary>
    /// Limb smoothing blends toward the child bone direction only: when A is the parent of B, only the B-side vertex blends
    /// (50/50) toward A. This keeps elbow movement from deforming the bicep. Without a parent-child relation, falls back to a symmetric blend.
    /// </summary>
    private void ApplyLimbSmoothing(int[] skinIndices, float[] skinWeights,
        Dictionary<(long, long, long), List<int>> positionToIndices, List<BoundaryPair> pairs)
    {
        foreach (var pair in pairs)
        {
            if (pair.Type != SmoothingType.Limb)
                continue;

            if (IsParentOf(pair.BoneA, pair.BoneB))
            {
                BlendSingleSide(skinIndices, skinWeights, positionToIndices, pair.VertexB, pair.BoneB, pair.BoneA, 0.5f);
            }
            else if (IsParentOf(pair.BoneB, pair.BoneA))
            {
                BlendSingleSide(skinIndices, skinWeights, positionToIndices, pair.VertexA, pair.BoneA, pair.BoneB, 0.5f);
            }
            else
            {
                BlendVertexPair(skinIndices, skinWeights, positionToIndices, pair.VertexA, pair.VertexB, pair.BoneA, pair.BoneB, 0.5f);
            }
        }
    }

    private void ApplyStandardSmoothing(int[] skinIndices, float[] skinWeights,
        Dictionary<(long, long, long), List<int>> positionToIndices, List<BoundaryPair> pairs)
    {
        foreach (var pair in pairs)
        {
            if (pair.Type == SmoothingType.Standard)
                BlendVertexPair(skinIndices, skinWeights, positionToIndices, pair.VertexA, pair.VertexB, pair.BoneA, pair.BoneB, 0.5f);
        }
    }

    private void BlendVertexPair(int[] skinIndices, float[] skinWeights, Dictionary<(long, long, long), List<int>> positionToIndices,
        int vertexA, int vertexB, int boneA, int boneB, float secondaryWeight)
    {
        foreach (int shared in GetSharedVertices(vertexA, positionToIndices))
            WriteBlend(skinIndices, skinWeights, shared, boneA, boneB, secondaryWeight);
        foreach (int shared in GetSharedVertices(vertexB, positionToIndices))
            WriteBlend(skinIndices, skinWeights, shared, boneB, boneA, secondaryWeight);
    }

    private void BlendSingleSide(int[] skinIndices, float[] skinWeights, Dictionary<(long, long, long), List<int>> positionToIndices,
        int vertex, int primaryBone, int secondaryBone, float secondaryWeight)
    {
        foreach (int shared in GetSharedVertices(vertex, positionToIndices))
            WriteBlend(skinIndices, skinWeights, shared, primaryBone, secondaryBone, secondaryWeight);
    }

    private static void WriteBlend(int[] skinIndices, float[] skinWeights, int vertex, int primaryBone, int secondaryBone, float secondaryWeight)
    {
        int o = vertex * 4;
        skinIndices[o] = primaryBone;
        skinIndices[o + 1] = secondaryBone;
        skinIndices[o + 2] = 0;
        skinIndices[o + 3] = 0;
        skinWeights[o] = 1.0f - secondaryWeight;
        skinWeights[o + 1] = secondaryWeight;
        skinWeights[o + 2] = 0f;
        skinWeights[o + 3] = 0f;
    }

    private bool IsParentOf(int parentIndex, int childIndex)
    {
        if (parentIndex < 0 || parentIndex >= _bones.Count || childIndex < 0 || childIndex >= _bones.Count)
            return false;
        return ReferenceEquals(_bones[childIndex].Parent, _bones[parentIndex]);
    }

    /// <summary>
    /// The secondary bone of an already-blended vertex. Bone index 0 is treated as "none", like the original
    /// (index 0 is the root bone, which never receives vertices).
    /// </summary>
    private static int FindNeighborBoneFromBoundary(int vertex, int[] skinIndices, int primaryBone)
    {
        int secondary = skinIndices[vertex * 4 + 1];
        return secondary != primaryBone && secondary != 0 ? secondary : -1;
    }

    private IReadOnlyList<int> GetSharedVertices(int vertex, Dictionary<(long, long, long), List<int>> positionToIndices)
    {
        return positionToIndices.TryGetValue(PositionKey(_geometry.Positions[vertex]), out var shared) ? shared : new List<int> { vertex };
    }

    /// <summary>Positions equal to 6 decimals share a key (the original used toFixed(6) strings). Rounded integers avoid the "-0.000000" string issue.</summary>
    private static (long, long, long) PositionKey(Vector3 p)
        => ((long)MathF.Round(p.X * 1e6f), (long)MathF.Round(p.Y * 1e6f), (long)MathF.Round(p.Z * 1e6f));

    private Dictionary<(long, long, long), List<int>> BuildPositionMap()
    {
        var map = new Dictionary<(long, long, long), List<int>>();
        for (int i = 0; i < _geometry.VertexCount; ++i)
        {
            var key = PositionKey(_geometry.Positions[i]);
            if (!map.TryGetValue(key, out var list))
                map[key] = list = new List<int>();
            list.Add(i);
        }
        return map;
    }

    /// <summary>Neighbour lists in first-seen order (insertion ordered, duplicates ignored).</summary>
    private List<int>[] BuildVertexAdjacency()
    {
        var sets = new OrderedSet<int>[_geometry.VertexCount];
        for (int i = 0; i < sets.Length; ++i)
            sets[i] = new OrderedSet<int>();

        var indices = _geometry.TriangleIndices;
        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            int a = indices[i], b = indices[i + 1], c = indices[i + 2];
            sets[a].Add(b); sets[a].Add(c);
            sets[b].Add(a); sets[b].Add(c);
            sets[c].Add(a); sets[c].Add(b);
        }

        var result = new List<int>[sets.Length];
        for (int i = 0; i < sets.Length; ++i)
            result[i] = new List<int>(sets[i]);
        return result;
    }
}

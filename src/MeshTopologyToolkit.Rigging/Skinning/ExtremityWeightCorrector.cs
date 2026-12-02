using System.Numerics;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// Reassigns "parent-side" vertices away from extremity bones.
/// Extremity bones (fingers, toes) are short, so the closest-midpoint assignment can grab vertices that sit behind the
/// bone start joint (knuckle/palm vertices pulled onto a finger). For every vertex owned by an extremity bone, if it lies
/// on the parent side of the start joint (negative projection on the head-to-child axis) it moves to the bone parent.
/// </summary>
public sealed class ExtremityWeightCorrector
{
    private readonly SkinGeometry _geometry;
    private readonly IReadOnlyList<Node> _bones;
    private readonly BoneClassifier _classifier;
    private readonly Dictionary<Node, int> _boneToIndex = new Dictionary<Node, int>();

    public ExtremityWeightCorrector(SkinGeometry geometry, IReadOnlyList<Node> bones)
    {
        _geometry = geometry;
        _bones = bones;
        _classifier = new BoneClassifier(bones);
        for (int i = 0; i < bones.Count; ++i)
            _boneToIndex[bones[i]] = i;
    }

    /// <summary>Modifies <paramref name="skinIndices"/> in place. Runs before smoothing so the smoother sees the corrected assignments.</summary>
    public void ApplyExtremityWeightCorrection(int[] skinIndices, float[] skinWeights)
    {
        var axes = BuildExtremityBoneAxes();
        for (int v = 0; v < _geometry.VertexCount; ++v)
        {
            int o = v * 4;
            if (!axes.TryGetValue(skinIndices[o], out var axis))
                continue; // not an extremity bone (or no valid parent)

            var toVertex = _geometry.Positions[v] - axis.Head;
            if (Vector3.Dot(toVertex, axis.Direction) < 0f)
                skinIndices[o] = axis.ParentIndex;
        }
    }

    private readonly struct Axis
    {
        public Axis(Vector3 head, Vector3 direction, int parentIndex)
        {
            Head = head;
            Direction = direction;
            ParentIndex = parentIndex;
        }

        public Vector3 Head { get; }
        public Vector3 Direction { get; }
        public int ParentIndex { get; }
    }

    private Dictionary<int, Axis> BuildExtremityBoneAxes()
    {
        var axes = new Dictionary<int, Axis>();
        for (int i = 0; i < _bones.Count; ++i)
        {
            if (_classifier.GetCategory(i) != BoneCategory.Extremity)
                continue;
            var bone = _bones[i];
            var parent = bone.Parent;
            if (parent == null || !_boneToIndex.TryGetValue(parent, out int parentIndex))
                continue; // the parent is not a skinning bone (e.g. armature root)

            var head = BoneUtilities.WorldPosition(bone);

            // The axis points from the start joint toward the child (down the finger).
            // Leaf bones with no child use the direction away from the parent.
            var primaryChild = BoneUtilities.PrimaryChildBone(bone);
            Vector3 direction = primaryChild != null
                ? BoneUtilities.DirectionBetween(head, BoneUtilities.WorldPosition(primaryChild))
                : BoneUtilities.DirectionBetween(BoneUtilities.WorldPosition(parent), head);

            axes[i] = new Axis(head, direction, parentIndex);
        }
        return axes;
    }
}

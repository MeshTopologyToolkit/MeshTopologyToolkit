using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>
/// Gives every vertex to the single nearest bone midpoint (weight 1.0), with a special rule for the hips/pelvis
/// of human rigs. Fills 4 index and 4 weight slots per vertex.
/// </summary>
public sealed class WeightCalculator
{
    private readonly IReadOnlyList<Node> _bones;
    private readonly SkinGeometry _geometry;
    private readonly SkeletonType? _skeletonType;

    private Vector3[] _midpoints = Array.Empty<Vector3>();
    private readonly HashSet<int> _skippedBones = new HashSet<int>();

    // Vertices below this world height cannot belong to the hips (they are legs). NegativeInfinity disables the rule.
    private float _crotchHeight = float.NegativeInfinity;

    public WeightCalculator(IReadOnlyList<Node> bones, SkinGeometry geometry, SkeletonType? skeletonType)
    {
        _bones = bones;
        _geometry = geometry;
        _skeletonType = skeletonType;
    }

    /// <summary>World height of the crotch gap under the hips (only meaningful for human rigs; infinity-negative otherwise).</summary>
    public float CrotchHeight => _crotchHeight;

    public IReadOnlyList<Vector3> CachedMedianChildBonePositions => _midpoints;

    /// <summary>Pre-computes bone midpoints, the skipped-bone set and the crotch height. Must be called before <see cref="CalculateMedianBoneWeights"/>.</summary>
    public void InitializeCaches()
    {
        _midpoints = new Vector3[_bones.Count];
        for (int i = 0; i < _bones.Count; ++i)
            _midpoints[i] = BoneUtilities.MidpointToChild(_bones[i]);

        // The root bone is only for global transform changes, and leaf/orientation bones exist only to orient
        // their parent: neither should be assigned any vertices.
        _skippedBones.Clear();
        for (int i = 0; i < _bones.Count; ++i)
        {
            if (_bones[i].Name == "root" || BoneUtilities.IsLeafBone(_bones[i]))
                _skippedBones.Add(i);
        }

        _crotchHeight = _skeletonType == SkeletonType.Human ? CalculateCrotchHeight() : float.NegativeInfinity;
    }

    public void CalculateMedianBoneWeights(int[] skinIndices, float[] skinWeights)
    {
        for (int v = 0; v < _geometry.VertexCount; ++v)
        {
            var position = _geometry.Positions[v];
            float closestDistance = 1000f; // arbitrary large number to start with
            int closest = 0;

            for (int b = 0; b < _bones.Count; ++b)
            {
                if (_skippedBones.Contains(b))
                    continue;

                // Hip bones get custom logic: a vertex below the crotch is part of a leg, so the hips ignore it.
                // This stops the hips stealing leg vertices when the legs are closer to the pelvis than to the knees.
                // Deviation from TS: it compared a *distance* to the vertex Y (mixing a length with an absolute height);
                // here the crotch height is computed as an absolute Y and compared with the vertex Y.
                if (_skeletonType == SkeletonType.Human && IsHipsBone(_bones[b]) && position.Y < _crotchHeight)
                    continue;

                float distance = Vector3.Distance(_midpoints[b], position);
                if (distance < closestDistance)
                {
                    closestDistance = distance;
                    closest = b;
                }
            }

            int o = v * 4;
            skinIndices[o] = closest;
            skinIndices[o + 1] = 0;
            skinIndices[o + 2] = 0;
            skinIndices[o + 3] = 0;
            skinWeights[o] = 1f; // closest bone is always 100% weight
            skinWeights[o + 1] = 0f;
            skinWeights[o + 2] = 0f;
            skinWeights[o + 3] = 0f;
        }
    }

    private static bool IsHipsBone(Node bone)
    {
        var name = bone.Name ?? string.Empty;
        return name.Contains("hips") || name.Contains("pelvis");
    }

    /// <summary>
    /// Casts a ray straight down from the position-tracking bone midpoint (pelvis for humans) to the first mesh hit
    /// (the underside of the crotch) and returns that height, lowered by a 10% buffer of the ray length so vertices
    /// right at the intersection still count as hips. Returns negative infinity when the ray misses.
    /// </summary>
    private float CalculateCrotchHeight()
    {
        var trackingName = RigConfig.For(_skeletonType!.Value).PositionTrackingBoneName;
        int boneIndex = -1;
        for (int i = 0; i < _bones.Count; ++i)
        {
            if ((_bones[i].Name ?? string.Empty).ToLowerInvariant().Contains(trackingName.ToLowerInvariant()))
            {
                boneIndex = i;
                break;
            }
        }
        if (boneIndex < 0)
            throw new InvalidOperationException($"Position tracking bone '{trackingName}' not found in skeleton");

        var origin = _midpoints[boneIndex];
        var hit = RayTriangle.NearestHit(origin, new Vector3(0, -1, 0), _geometry.Positions, _geometry.TriangleIndices);
        if (!hit.HasValue)
            return float.NegativeInfinity;

        float distanceToBottom = hit.Value * 1.1f; // buffer zone to make sure to include vertices at the intersection
        return origin.Y - distanceToBottom;
    }
}

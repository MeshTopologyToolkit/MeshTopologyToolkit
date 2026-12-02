using System.Numerics;
using MeshTopologyToolkit.Rigging.Skeletons;
using MeshTopologyToolkit.Rigging.Templates;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>Options for <see cref="AutoSkinner"/>.</summary>
public sealed class SkinningOptions
{
    /// <summary>Move arm-weighted vertices above <see cref="PreviewPlaneHeight"/> to the head (for chibi style characters).</summary>
    public bool HeadWeightCorrection { get; set; }

    /// <summary>World height above which head correction applies.</summary>
    public float PreviewPlaneHeight { get; set; } = 1.4f;
}

/// <summary>Raw solver output: 4 bone indices and 4 weights per vertex (position element), indexing the bone list.</summary>
public sealed class SkinWeights
{
    public SkinWeights(int[] indices, float[] weights)
    {
        Indices = indices;
        Weights = weights;
    }

    public int[] Indices { get; }
    public float[] Weights { get; }
    public int VertexCount => Indices.Length / 4;
}

/// <summary>
/// Automatic skinning of meshes to a bone hierarchy. Pipeline (ported from SkinningAlgorithm.ts):
/// nearest-bone-midpoint assignment, extremity correction, boundary smoothing, normalisation, optional head correction.
/// </summary>
public sealed class AutoSkinner
{
    private readonly IReadOnlyList<Node> _bones;
    private readonly Node _skeletonRoot;
    private readonly SkeletonType _skeletonType;

    /// <param name="skeletonRoot">The root bone (e.g. "root", not the "Armature" parent). Its depth-first bone list defines the joint order.</param>
    public AutoSkinner(Node skeletonRoot, SkeletonType skeletonType)
    {
        _skeletonRoot = skeletonRoot;
        _skeletonType = skeletonType;
        _bones = BoneUtilities.BoneListFromHierarchy(skeletonRoot);
    }

    /// <summary>The bones in joint-index order.</summary>
    public IReadOnlyList<Node> Bones => _bones;

    /// <summary>Runs the weight pipeline on world-space geometry and returns raw indices/weights (4 per vertex).</summary>
    public SkinWeights CalculateIndexesAndWeights(SkinGeometry geometry, SkinningOptions? options = null)
    {
        options ??= new SkinningOptions();
        int n = geometry.VertexCount;
        var indices = new int[n * 4];
        var weights = new float[n * 4];

        var calculator = new WeightCalculator(_bones, geometry, _skeletonType);
        calculator.InitializeCaches();
        calculator.CalculateMedianBoneWeights(indices, weights);

        // Pull parent-side vertices off extremity bones before smoothing, so the smoother sees the corrected assignments.
        new ExtremityWeightCorrector(geometry, _bones).ApplyExtremityWeightCorrection(indices, weights);

        new WeightSmoother(geometry, _bones).SmoothBoneWeightBoundaries(indices, weights);

        new WeightNormalizer(geometry).NormalizeWeights(weights);

        if (options.HeadWeightCorrection)
            new HeadWeightCorrector(geometry, _bones, options.PreviewPlaneHeight).ApplyHeadWeightCorrection(indices, weights);

        return new SkinWeights(indices, weights);
    }

    /// <summary>
    /// Skins the mesh of <paramref name="meshNode"/> to the skeleton: writes the Joints/Weights attributes
    /// and attaches a new <see cref="Skin"/> to the node mesh reference (also returned).
    /// Supports <see cref="UnifiedIndexedMesh"/> and <see cref="SeparatedIndexedMesh"/>.
    /// </summary>
    public Skin Skin(Node meshNode, SkinningOptions? options = null)
    {
        var reference = meshNode.Mesh ?? throw new ArgumentException("The node has no mesh", nameof(meshNode));
        var meshToWorld = meshNode.GetWorldSpaceTransform().ToMatrix();

        var geometry = SkinGeometry.FromMesh(reference.Mesh, meshToWorld);
        var result = CalculateIndexesAndWeights(geometry, options);
        WriteAttributes(reference.Mesh, result);

        var skin = CreateSkin(meshToWorld);
        reference.Skin = skin;
        return skin;
    }

    /// <summary>Skins several mesh nodes; each gets its own Skin (sharing joints).</summary>
    public IReadOnlyList<Skin> Skin(IEnumerable<Node> meshNodes, SkinningOptions? options = null)
        => meshNodes.Select(_ => Skin(_, options)).ToList();

    /// <summary>
    /// Creates a skin for the bone list. The inverse bind matrix maps mesh-local vertices to joint space at the current pose:
    /// <c>IBM = meshWorld * inverse(jointWorld)</c> (row-vector convention), so that <c>p * IBM * jointWorld</c> reproduces
    /// <c>p * meshWorld</c> at the bind pose.
    /// </summary>
    public Skin CreateSkin(Matrix4x4 meshToWorld)
    {
        var skin = new Skin { Skeleton = _skeletonRoot };
        foreach (var bone in _bones)
        {
            var jointWorld = bone.GetWorldSpaceTransform().ToMatrix();
            if (!Matrix4x4.Invert(jointWorld, out var inverse))
                throw new InvalidOperationException($"Bone '{bone.Name}' has a non-invertible world transform");
            skin.Joints.Add(bone);
            skin.InverseBindMatrices.Add(meshToWorld * inverse);
        }
        return skin;
    }

    private static void WriteAttributes(IMesh mesh, SkinWeights result)
    {
        int n = result.VertexCount;
        var joints = new ListMeshVertexAttribute<Vector4>(n);
        var weights = new ListMeshVertexAttribute<Vector4>(n);
        for (int i = 0; i < n; ++i)
        {
            int o = i * 4;
            joints.Add(new Vector4(result.Indices[o], result.Indices[o + 1], result.Indices[o + 2], result.Indices[o + 3]));
            weights.Add(new Vector4(result.Weights[o], result.Weights[o + 1], result.Weights[o + 2], result.Weights[o + 3]));
        }

        switch (mesh)
        {
            case UnifiedIndexedMesh unified:
                unified.SetAttribute(MeshAttributeKey.Joints, joints);
                unified.SetAttribute(MeshAttributeKey.Weights, weights);
                break;
            case SeparatedIndexedMesh separated:
                // Weights are per position element, so they share the position indices.
                var positionIndices = separated.GetAttributeIndices(MeshAttributeKey.Position);
                separated.SetAttribute(MeshAttributeKey.Joints, joints, positionIndices);
                separated.SetAttribute(MeshAttributeKey.Weights, weights, positionIndices);
                break;
            default:
                throw new NotSupportedException($"Mesh type {mesh.GetType().Name} is not supported; use UnifiedIndexedMesh or SeparatedIndexedMesh.");
        }
    }
}

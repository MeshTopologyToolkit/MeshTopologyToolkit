using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>A disconnected bone hierarchy found in a model, and the skinned meshes bound to it.</summary>
public sealed class RootBoneChain
{
    public RootBoneChain(Node rootBone, int boneCount, IReadOnlyList<Node> skinnedMeshNodes, int vertexCount)
    {
        RootBone = rootBone;
        BoneCount = boneCount;
        SkinnedMeshNodes = skinnedMeshNodes;
        VertexCount = vertexCount;
    }

    public Node RootBone { get; }
    public int BoneCount { get; }
    public IReadOnlyList<Node> SkinnedMeshNodes { get; }
    public int VertexCount { get; }
}

/// <summary>
/// Resolves imports that contain several disconnected bone hierarchies (typical for FBX): keeps one hierarchy and removes the
/// rest, together with meshes bound only to removed bones; remaps the skin of kept meshes. Ported from MultiRootSkeletonResolver.ts.
/// A "bone" here is any joint of any skin in the model.
/// </summary>
public static class MultiRootSkeletonResolver
{
    public static IReadOnlyList<RootBoneChain> FindRootBoneChains(Node model)
    {
        var skinned = SkinnedNodes(model);
        var joints = AllJoints(skinned);
        var roots = FindRootBones(skinned, joints);
        return roots.Select(root =>
        {
            var meshes = skinned.Where(n => n.Mesh!.Skin!.Joints.Any(j => IsInChain(j, root))).ToList();
            int boneCount = new[] { root }.Concat(root.VisitAllChildren()).Count(joints.Contains);
            int vertexCount = 0;
            foreach (var m in meshes)
            {
                if (m.Mesh!.Mesh.TryGetAttributeIndices(MeshAttributeKey.Position, out var idx))
                    vertexCount += idx.Count;
            }
            return new RootBoneChain(root, boneCount, meshes, vertexCount);
        }).ToList();
    }

    public static bool HasMultipleRootBones(Node model)
    {
        var skinned = SkinnedNodes(model);
        return FindRootBones(skinned, AllJoints(skinned)).Count > 1;
    }

    /// <summary>
    /// Keeps only the hierarchy rooted at <paramref name="keptRoot"/>. Meshes bound only to removed hierarchies are detached;
    /// kept meshes get a rebuilt <see cref="Skin"/> without removed joints, their JOINTS attribute is remapped and removed
    /// influences are zeroed and the remaining weights renormalised. Returns false if <paramref name="keptRoot"/> is not a root bone.
    /// </summary>
    public static bool KeepSingleRootBone(Node model, Node keptRoot)
    {
        var chains = FindRootBoneChains(model);
        var kept = chains.FirstOrDefault(c => c.RootBone == keptRoot);
        if (kept == null)
            return false;

        var removedChains = chains.Where(c => c != kept).ToList();
        var removedBones = new HashSet<Node>();
        foreach (var chain in removedChains)
        {
            foreach (var n in new[] { chain.RootBone }.Concat(chain.RootBone.VisitAllChildren()))
                removedBones.Add(n);
        }

        var meshesToRemove = new List<Node>();
        foreach (var node in SkinnedNodes(model))
        {
            var skin = node.Mesh!.Skin!;
            if (!skin.Joints.Any(j => IsInChain(j, keptRoot)))
            {
                meshesToRemove.Add(node);
                continue;
            }

            var newIndexByOld = new int[skin.Joints.Count];
            var keptJoints = new List<Node>();
            var keptInverses = new List<Matrix4x4>();
            for (int i = 0; i < skin.Joints.Count; ++i)
            {
                if (removedBones.Contains(skin.Joints[i]))
                {
                    newIndexByOld[i] = -1;
                    continue;
                }
                newIndexByOld[i] = keptJoints.Count;
                keptJoints.Add(skin.Joints[i]);
                keptInverses.Add(skin.InverseBindMatrices[i]);
            }

            var newSkin = new Skin { Name = skin.Name, Skeleton = keptRoot };
            foreach (var j in keptJoints) newSkin.Joints.Add(j);
            foreach (var m in keptInverses) newSkin.InverseBindMatrices.Add(m);
            node.Mesh.Skin = newSkin;

            RemapSkinAttributes(node.Mesh.Mesh, newIndexByOld);
        }

        foreach (var node in meshesToRemove)
            node.Detach();
        foreach (var chain in removedChains)
            chain.RootBone.Detach();
        return true;
    }

    private static void RemapSkinAttributes(IMesh mesh, int[] newIndexByOld)
    {
        if (!mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Joints, out var joints) ||
            !mesh.TryGetAttribute<Vector4>(MeshAttributeKey.Weights, out var weights) ||
            joints.Count != weights.Count)
            return;

        var newJoints = new ListMeshVertexAttribute<Vector4>(joints.Count);
        var newWeights = new ListMeshVertexAttribute<Vector4>(weights.Count);
        for (int i = 0; i < joints.Count; ++i)
        {
            var j = new float[] { joints[i].X, joints[i].Y, joints[i].Z, joints[i].W };
            var w = new float[] { weights[i].X, weights[i].Y, weights[i].Z, weights[i].W };
            for (int c = 0; c < 4; ++c)
            {
                int old = (int)j[c];
                int mapped = old >= 0 && old < newIndexByOld.Length ? newIndexByOld[old] : -1;
                if (mapped < 0)
                {
                    j[c] = 0;
                    w[c] = 0;
                }
                else
                {
                    j[c] = mapped;
                }
            }
            // Renormalise so zeroed influences do not shrink the skin.
            float total = w[0] + w[1] + w[2] + w[3];
            if (total > 0f && total != 1f)
            {
                for (int c = 0; c < 4; ++c)
                    w[c] /= total;
            }
            newJoints.Add(new Vector4(j[0], j[1], j[2], j[3]));
            newWeights.Add(new Vector4(w[0], w[1], w[2], w[3]));
        }
        mesh.ReplaceAttribute(MeshAttributeKey.Joints, newJoints);
        mesh.ReplaceAttribute(MeshAttributeKey.Weights, newWeights);
    }

    private static List<Node> SkinnedNodes(Node model)
        => new[] { model }.Concat(model.VisitAllChildren()).Where(n => n.Mesh?.Skin != null).ToList();

    private static HashSet<Node> AllJoints(IEnumerable<Node> skinnedNodes)
    {
        var set = new HashSet<Node>();
        foreach (var n in skinnedNodes)
            foreach (var j in n.Mesh!.Skin!.Joints)
                set.Add(j);
        return set;
    }

    /// <summary>A bone is a root when its parent is not itself a joint. Only joints referenced by skins are considered.</summary>
    private static List<Node> FindRootBones(IEnumerable<Node> skinnedNodes, HashSet<Node> joints)
    {
        var roots = new List<Node>();
        foreach (var n in skinnedNodes)
        {
            foreach (var j in n.Mesh!.Skin!.Joints)
            {
                bool isRoot = j.Parent == null || !joints.Contains(j.Parent);
                if (isRoot && !roots.Contains(j))
                    roots.Add(j);
            }
        }
        return roots;
    }

    private static bool IsInChain(Node bone, Node root)
    {
        for (Node? c = bone; c != null; c = c.Parent)
        {
            if (c == root)
                return true;
        }
        return false;
    }
}

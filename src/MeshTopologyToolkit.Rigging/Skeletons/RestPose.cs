using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>Local transform of a bone at rest.</summary>
public readonly struct BoneRestTransform
{
    public BoneRestTransform(Vector3 position, Quaternion rotation, Vector3 scale)
    {
        Position = position;
        Rotation = rotation;
        Scale = scale;
    }

    public Vector3 Position { get; }
    public Quaternion Rotation { get; }
    public Vector3 Scale { get; }

    public static BoneRestTransform FromNode(Node node)
    {
        var trs = node.Transform.ToTRS();
        return new BoneRestTransform(trs.Translation, trs.Rotation, trs.Scale);
    }

    public RigTransform ToRigTransform() => new RigTransform(Rotation, Position, Scale);
}

/// <summary>Rest pose capture and recovery (ported from RetargetUtils.ts).</summary>
public static class RestPose
{
    /// <summary>
    /// Snapshots the local transform of every bone. Call while the skeleton is known to be at rest, before anything animates the nodes.
    /// (<see cref="SkeletonPose"/> never mutates nodes, so this is mostly useful when the nodes are edited elsewhere.)
    /// </summary>
    public static BoneRestTransform[] Capture(IReadOnlyList<Node> bones)
    {
        var result = new BoneRestTransform[bones.Count];
        for (int i = 0; i < bones.Count; ++i)
            result[i] = BoneRestTransform.FromNode(bones[i]);
        return result;
    }

    /// <summary>
    /// Recovers the rest pose of a skin's joints from its inverse bind matrices, without relying on the joints' current
    /// (possibly animated) transforms. At rest skinning is the identity, so a joint's rest world matrix is the inverse of
    /// its inverse bind matrix. Joints whose parent is not a joint are divided by that parent's current world matrix.
    /// </summary>
    /// <param name="skin">The skin; <see cref="Skin.InverseBindMatrices"/> are in the core's row-vector convention.</param>
    /// <param name="meshMovedSinceBind">
    /// <c>inverse(meshWorldAtBind) * meshWorldNow</c> if the skinned node was moved or scaled after binding; identity otherwise.
    /// </param>
    public static BoneRestTransform[] CaptureFromBindPose(Skin skin, Matrix4x4? meshMovedSinceBind = null)
    {
        var joints = skin.Joints;
        var move = meshMovedSinceBind ?? Matrix4x4.Identity;
        var indexOf = new Dictionary<Node, int>(joints.Count);
        for (int i = 0; i < joints.Count; ++i)
            indexOf[joints[i]] = i;

        var restWorld = new Matrix4x4[joints.Count];
        for (int i = 0; i < joints.Count; ++i)
        {
            if (!Matrix4x4.Invert(skin.InverseBindMatrices[i], out var world))
                throw new InvalidOperationException($"Inverse bind matrix of joint '{joints[i].Name}' is not invertible.");
            restWorld[i] = world * move;
        }

        var result = new BoneRestTransform[joints.Count];
        for (int i = 0; i < joints.Count; ++i)
        {
            Matrix4x4 parentInverse;
            var parent = joints[i].Parent;
            if (parent != null && indexOf.TryGetValue(parent, out var pi))
            {
                if (!Matrix4x4.Invert(restWorld[pi], out parentInverse))
                    throw new InvalidOperationException($"Rest world matrix of joint '{parent.Name}' is not invertible.");
            }
            else if (parent != null)
            {
                if (!Matrix4x4.Invert(parent.GetWorldSpaceTransform().ToMatrix(), out parentInverse))
                    throw new InvalidOperationException($"World matrix of '{parent.Name}' is not invertible.");
            }
            else
            {
                parentInverse = Matrix4x4.Identity;
            }

            // Row-vector convention: world = local * parentWorld, so local = world * inverse(parentWorld).
            var local = restWorld[i] * parentInverse;
            if (!Matrix4x4.Decompose(local, out var scale, out var rotation, out var translation))
            {
                scale = Vector3.One;
                rotation = Quaternion.Identity;
                translation = local.Translation;
            }
            result[i] = new BoneRestTransform(translation, rotation, scale);
        }
        return result;
    }

    /// <summary>
    /// Makes an independent working copy of a skeleton pose restored to <paramref name="rest"/> (or to the source's rest pose).
    /// Because poses never touch the nodes, the live scene is safe from retargeting.
    /// </summary>
    public static SkeletonPose CloneSkeleton(SkeletonPose source, IReadOnlyList<BoneRestTransform>? rest = null)
    {
        // Divergence: three.js only warned on a count mismatch and left the clone as-is; here it is an ArgumentException.
        if (rest == null)
        {
            var own = new BoneRestTransform[source.Count];
            for (int i = 0; i < own.Length; ++i)
                own[i] = new BoneRestTransform(source.Rest(i).Position, source.Rest(i).Rotation, source.Rest(i).Scale);
            rest = own;
        }
        return new SkeletonPose(source.Nodes, rest, source.RootOffset);
    }
}

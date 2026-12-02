using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>
/// Rig data about a single joint (RigItem.ts): its indices plus the swing and twist directions expressed in the joint's
/// rest-pose local space, so differences in rest orientation between rigs cancel out.
/// </summary>
public sealed class RigItem
{
    /// <summary>Joint index.</summary>
    public int Index { get; private set; } = -1;

    /// <summary>Parent joint index.</summary>
    public int ParentIndex { get; private set; } = -1;

    /// <summary>Swing direction in the joint's rest local space (default Z).</summary>
    public Vector3 Swing { get; private set; } = new Vector3(0, 0, 1);

    /// <summary>Twist direction in the joint's rest local space (default Y).</summary>
    public Vector3 Twist { get; private set; } = new Vector3(0, 1, 0);

    /// <summary>
    /// Initializes from a joint of the rest pose. <paramref name="swing"/> and <paramref name="twist"/> are canonical world
    /// directions (when the rig is in its rest pose) that get converted into the joint's local space via its inverse world rotation.
    /// </summary>
    public RigItem FromJoint(RetargetJoint joint, Vector3? swing = null, Vector3? twist = null)
    {
        Index = joint.Index;
        ParentIndex = joint.ParentIndex;

        if (swing.HasValue || twist.HasValue)
        {
            var inverse = QuaternionUtils.SafeInverse(joint.World.Rotation);
            if (swing.HasValue)
                Swing = Vector3.Transform(swing.Value, inverse);
            if (twist.HasValue)
                Twist = Vector3.Transform(twist.Value, inverse);
        }
        return this;
    }
}

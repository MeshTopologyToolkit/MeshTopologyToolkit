using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>
/// "Move bone independently": moving a bone does not drag its children along. Direct child bones are pinned to their
/// world transforms captured at drag start and re-expressed in the moving parent local frame; on drop the rotations of
/// the moved bone and its parent are recomputed from the rest pose. Ported from IndependentBoneMovement.ts.
/// </summary>
public sealed class IndependentBoneMovement
{
    private readonly Dictionary<Node, Vector3> _childrenInitialWorldPositions = new();
    private readonly Dictionary<Node, Quaternion> _childrenInitialWorldRotations = new();
    private readonly Dictionary<Node, Vector3> _restWorldPositions = new();
    private readonly Dictionary<Node, Quaternion> _restWorldRotations = new();

    public bool Enabled { get; set; }

    /// <summary>Captures the rest-pose world transforms of all bones. Call once when a fresh editable skeleton is created.</summary>
    public void SetRestPose(IEnumerable<Node> bones)
    {
        _restWorldPositions.Clear();
        _restWorldRotations.Clear();
        foreach (var bone in bones)
        {
            _restWorldPositions[bone] = BoneUtilities.WorldPosition(bone);
            _restWorldRotations[bone] = BoneUtilities.WorldRotation(bone);
        }
    }

    /// <summary>Snapshots the world transforms of the direct children of <paramref name="bone"/> (and of its mirror) at drag start.</summary>
    public void RecordDragStart(Node bone, Node? mirrorBone = null)
    {
        _childrenInitialWorldPositions.Clear();
        _childrenInitialWorldRotations.Clear();
        SnapshotDirectChildren(bone);
        if (mirrorBone != null)
            SnapshotDirectChildren(mirrorBone);
    }

    /// <summary>Re-pins the direct children to their snapshot. Call every frame while dragging.</summary>
    public void Apply(Node bone, Node? mirrorBone = null)
    {
        ApplyToBone(bone);
        if (mirrorBone != null)
            ApplyToBone(mirrorBone);
    }

    /// <summary>Updates the rotations of the moved bone and its parent at drag end, preserving the world transforms of the children.</summary>
    public void FinalizeDrop(Node bone, Node? mirrorBone = null)
    {
        FinalizeBoneWithParent(bone);
        if (mirrorBone != null)
            FinalizeBoneWithParent(mirrorBone);
    }

    private void FinalizeBoneWithParent(Node bone)
    {
        var snapshot = new Dictionary<Node, (Vector3 Pos, Quaternion Rot)>();
        SnapshotBoneAndChildren(bone, snapshot);

        // Step 1: the parent-to-child direction changed because the child was translated.
        var parent = bone.Parent != null && NodeSpace.IsBone(bone.Parent) ? bone.Parent : null;
        if (parent != null)
        {
            foreach (var sibling in parent.Children)
            {
                if (sibling == bone || !NodeSpace.IsBone(sibling))
                    continue;
                SnapshotBoneAndChildren(sibling, snapshot);
            }
            FinalizeBoneRotationFromRestPose(parent);
            RepinChildrenFromSnapshot(parent, snapshot);
        }

        // Step 2: the bone-to-child direction changed because children were pinned in place.
        FinalizeBoneRotationFromRestPose(bone);
        RepinChildrenFromSnapshot(bone, snapshot);
    }

    private static void SnapshotBoneAndChildren(Node bone, Dictionary<Node, (Vector3 Pos, Quaternion Rot)> output)
    {
        output[bone] = (BoneUtilities.WorldPosition(bone), BoneUtilities.WorldRotation(bone));
        foreach (var child in bone.Children)
        {
            if (!NodeSpace.IsBone(child))
                continue;
            output[child] = (BoneUtilities.WorldPosition(child), BoneUtilities.WorldRotation(child));
        }
    }

    private static void RepinChildrenFromSnapshot(Node bone, Dictionary<Node, (Vector3 Pos, Quaternion Rot)> snapshot)
    {
        var invBoneWorldRot = QuaternionUtils.SafeInverse(BoneUtilities.WorldRotation(bone));
        foreach (var child in bone.Children)
        {
            if (!NodeSpace.IsBone(child) || !snapshot.TryGetValue(child, out var snap))
                continue;
            NodeSpace.SetLocalPosition(child, NodeSpace.WorldToLocal(bone, snap.Pos));
            NodeSpace.SetLocalRotation(child, invBoneWorldRot * snap.Rot);
        }
    }

    private void SnapshotDirectChildren(Node bone)
    {
        foreach (var child in bone.Children)
        {
            if (!NodeSpace.IsBone(child))
                continue;
            _childrenInitialWorldPositions[child] = BoneUtilities.WorldPosition(child);
            _childrenInitialWorldRotations[child] = BoneUtilities.WorldRotation(child);
        }
    }

    private void ApplyToBone(Node bone)
    {
        var invParentWorldRot = QuaternionUtils.SafeInverse(BoneUtilities.WorldRotation(bone));
        foreach (var child in bone.Children)
        {
            if (!NodeSpace.IsBone(child) || !_childrenInitialWorldPositions.TryGetValue(child, out var initialPos))
                continue;
            NodeSpace.SetLocalPosition(child, NodeSpace.WorldToLocal(bone, initialPos));
            if (_childrenInitialWorldRotations.TryGetValue(child, out var initialRot))
                NodeSpace.SetLocalRotation(child, invParentWorldRot * initialRot);
        }
    }

    private void FinalizeBoneRotationFromRestPose(Node bone)
    {
        var restDirection = AverageChildDirection(bone, _restWorldPositions);
        var currentDirection = AverageChildDirection(bone, null);
        if (!_restWorldRotations.TryGetValue(bone, out var restWorldRotation) || restDirection == null || currentDirection == null)
            return;

        var delta = QuaternionUtils.FromSwing(restDirection.Value, currentDirection.Value);
        var targetWorldRotation = delta * restWorldRotation;
        var parentWorldRotation = bone.Parent != null ? BoneUtilities.WorldRotation(bone.Parent) : Quaternion.Identity;
        NodeSpace.SetLocalRotation(bone, QuaternionUtils.SafeInverse(parentWorldRotation) * targetWorldRotation);
    }

    /// <summary>Average unit direction from the bone to its bone children, using rest positions or (if null) current world positions.</summary>
    private static Vector3? AverageChildDirection(Node bone, Dictionary<Node, Vector3>? restPositions)
    {
        Vector3 bonePos;
        if (restPositions != null)
        {
            if (!restPositions.TryGetValue(bone, out bonePos))
                return null;
        }
        else
        {
            bonePos = BoneUtilities.WorldPosition(bone);
        }

        var sum = Vector3.Zero;
        int count = 0;
        foreach (var child in bone.Children)
        {
            if (!NodeSpace.IsBone(child))
                continue;
            Vector3 childPos;
            if (restPositions != null)
            {
                if (!restPositions.TryGetValue(child, out childPos))
                    continue;
            }
            else
            {
                childPos = BoneUtilities.WorldPosition(child);
            }
            var d = childPos - bonePos;
            if (d.LengthSquared() < 1e-8f)
                continue;
            sum += Vector3.Normalize(d);
            count++;
        }
        if (count == 0 || sum.LengthSquared() < 1e-8f)
            return null;
        return Vector3.Normalize(sum);
    }
}

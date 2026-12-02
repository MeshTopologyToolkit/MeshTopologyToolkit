using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;
using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>A joint of a <see cref="RetargetPose"/> (Joint.ts).</summary>
public sealed class RetargetJoint
{
    public string Name { get; set; } = string.Empty;
    public int Index { get; set; } = -1;

    /// <summary>Parent joint index, or -1 for top-level joints.</summary>
    public int ParentIndex { get; set; } = -1;

    public bool IsRoot { get; set; }

    /// <summary>Child joint indices.</summary>
    public List<int> Children { get; } = new List<int>();

    public RigTransform Local { get; set; } = RigTransform.Identity;
    public RigTransform World { get; set; } = RigTransform.Identity;

    public RetargetJoint Clone()
    {
        var j = new RetargetJoint { Name = Name, Index = Index, ParentIndex = ParentIndex, IsRoot = IsRoot, Local = Local, World = World };
        j.Children.AddRange(Children);
        return j;
    }
}

/// <summary>
/// A copy of a skeleton's state used as a working space for computing a new pose (Pose.ts). Caches the bind/rest pose and
/// lets the retargeter write local rotations and positions, querying world transforms as it goes.
/// </summary>
public sealed class RetargetPose
{
    private Dictionary<string, int> _nameIndex = new Dictionary<string, int>();

    public RetargetPose()
    {
    }

    public RetargetPose(SkeletonPose skeleton)
    {
        FromSkeleton(skeleton);
    }

    /// <summary>The pose this one was cloned from (used by <see cref="Reset"/>).</summary>
    public RetargetPose? SourcePose { get; private set; }

    public List<RetargetJoint> Joints { get; } = new List<RetargetJoint>();

    /// <summary>Absolute root transform.</summary>
    public RigTransform RootOffset { get; set; } = RigTransform.Identity;

    /// <summary>World transform of whatever sits above the first joint (the armature).</summary>
    public RigTransform PoseOffset { get; set; } = RigTransform.Identity;

    public RetargetJoint? GetJoint(int index) => index >= 0 && index < Joints.Count ? Joints[index] : null;

    public RetargetJoint? GetJoint(string name) => _nameIndex.TryGetValue(name, out var i) ? Joints[i] : null;

    public RetargetPose Clone()
    {
        var p = new RetargetPose { RootOffset = RootOffset, PoseOffset = PoseOffset };
        foreach (var j in Joints)
            p.Joints.Add(j.Clone());
        p.SourcePose = SourcePose ?? this;
        p._nameIndex = _nameIndex; // shared, never changes
        return p;
    }

    /// <summary>Takes a snapshot of the skeleton's current local transforms.</summary>
    public void FromSkeleton(SkeletonPose skeleton)
    {
        _nameIndex = new Dictionary<string, int>();
        Joints.Clear();
        for (int i = 0; i < skeleton.Count; ++i)
        {
            var j = new RetargetJoint { Name = skeleton.Name(i), Index = i, ParentIndex = skeleton.ParentIndex(i), Local = skeleton.Local(i) };
            _nameIndex[j.Name] = i;
            Joints.Add(j);
            if (j.ParentIndex >= 0)
                Joints[j.ParentIndex].Children.Add(i);
        }
        PoseOffset = skeleton.RootOffset;
        UpdateWorld();
    }

    /// <summary>Restores local transforms from <see cref="SourcePose"/>.</summary>
    public RetargetPose Reset()
    {
        if (SourcePose == null)
            return this;
        for (int i = 0; i < Joints.Count; ++i)
            Joints[i].Local = SourcePose.Joints[i].Local;
        return this;
    }

    /// <summary>Writes this pose's local transforms into <paramref name="skeleton"/>.</summary>
    public void ToSkeleton(SkeletonPose skeleton)
    {
        for (int i = 0; i < skeleton.Count; ++i)
            skeleton.SetLocal(i, Joints[i].Local);
        skeleton.UpdateWorld();
    }

    public RetargetPose SetRotation(int joint, Quaternion rotation)
    {
        Joints[joint].Local = Joints[joint].Local.WithRotation(rotation);
        return this;
    }

    public RetargetPose SetPosition(int joint, Vector3 position)
    {
        Joints[joint].Local = Joints[joint].Local.WithPosition(position);
        return this;
    }

    public RetargetPose SetScale(int joint, Vector3 scale)
    {
        var l = Joints[joint].Local;
        Joints[joint].Local = new RigTransform(l.Rotation, l.Position, scale);
        return this;
    }

    /// <summary>Recomputes the cached world transforms of all joints (parents must come first).</summary>
    public RetargetPose UpdateWorld()
    {
        foreach (var j in Joints)
        {
            if (j.ParentIndex != -1)
                j.World = RigTransform.Combine(Joints[j.ParentIndex].World, j.Local);
            else
                j.World = RigTransform.Combine(RigTransform.Combine(RootOffset, PoseOffset), j.Local);
        }
        return this;
    }

    /// <summary>
    /// World transform of a joint computed from the current local transforms (does not depend on <see cref="UpdateWorld"/>).
    /// An index of -1 gives the transform of the armature that holds the top-level joints.
    /// </summary>
    public RigTransform GetWorld(int jointIndex)
    {
        if (jointIndex == -1)
            return RigTransform.Combine(RootOffset, PoseOffset);

        var joint = GetJoint(jointIndex);
        if (joint == null)
            return RigTransform.Identity;

        var result = joint.Local;
        while (joint.ParentIndex != -1)
        {
            joint = Joints[joint.ParentIndex];
            result = RigTransform.Combine(joint.Local, result);
        }
        result = RigTransform.Combine(PoseOffset, result);
        result = RigTransform.Combine(RootOffset, result);
        return result;
    }
}

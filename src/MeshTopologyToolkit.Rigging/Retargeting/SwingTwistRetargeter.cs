using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>
/// Swing-twist retargeting of an animation from a source <see cref="HumanRig"/> onto a target <see cref="HumanRig"/>
/// (Retargeter.ts; the approach is adapted from sketchpunklabs, see the library README).
/// For every chain joint the source's swing and twist world directions are matched on the target, starting from a neutral
/// orientation made of the target's rest local rotation under the already-posed parent. Hips translation is scaled by
/// the ratio of rest hip heights.
/// </summary>
public sealed class SwingTwistRetargeter
{
    private readonly Animation _clip;
    private readonly int[] _topLevelJoints;
    private Quaternion _rootCorrection = Quaternion.Identity;
    private bool _hasRootCorrection;

    public SwingTwistRetargeter(HumanRig sourceRig, HumanRig targetRig, Animation clip)
    {
        SourceRig = sourceRig;
        TargetRig = targetRig;
        _clip = clip;
        Pose = targetRig.TPose.Clone();

        // Joints with no parent joint: the ones a global rig correction has to be applied to.
        _topLevelJoints = Enumerable.Range(0, targetRig.Skeleton.Count).Where(i => targetRig.Skeleton.ParentIndex(i) < 0).ToArray();
    }

    public HumanRig SourceRig { get; }
    public HumanRig TargetRig { get; }

    /// <summary>Working pose of the target; holds the result of the last <see cref="Update"/> (before root correction).</summary>
    public RetargetPose Pose { get; }

    /// <summary>
    /// Sets a corrective rotation, in degrees around X, applied to the top-level target joints in the output. Useful when the
    /// imported rig has no root bone and the pelvis rest orientation leaves the character tilted. 0 clears it.
    /// </summary>
    public void SetRootCorrectionX(float degrees)
    {
        _rootCorrection = Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180f);
        _hasRootCorrection = degrees != 0f;
    }

    /// <summary>
    /// Poses the target for the source animation at <paramref name="time"/> (seconds from the start of the animation,
    /// clamped to its length). Divergence from three.js: the time is absolute rather than a mixer delta, so there is no loop wrap.
    /// </summary>
    public void Update(float time)
    {
        SourceRig.Skeleton.Sample(_clip, _clip.StartTime + time);

        foreach (var chainName in SourceRig.ChainNames)
        {
            // Special chain that also carries root motion.
            if (chainName == "pelvis")
                ApplyScaledTranslation(chainName);

            // The spine interpolates between its first and last joints when the target spine is complete.
            if (chainName == "spine" && TargetRig.GetChain("spine").Count > 0)
                ApplyEndInterp("spine");
            else
                ApplyChain(chainName);
        }
    }

    /// <summary>Local transform of a target joint for the last <see cref="Update"/>, including the root correction.</summary>
    public RigTransform GetOutputLocal(int joint)
    {
        var local = Pose.Joints[joint].Local;
        if (_hasRootCorrection && Array.IndexOf(_topLevelJoints, joint) >= 0)
        {
            // Both rotation and position are transformed so baked root motion follows the corrected orientation.
            local = new RigTransform(_rootCorrection * local.Rotation, Vector3.Transform(local.Position, _rootCorrection), local.Scale);
        }
        return local;
    }

    /// <summary>
    /// Bakes the retargeted animation into an <see cref="Animation"/> targeting the target skeleton's nodes: a rotation curve for
    /// every target joint and a translation curve for the root-motion joint. Frame k is sampled at exactly k/fps (clamped to the
    /// source length; no 0.001 offset or loop wrap as in the original).
    /// </summary>
    public Animation Bake(float fps = 30f)
    {
        var skeleton = TargetRig.Skeleton;
        float duration = _clip.Duration;
        int frameCount = duration > 0f ? (int)MathF.Ceiling(duration * fps - 1e-4f) + 1 : 1;
        int rootMotion = RootMotionJointIndex();

        var rotations = new AnimationCurve<Quaternion>[skeleton.Count];
        for (int i = 0; i < rotations.Length; ++i)
            rotations[i] = AnimationCurve.CreateQuaternion();
        var translation = rootMotion >= 0 ? AnimationCurve.CreateVector3() : null;

        float lastTime = -1f;
        for (int frame = 0; frame < frameCount; ++frame)
        {
            float time = MathF.Min(frame / fps, duration);
            if (frame > 0 && time <= lastTime)
                break; // do not emit duplicate keys at the end of the clip
            lastTime = time;

            Update(time);
            for (int i = 0; i < skeleton.Count; ++i)
            {
                var local = GetOutputLocal(i);
                rotations[i].Add(time, local.Rotation);
                if (i == rootMotion)
                    translation!.Add(time, local.Position);
            }
        }

        var result = new Animation(_clip.Name);
        for (int i = 0; i < skeleton.Count; ++i)
        {
            var track = new AnimationTrack(skeleton.Nodes[i], skeleton.Name(i)) { Rotation = rotations[i] };
            if (i == rootMotion)
                track.Translation = translation;
            result.Tracks.Add(track);
        }

        SourceRig.Skeleton.ResetToRest();
        return result;
    }

    /// <summary>
    /// The target joint that carries root motion: the first joint of the mapped pelvis chain, falling back to names containing
    /// pelvis/hips/hip. Returns -1 if none is found.
    /// </summary>
    public int RootMotionJointIndex()
    {
        var pelvis = TargetRig.GetChain("pelvis");
        if (pelvis.Count > 0)
            return pelvis[0].Index;

        string[] candidates = { "pelvis", "hips", "hip" };
        var skeleton = TargetRig.Skeleton;
        for (int i = 0; i < skeleton.Count; ++i)
        {
            var name = skeleton.Name(i).ToLowerInvariant().Trim();
            if (candidates.Any(c => name.Contains(c)))
                return i;
        }
        return -1;
    }

    /// <summary>
    /// Retargets a chain one to one: for each shared index, matches the source joint's swing then twist world directions
    /// on the target joint.
    /// </summary>
    public void ApplyChain(string key)
    {
        var src = SourceRig.GetChain(key);
        var tar = TargetRig.GetChain(key);
        if (src.Count == 0 || tar.Count == 0)
            return; // missing or unmapped chain

        // Chains can differ in length for some rigs, so iterate only shared indices.
        for (int i = 0; i < Math.Min(src.Count, tar.Count); ++i)
        {
            var sourceRotation = SourceRig.Skeleton.World(src[i].Index).Rotation;
            var sourceSwing = Vector3.Transform(src[i].Swing, sourceRotation);
            var sourceTwist = Vector3.Transform(src[i].Twist, sourceRotation);

            // Neutral transform of the joint: the target's rest local under the current pose of its parent.
            var joint = TargetRig.TPose.Joints[tar[i].Index];
            var parent = Pose.GetWorld(joint.ParentIndex);
            var current = RigTransform.Combine(parent, joint.Local);

            // Swing
            var swingDirection = Vector3.Transform(tar[i].Swing, current.Rotation);
            var rotation = QuaternionUtils.FromSwing(swingDirection, sourceSwing) * current.Rotation;

            // Twist
            var twistDirection = Vector3.Transform(tar[i].Twist, rotation);
            rotation = QuaternionUtils.FromSwing(twistDirection, sourceTwist) * rotation;

            // To local space.
            rotation = QuaternionUtils.ToLocal(parent.Rotation, rotation);
            Pose.SetRotation(tar[i].Index, Quaternion.Normalize(rotation));
        }
    }

    /// <summary>
    /// Retargets a chain by interpolating the swing and twist vectors between the source chain's first and last joints and
    /// spreading them evenly over the target chain's joints (used for spines of differing length).
    /// </summary>
    public void ApplyEndInterp(string key)
    {
        var src = SourceRig.GetChain(key);
        var tar = TargetRig.GetChain(key);
        if (src.Count == 0 || tar.Count == 0)
            return;

        var aRotation = SourceRig.Skeleton.World(src[0].Index).Rotation;
        var aSwing = Vector3.Transform(src[0].Swing, aRotation);
        var aTwist = Vector3.Transform(src[0].Twist, aRotation);

        var last = src[src.Count - 1];
        var bRotation = SourceRig.Skeleton.World(last.Index).Rotation;
        var bSwing = Vector3.Transform(last.Swing, bRotation);
        var bTwist = Vector3.Transform(last.Twist, bRotation);

        int count = tar.Count - 1;
        for (int i = 0; i <= count; ++i)
        {
            // Evenly spaced along the chain. Divergence: a one-joint chain uses t = 0 instead of 0/0 = NaN.
            float t = count > 0 ? (float)i / count : 0f;
            var swing = Normalize(Vector3.Lerp(aSwing, bSwing, t));
            var twist = Normalize(Vector3.Lerp(aTwist, bTwist, t));

            var rotation = ApplySwingTwist(tar[i], swing, twist, TargetRig.TPose, Pose);
            Pose.SetRotation(tar[i].Index, Quaternion.Normalize(rotation));
        }
    }

    /// <summary>
    /// Offsets the chain's first joint by the source's animated displacement from its rest position, scaled by the ratio of
    /// hip heights. This is the hips/root movement that drives root motion; only applied to the pelvis chain.
    /// </summary>
    public void ApplyScaledTranslation(string key)
    {
        var src = SourceRig.GetChain(key);
        var tar = TargetRig.GetChain(key);
        if (src.Count == 0 || tar.Count == 0)
            return;

        float sourceScalar = SourceRig.Scalar;
        // Divergence: a zero source hip height (degenerate rig) falls back to no scaling instead of dividing by zero.
        float scale = sourceScalar != 0f ? TargetRig.Scalar / sourceScalar : 1f;

        var sourceRestWorld = SourceRig.TPose.Joints[src[0].Index].World.Position;
        var sourceWorld = SourceRig.Skeleton.World(src[0].Index).Position;
        var offset = (sourceWorld - sourceRestWorld) * scale;

        var parent = Pose.GetWorld(tar[0].ParentIndex);
        var neutral = RigTransform.Combine(parent, TargetRig.TPose.Joints[tar[0].Index].Local);
        var position = neutral.Position + offset;
        Pose.SetPosition(tar[0].Index, parent.ToLocalPosition(position));
    }

    /// <summary>
    /// Local rotation that makes a joint's swing and twist directions match the given target directions, starting from the
    /// neutral rotation (current world rotation of the parent times the joint's rest local rotation).
    /// </summary>
    public Quaternion ApplySwingTwist(RigItem item, Vector3 targetSwing, Vector3 targetTwist, RetargetPose tpose, RetargetPose current)
    {
        var joint = tpose.Joints[item.Index];
        var parent = current.GetWorld(joint.ParentIndex);
        var neutral = RigTransform.Combine(parent, joint.Local);

        var direction = Vector3.Transform(item.Swing, neutral.Rotation);
        var rotation = QuaternionUtils.FromSwing(direction, targetSwing) * neutral.Rotation;

        direction = Vector3.Transform(item.Twist, rotation);
        rotation = QuaternionUtils.FromSwing(direction, targetTwist) * rotation;

        return QuaternionUtils.ToLocal(parent.Rotation, rotation);
    }

    private static Vector3 Normalize(Vector3 v)
    {
        float len = v.Length();
        return len != 0f ? v / len : v;
    }
}

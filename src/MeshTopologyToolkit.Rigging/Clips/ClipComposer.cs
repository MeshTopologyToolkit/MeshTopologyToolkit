using System.Numerics;
using MeshTopologyToolkit.Rigging.Maths;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Clips;

/// <summary>Name and rest rotation of a bone.</summary>
public sealed class BoneRestRotation
{
    public BoneRestRotation(string name, Quaternion restRotation)
    {
        Name = name;
        RestRotation = restRotation;
    }

    public string Name { get; }
    public Quaternion RestRotation { get; }
}

/// <summary>The bones needed to keep the upper body upright when composing clips.</summary>
public sealed class UprightUpperBodyRig
{
    public UprightUpperBodyRig(BoneRestRotation upperBodyRoot, IReadOnlyList<BoneRestRotation> parentChain)
    {
        UpperBodyRoot = upperBodyRoot;
        ParentChain = parentChain;
    }

    public BoneRestRotation UpperBodyRoot { get; }

    /// <summary>Bones between the skeleton root (excluded) and the upper body root, top first.</summary>
    public IReadOnlyList<BoneRestRotation> ParentChain { get; }
}

/// <summary>Options for <see cref="ClipComposer.Compose"/>.</summary>
public sealed class ComposeClipOptions
{
    public ComposeClipOptions(Animation upperClip, Animation lowerClip, ISet<string> upperBodyBoneNames, float fps, string name)
    {
        UpperClip = upperClip;
        LowerClip = lowerClip;
        UpperBodyBoneNames = upperBodyBoneNames;
        Fps = fps;
        Name = name;
    }

    public Animation UpperClip { get; }
    public Animation LowerClip { get; }
    public ISet<string> UpperBodyBoneNames { get; }
    public float Fps { get; }
    public string Name { get; }

    /// <summary>If set, the upper body root's rotation is adjusted so the upper body keeps facing the way it did in the upper clip.</summary>
    public UprightUpperBodyRig? UprightUpperBody { get; set; }
}

/// <summary>
/// Builds a new animation from the upper body tracks of one animation and the lower body tracks (including root motion and
/// hip height) of another (ported from ComposerClipBuilder.ts). Animations are assumed to start at time 0.
/// </summary>
public static class ClipComposer
{
    /// <summary>Names of the bone with the given name and every bone below it; empty if the bone is not under <paramref name="skeletonRoot"/>.</summary>
    public static HashSet<string> UpperBodyBoneNames(Node skeletonRoot, string upperBodyRootBoneName)
    {
        var names = new HashSet<string>();
        var root = FindBone(skeletonRoot, upperBodyRootBoneName);
        if (root != null)
        {
            names.Add(root.Name ?? string.Empty);
            foreach (var child in root.VisitAllChildren())
                names.Add(child.Name ?? string.Empty);
        }
        return names;
    }

    /// <summary>
    /// Finds the bones needed to keep the upper body upright. The skeleton's top bone is left out of the parent chain, so turning
    /// and moving the whole character still carries the upper body along. Null if the bone is not in the skeleton.
    /// </summary>
    public static UprightUpperBodyRig? CreateUprightUpperBodyRig(Node skeletonRoot, string upperBodyRootBoneName)
    {
        var upperRoot = FindBone(skeletonRoot, upperBodyRootBoneName);
        if (upperRoot == null)
            return null;

        var skeletonBones = new HashSet<Node>(BoneUtilities.BoneListFromHierarchy(skeletonRoot));
        var parents = new List<Node>();
        var parent = upperRoot.Parent;
        while (parent != null && skeletonBones.Contains(parent))
        {
            parents.Insert(0, parent);
            parent = parent.Parent;
        }

        BoneRestRotation RestRotation(Node bone) => new BoneRestRotation(bone.Name ?? string.Empty, bone.Transform.ToTRS().Rotation);
        return new UprightUpperBodyRig(RestRotation(upperRoot), parents.Skip(1).Select(RestRotation).ToList());
    }

    private static Node? FindBone(Node root, string name)
    {
        if (root.Name == name)
            return root;
        return root.VisitAllChildren().FirstOrDefault(n => n.Name == name);
    }

    /// <summary>
    /// The longer of the two animations sets the length; the shorter one is stretched to it (its key times are scaled up) so both
    /// halves start and end together and the result loops cleanly. Both are sampled at the same frame times, so tracks with
    /// different key times line up.
    /// </summary>
    public static Animation Compose(ComposeClipOptions options)
    {
        var upper = options.UpperClip;
        var lower = options.LowerClip;

        // A single pose (zero length) animation holds its pose for the whole length of the other one.
        float duration = Math.Max(upper.EndTime, lower.EndTime);
        var frameTimes = FrameTimes(duration, options.Fps);

        var result = new Animation(options.Name);
        foreach (var track in lower.Tracks.Where(t => !options.UpperBodyBoneNames.Contains(t.NodeName ?? string.Empty)))
            result.Tracks.Add(Resample(track, frameTimes, lower.EndTime, duration));
        foreach (var track in upper.Tracks.Where(t => options.UpperBodyBoneNames.Contains(t.NodeName ?? string.Empty)))
            result.Tracks.Add(Resample(track, frameTimes, upper.EndTime, duration));

        if (options.UprightUpperBody != null)
        {
            var rig = options.UprightUpperBody;
            var rotation = AnimationCurve.CreateQuaternion();
            var values = UprightRotations(upper, lower, rig, frameTimes, duration);
            for (int i = 0; i < frameTimes.Length; ++i)
                rotation.Add(frameTimes[i], values[i]);

            var existing = result.Tracks.FirstOrDefault(t => t.NodeName == rig.UpperBodyRoot.Name);
            if (existing != null)
                existing.Rotation = rotation;
            else
                result.Tracks.Add(new AnimationTrack(null, rig.UpperBodyRoot.Name) { Rotation = rotation });
        }

        return result;
    }

    /// <summary>
    /// Rotations for the upper body root that cancel the difference between the two animations' hips:
    /// <c>inverse(lowerChain) * upperChain * upperRoot</c>, so the upper body faces the same way relative to the character as in the upper animation.
    /// </summary>
    private static Quaternion[] UprightRotations(Animation upper, Animation lower, UprightUpperBodyRig rig, float[] frameTimes, float duration)
    {
        var upperRoot = SampleRotations(upper, rig.UpperBodyRoot, frameTimes, duration);
        var upperChain = rig.ParentChain.Select(b => SampleRotations(upper, b, frameTimes, duration)).ToList();
        var lowerChain = rig.ParentChain.Select(b => SampleRotations(lower, b, frameTimes, duration)).ToList();

        var values = new Quaternion[frameTimes.Length];
        var previous = Quaternion.Identity;
        for (int frame = 0; frame < frameTimes.Length; ++frame)
        {
            var lowerChainRotation = Quaternion.Identity;
            var upperChainRotation = Quaternion.Identity;
            for (int i = 0; i < rig.ParentChain.Count; ++i)
            {
                lowerChainRotation *= lowerChain[i][frame];
                upperChainRotation *= upperChain[i][frame];
            }

            var result = Quaternion.Normalize(QuaternionUtils.SafeInverse(lowerChainRotation) * upperChainRotation * upperRoot[frame]);

            // q and -q are the same rotation; keep neighbouring frames on the same side so interpolation does not spin the long way round.
            if (frame > 0 && Quaternion.Dot(result, previous) < 0f)
                result = Quaternion.Negate(result);
            previous = result;
            values[frame] = result;
        }
        return values;
    }

    // Rotation of a bone at every frame time, or its rest rotation if the animation does not animate it.
    private static Quaternion[] SampleRotations(Animation animation, BoneRestRotation bone, float[] frameTimes, float duration)
    {
        var track = animation.Tracks.FirstOrDefault(t => t.NodeName == bone.Name && t.Rotation != null && t.Rotation.Keys.Count > 0);
        var values = new Quaternion[frameTimes.Length];
        float scale = TimeScale(animation.EndTime, duration);
        for (int i = 0; i < values.Length; ++i)
            values[i] = track != null ? track.Rotation!.Evaluate(frameTimes[i] * scale) : bone.RestRotation;
        return values;
    }

    /// <summary>Times for every frame from 0 to the duration. The last frame lands exactly on the duration.</summary>
    public static float[] FrameTimes(float duration, float fps)
    {
        // Math.Floor(x + 0.5) matches JavaScript's Math.round (C# rounds half to even).
        int lastFrame = Math.Max(0, (int)Math.Floor(duration * fps + 0.5));
        var times = new float[lastFrame + 1];
        for (int frame = 0; frame <= lastFrame; ++frame)
            times[frame] = Math.Min(frame / fps, duration);
        return times;
    }

    // Maps a time in the combined animation to the same point in the source. A zero length source always samples its first frame.
    private static float TimeScale(float sourceDuration, float duration) => duration > 0f ? sourceDuration / duration : 0f;

    private static AnimationTrack Resample(AnimationTrack track, float[] frameTimes, float sourceDuration, float duration)
    {
        float scale = TimeScale(sourceDuration, duration);
        return new AnimationTrack(track.Target, track.TargetName)
        {
            Translation = Resample(track.Translation, AnimationCurve.CreateVector3, frameTimes, scale),
            Rotation = Resample(track.Rotation, AnimationCurve.CreateQuaternion, frameTimes, scale),
            Scale = Resample(track.Scale, AnimationCurve.CreateVector3, frameTimes, scale),
        };
    }

    private static AnimationCurve<T>? Resample<T>(AnimationCurve<T>? curve, Func<AnimationInterpolation, AnimationCurve<T>> create, float[] frameTimes, float scale)
        where T : struct
    {
        if (curve == null || curve.Keys.Count == 0)
            return null;

        // The samples replace cubic tangents, so cubic curves become linear; step stays step.
        var interpolation = curve.Interpolation == AnimationInterpolation.CubicSpline ? AnimationInterpolation.Linear : curve.Interpolation;
        var result = create(interpolation);
        foreach (var time in frameTimes)
            result.Add(time, curve.Evaluate(time * scale));
        return result;
    }
}

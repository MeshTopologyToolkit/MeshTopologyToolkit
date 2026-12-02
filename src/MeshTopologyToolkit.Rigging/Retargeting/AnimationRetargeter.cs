using MeshTopologyToolkit.Rigging.BoneMapping;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Retargeting;

public enum RetargetMode
{
    /// <summary>Rename-retarget identical rigs; otherwise swing-twist if the humanoid chains are all mapped, else rename.</summary>
    Auto,
    /// <summary>Humanoid swing-twist retargeting (requires pelvis, both arms and both legs to be mapped).</summary>
    SwingTwist,
    /// <summary>Copy tracks across by bone mapping, without rest-pose compensation.</summary>
    TrackRename,
}

public sealed class RetargetOptions
{
    public RetargetMode Mode { get; set; } = RetargetMode.Auto;

    /// <summary>Bone mapping, target bone name -> source bone name. If null it is detected with <see cref="BoneAutoMapper"/>.</summary>
    public OrderedMap<string, string>? Mapping { get; set; }

    /// <summary>Name for the retargeted animation (defaults to the source name).</summary>
    public string? ClipName { get; set; }

    /// <summary>Sampling rate for swing-twist baking.</summary>
    public float Fps { get; set; } = 30f;

    /// <summary>Extra rotation about X (degrees) applied to the top-level bones, to correct up-axis differences.</summary>
    public float RootCorrectionXDegrees { get; set; }
}

/// <summary>Thrown when a skeleton lacks the mapped bone chains a humanoid retarget needs.</summary>
public sealed class IncompatibleSkeletonException : Exception
{
    public IncompatibleSkeletonException(string message) : base(message) { }
}

/// <summary>
/// High-level animation retargeting between two skeletons (ported from AnimationRetargetService.ts and ImportedAnimationRetargeter.ts).
/// The rigs are read in their current local pose, which is assumed to be the rest (T-)pose. Nodes are never modified.
/// </summary>
public static class AnimationRetargeter
{
    private static readonly string[] RequiredChains = { "pelvis", "armL", "armR", "legL", "legR" };

    /// <summary>
    /// Retargets a Mesh2Motion-rig animation onto another skeleton (the "retarget page" direction):
    /// <paramref name="sourceRoot"/> is the Mesh2Motion human rig that <paramref name="clip"/> animates.
    /// </summary>
    public static Animation RetargetFromMesh2Motion(Node sourceRoot, Animation clip, Node targetRoot, RetargetOptions? options = null)
        => Run(sourceRoot, clip, targetRoot, options ?? new RetargetOptions(), sourceIsMesh2Motion: true);

    /// <summary>
    /// Retargets an animation from another skeleton (Mixamo, Rigify, custom) onto a Mesh2Motion human rig
    /// (the "import animations" direction). Throws <see cref="IncompatibleSkeletonException"/> if the humanoid chains are not all mapped.
    /// </summary>
    public static Animation RetargetToMesh2Motion(Node sourceRoot, Animation clip, Node targetRoot, RetargetOptions? options = null)
    {
        options ??= new RetargetOptions();
        if (options.Mode == RetargetMode.Auto)
            options = Clone(options, RetargetMode.SwingTwist);
        return Run(sourceRoot, clip, targetRoot, options, sourceIsMesh2Motion: false);
    }

    private static Animation Run(Node sourceRoot, Animation clip, Node targetRoot, RetargetOptions options, bool sourceIsMesh2Motion)
    {
        var mapping = options.Mapping ?? BoneAutoMapper.MapBones(sourceRoot, targetRoot);
        var mode = options.Mode;

        if (mode == RetargetMode.Auto)
        {
            if (TrackRenameRetargeter.AreBoneNamesIdentical(sourceRoot, targetRoot))
                mode = RetargetMode.TrackRename;
            else
                mode = HasRequiredChains(mapping, sourceIsMesh2Motion) ? RetargetMode.SwingTwist : RetargetMode.TrackRename;
        }

        Animation result;
        if (mode == RetargetMode.TrackRename)
        {
            result = TrackRenameRetargeter.Retarget(clip, mapping, targetRoot);
            if (options.ClipName != null)
                result.Name = options.ClipName;
            return result;
        }

        // Swing-twist. HumanChainConfig wants pairs of (other rig bone -> Mesh2Motion bone).
        var pairs = sourceIsMesh2Motion
            ? mapping.ToList()                                                        // other = target, Mesh2Motion = source
            : mapping.Select(kv => new KeyValuePair<string, string>(kv.Value, kv.Key)).ToList(); // other = source, Mesh2Motion = target
        var (m2mConfig, otherConfig) = HumanChainConfig.BuildMappedChainConfigs(pairs);
        ValidateRequiredChains(otherConfig);

        var sourceRig = new HumanRig(new SkeletonPose(sourceRoot)).FromConfig(sourceIsMesh2Motion ? m2mConfig : otherConfig);
        var targetRig = new HumanRig(new SkeletonPose(targetRoot)).FromConfig(sourceIsMesh2Motion ? otherConfig : m2mConfig);

        return HumanClipRetargeter.Retarget(clip, sourceRig, targetRig, new HumanClipRetargetOptions
        {
            ClipName = options.ClipName,
            Fps = options.Fps,
            RootCorrectionXDegrees = options.RootCorrectionXDegrees,
        });
    }

    private static bool HasRequiredChains(OrderedMap<string, string> mapping, bool sourceIsMesh2Motion)
    {
        var pairs = sourceIsMesh2Motion
            ? mapping.ToList()
            : mapping.Select(kv => new KeyValuePair<string, string>(kv.Value, kv.Key)).ToList();
        var (_, other) = HumanChainConfig.BuildMappedChainConfigs(pairs);
        return RequiredChains.All(c => other.TryGetValue(c, out var names) && names.Length > 0 && names.All(n => n.Length > 0));
    }

    private static void ValidateRequiredChains(Dictionary<string, string[]> otherConfig)
    {
        var missing = RequiredChains
            .Where(c => !otherConfig.TryGetValue(c, out var names) || names.Length == 0 || names.Any(n => n.Length == 0))
            .ToList();
        if (missing.Count > 0)
            throw new IncompatibleSkeletonException("Humanoid retargeting needs these bone chains fully mapped: " + string.Join(", ", missing));
    }

    private static RetargetOptions Clone(RetargetOptions o, RetargetMode mode) => new RetargetOptions
    {
        Mode = mode,
        Mapping = o.Mapping,
        ClipName = o.ClipName,
        Fps = o.Fps,
        RootCorrectionXDegrees = o.RootCorrectionXDegrees,
    };
}

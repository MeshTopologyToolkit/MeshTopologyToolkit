namespace MeshTopologyToolkit.Rigging.Templates;

/// <summary>Per-rig settings that the skinning and retargeting algorithms depend on.</summary>
public sealed class RigConfig
{
    private static readonly RigConfig[] _all =
    {
        new RigConfig(SkeletonType.Human, "human", "pelvis"),
        new RigConfig(SkeletonType.Fox, "fox", "hips"),
        new RigConfig(SkeletonType.Bird, "bird", "hips"),
        new RigConfig(SkeletonType.Dragon, "dragon", "hips"),
        new RigConfig(SkeletonType.Kaiju, "kaiju", "hips"),
        new RigConfig(SkeletonType.Spider, "spider", "hips"),
        // The snake has no hips, so position is tracked from the head.
        new RigConfig(SkeletonType.Snake, "snake", "head"),
        new RigConfig(SkeletonType.Fish, "shark", "pelvis"),
        new RigConfig(SkeletonType.Horse, "horse", "hips"),
    };

    private RigConfig(SkeletonType type, string templateName, string positionTrackingBoneName)
    {
        SkeletonType = type;
        TemplateName = templateName;
        PositionTrackingBoneName = positionTrackingBoneName;
    }

    public SkeletonType SkeletonType { get; }

    /// <summary>Folder name of the embedded template (e.g. "shark" for <see cref="Templates.SkeletonType.Fish"/>).</summary>
    public string TemplateName { get; }

    /// <summary>The bone whose position track carries root motion (and whose height anchors the skinning ground ray).</summary>
    public string PositionTrackingBoneName { get; }

    public static IReadOnlyList<RigConfig> All => _all;

    public static RigConfig For(SkeletonType type) => _all.First(_ => _.SkeletonType == type);
}

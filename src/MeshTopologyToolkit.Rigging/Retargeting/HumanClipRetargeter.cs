namespace MeshTopologyToolkit.Rigging.Retargeting;

/// <summary>Options for <see cref="HumanClipRetargeter.Retarget"/>.</summary>
public sealed class HumanClipRetargetOptions
{
    /// <summary>Name of the baked animation. Defaults to the source animation's name.</summary>
    public string? ClipName { get; set; }

    /// <summary>Corrective X-axis rotation (degrees) applied to the whole target rig. See <see cref="SwingTwistRetargeter.SetRootCorrectionX"/>.</summary>
    public float RootCorrectionXDegrees { get; set; }

    /// <summary>Sample rate of the baked animation. 30 is usually sufficient.</summary>
    public float Fps { get; set; } = 30f;
}

/// <summary>
/// Bakes a swing-twist retarget of one animation from a source rig onto a target rig (HumanClipRetargeter.ts).
/// It does not know which side is Mesh2Motion: both directions (other rig driven by Mesh2Motion clips, or the Mesh2Motion rig
/// driven by clips from other rigs) just build their own rigs and pass them in.
/// </summary>
public static class HumanClipRetargeter
{
    /// <param name="sourceClip">Animation authored on the source rig, with tracks that bind to its nodes (by target or name).</param>
    /// <param name="sourceRig">Rig the clip's tracks bind to; must have been built at rest.</param>
    /// <param name="targetRig">Rig to bake onto. Only its <see cref="HumanRig.Skeleton"/> pose is used; no nodes are modified.</param>
    /// <returns>A new animation whose tracks target the target rig's nodes.</returns>
    public static Animation Retarget(Animation sourceClip, HumanRig sourceRig, HumanRig targetRig, HumanClipRetargetOptions? options = null)
    {
        options ??= new HumanClipRetargetOptions();
        var retargeter = new SwingTwistRetargeter(sourceRig, targetRig, sourceClip);
        retargeter.SetRootCorrectionX(options.RootCorrectionXDegrees);

        var result = retargeter.Bake(options.Fps);
        result.Name = options.ClipName ?? sourceClip.Name;
        return result;
    }
}

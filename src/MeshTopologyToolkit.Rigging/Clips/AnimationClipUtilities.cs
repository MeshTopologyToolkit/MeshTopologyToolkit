using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Clips;

/// <summary>
/// Edits for animations of Mesh2Motion rigs (ported from AnimationUtility.ts). The core <see cref="Animation"/> keeps one
/// track per node with translation/rotation/scale curves, whereas three.js has one track per property, so "the quaternion
/// track of bone X" becomes <c>track.Rotation</c> of the track whose node is X. Methods edit the animation in place unless noted.
/// </summary>
public static class AnimationClipUtilities
{
    /// <summary>
    /// Multiplies every translation key by <paramref name="scale"/>. When the skeleton was scaled after load, position keys
    /// (authored for the original skeleton size) have to follow.
    /// </summary>
    public static void ScalePositionKeyframes(Animation animation, float scale)
    {
        foreach (var track in animation.Tracks)
        {
            if (track.Translation != null)
                track.Translation = track.Translation.Map(v => v * scale);
        }
    }

    /// <summary>
    /// Scales the translation keys of the rig's position tracking bone (for example pelvis/hips). The authored keys assume
    /// the base model height, so taller model variations need their hips raised to keep the feet from sinking below the ground.
    /// </summary>
    public static void ScalePositionTrackingBone(Animation animation, string? positionTrackingBoneName, float scale)
    {
        if (positionTrackingBoneName == null || scale == 1.0f)
            return;

        foreach (var track in animation.Tracks)
        {
            if (track.Translation != null && NodeNameEndsWith(track, positionTrackingBoneName))
                track.Translation = track.Translation.Map(v => v * scale);
        }
    }

    /// <summary>Deep copy of an animation (curves are copied; track targets are shared).</summary>
    public static Animation Clone(Animation animation)
    {
        var result = new Animation(animation.Name);
        foreach (var track in animation.Tracks)
        {
            result.Tracks.Add(new AnimationTrack(track.Target, track.TargetName)
            {
                Translation = track.Translation?.Map(v => v),
                Rotation = track.Rotation?.Map(q => q),
                Scale = track.Scale?.Map(v => v),
            });
        }
        return result;
    }

    /// <summary>Copy of the animation, mirrored left/right, named "<c>name</c>_mirror".</summary>
    public static Animation CreateMirrored(Animation animation)
    {
        var mirrored = Clone(animation);
        mirrored.Name = $"{mirrored.Name}_mirror";
        ApplyMirroring(mirrored);
        return mirrored;
    }

    /// <summary>
    /// Keeps only rotation curves, plus the translation of the position tracking bone (and of "root" for root motion
    /// animations, whose name ends in "rm"). Scale curves are always removed, and tracks left with no curves are dropped.
    /// </summary>
    public static void CleanTrackData(Animation animation, string? positionTrackingBoneName)
    {
        bool preserveRootPosition = (animation.Name ?? string.Empty).ToLowerInvariant().EndsWith("rm", StringComparison.Ordinal);

        foreach (var track in animation.Tracks.ToList())
        {
            track.Scale = null;
            bool keepTranslation = (positionTrackingBoneName != null && NodeNameEndsWith(track, positionTrackingBoneName))
                || (preserveRootPosition && NodeNameEndsWith(track, "root"));
            if (!keepTranslation)
                track.Translation = null;

            if (track.Rotation == null && track.Translation == null)
                animation.Tracks.Remove(track);
        }
    }

    /// <summary>
    /// Rotates the upper arms (<c>upperarm_l</c> / <c>upperarm_r</c>) outwards or inwards by post-multiplying their rotations with
    /// an axis-angle rotation around Z. The angle is <c>percentage / 100</c> in <b>radians</b> (as in the original).
    /// </summary>
    public static void ApplyArmExtensionWarp(Animation animation, float percentage)
    {
        foreach (var track in animation.Tracks)
        {
            var name = track.NodeName;
            if (track.Rotation == null || name == null)
                continue;

            // Matches the original: upperarm_l turns around -Z and upperarm_r around +Z.
            Vector3 axis;
            if (name.Contains("upperarm_l", StringComparison.Ordinal))
                axis = new Vector3(0, 0, -1);
            else if (name.Contains("upperarm_r", StringComparison.Ordinal))
                axis = new Vector3(0, 0, 1);
            else
                continue;

            var warp = Quaternion.CreateFromAxisAngle(axis, percentage / 100f);
            track.Rotation = track.Rotation.Map(q => q * warp);
        }
    }

    /// <summary>
    /// Mirrors an animation: swaps the rotation of every <c>*_l</c>/<c>*_r</c> bone pair (mirrored by negating X and W), mirrors
    /// center bones (spine, hips, pelvis, neck, head, torso, chest) by negating Y and Z, and negates the X of the hips/pelvis position.
    /// </summary>
    public static void ApplyMirroring(Animation animation)
    {
        // Pairs are found first and then swapped, so no pair is swapped twice.
        var swaps = new List<(AnimationTrack Left, AnimationTrack Right)>();
        foreach (var track in animation.Tracks)
        {
            var name = track.NodeName;
            if (name == null || !name.EndsWith("_l", StringComparison.OrdinalIgnoreCase))
                continue;
            var rightName = name.Substring(0, name.Length - 2) + "_r";
            var right = animation.Tracks.FirstOrDefault(t => string.Equals(t.NodeName, rightName, StringComparison.OrdinalIgnoreCase));
            if (right != null && track.Rotation != null && right.Rotation != null)
                swaps.Add((track, right));
        }

        foreach (var (left, right) in swaps)
        {
            var leftRotation = left.Rotation!;
            var rightRotation = right.Rotation!;
            left.Rotation = MirrorLeftRight(rightRotation);
            right.Rotation = MirrorLeftRight(leftRotation);
        }

        string[] centerBones = { "spine", "hips", "pelvis", "neck", "head", "torso", "chest" };
        foreach (var track in animation.Tracks)
        {
            var name = (track.NodeName ?? string.Empty).ToLowerInvariant();
            if (track.Rotation != null && centerBones.Any(b => name.Contains(b)))
                track.Rotation = track.Rotation.Map(q => new Quaternion(q.X, -q.Y, -q.Z, q.W));

            if (track.Translation != null && (name.Contains("hips") || name.Contains("pelvis")))
                track.Translation = track.Translation.Map(v => new Vector3(-v.X, v.Y, v.Z));
        }
    }

    private static AnimationCurve<Quaternion> MirrorLeftRight(AnimationCurve<Quaternion> curve)
        => curve.Map(q => new Quaternion(-q.X, q.Y, q.Z, -q.W));

    private static bool NodeNameEndsWith(AnimationTrack track, string boneName)
        => track.NodeName != null && track.NodeName.EndsWith(boneName, StringComparison.OrdinalIgnoreCase);
}

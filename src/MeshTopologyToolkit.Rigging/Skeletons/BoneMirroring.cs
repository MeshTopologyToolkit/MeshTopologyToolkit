using System.Numerics;
using System.Text.RegularExpressions;
using MeshTopologyToolkit.Rigging.Maths;

namespace MeshTopologyToolkit.Rigging.Skeletons;

public enum MirrorTransformType
{
    Translate,
    Rotate,
}

/// <summary>Left/right bone mirroring for skeleton editing (ported from StepEditSkeleton.ts).</summary>
public static class BoneMirroring
{
    private static readonly Regex RightSide = new Regex(@"(^right_|^r_|_right$|_r$|\.right$|\.r$|-right$|-r$)", RegexOptions.CultureInvariant);

    /// <summary>True if the bone name marks it as a right-side bone (right_x, r_x, x_right, x_r, x.r, x-r ...).</summary>
    public static bool IsRightSideBone(Node bone) => RightSide.IsMatch((bone.Name ?? string.Empty).ToLowerInvariant());

    /// <summary>
    /// Finds the mirrored counterpart of <paramref name="bone"/> among <paramref name="bones"/>: the other bone with the same
    /// side-stripped base name. Returns null for centre-line bones (spine, neck, head, ...).
    /// </summary>
    public static Node? FindMirrorBone(Node bone, IEnumerable<Node> bones)
    {
        var baseName = BoneUtilities.BoneBaseName(bone.Name ?? string.Empty);
        return bones.FirstOrDefault(c => BoneUtilities.BoneBaseName(c.Name ?? string.Empty) == baseName && c.Name != bone.Name);
    }

    /// <summary>
    /// Copies the selected bone's local transform onto its mirror: translate sets position to (-x, y, z);
    /// rotate sets the XYZ Euler rotation to (x, -y, -z).
    /// </summary>
    public static void ApplyMirror(Node selected, IEnumerable<Node> bones, MirrorTransformType type)
    {
        var mirror = FindMirrorBone(selected, bones);
        if (mirror == null)
            return;

        var t = selected.Transform.ToTRS();
        if (type == MirrorTransformType.Translate)
        {
            NodeSpace.SetLocalPosition(mirror, new Vector3(-t.Translation.X, t.Translation.Y, t.Translation.Z));
        }
        else
        {
            var e = EulerXyz.FromQuaternion(t.Rotation);
            NodeSpace.SetLocalRotation(mirror, EulerXyz.ToQuaternion(new Vector3(e.X, -e.Y, -e.Z)));
        }
    }
}

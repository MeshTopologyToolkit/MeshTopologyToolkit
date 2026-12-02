using System.Numerics;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>
/// Helpers for working with bone hierarchies made of core <see cref="Node"/>s (ported from Mesh2Motion's Utilities.ts).
/// Any node without a mesh is treated as a bone; callers pass the root bone (e.g. "root", not the "Armature" parent).
/// </summary>
public static class BoneUtilities
{
    private static readonly Regex SideSuffix = new Regex("(_r|_l|_right|_left)$", RegexOptions.CultureInvariant);
    private static readonly Regex SidePrefix = new Regex("^(r_|l_|right_|left_)", RegexOptions.CultureInvariant);

    /// <summary>World-space position of a node.</summary>
    public static Vector3 WorldPosition(Node node) => node.GetWorldSpaceTransform().ToTRS().Translation;

    /// <summary>World-space rotation of a node.</summary>
    public static Quaternion WorldRotation(Node node) => node.GetWorldSpaceTransform().ToTRS().Rotation;

    /// <summary>Unit direction from <paramref name="from"/> to <paramref name="to"/> (zero if the points coincide).</summary>
    public static Vector3 DirectionBetween(Vector3 from, Vector3 to)
    {
        var d = to - from;
        float len = d.Length();
        return len > 0f ? d / len : Vector3.Zero;
    }

    /// <summary>True for a childless bone whose name contains "leaf" or "tip" (an end marker that only orients its parent).</summary>
    public static bool IsLeafBone(Node bone)
    {
        if (bone.Children.Count > 0)
            return false;
        var name = (bone.Name ?? string.Empty).ToLowerInvariant();
        return name.Contains("leaf") || name.Contains("tip");
    }

    /// <summary>
    /// The child that marks where this bone ends. A leaf/tip child wins over branching children
    /// (e.g. mouth_upper -> [mouth_lower, mouth_upper_tip]); otherwise the first child.
    /// </summary>
    public static Node? PrimaryChildBone(Node bone)
    {
        Node? first = null;
        foreach (var child in bone.Children)
        {
            if (child.Mesh != null)
                continue;
            if (IsLeafBone(child))
                return child;
            first ??= child;
        }
        return first;
    }

    /// <summary>Point halfway between a bone and its primary child; the bone's own position if it has no child.</summary>
    public static Vector3 MidpointToChild(Node bone)
    {
        var position = WorldPosition(bone);
        var child = PrimaryChildBone(bone);
        return child == null ? position : Vector3.Lerp(position, WorldPosition(child), 0.5f);
    }

    /// <summary>Depth-first, parents-first list of <paramref name="root"/> and its bone descendants. The order defines skin joint indices.</summary>
    public static List<Node> BoneListFromHierarchy(Node root)
    {
        var list = new List<Node>();
        void Visit(Node n)
        {
            if (n.Mesh != null)
                return;
            list.Add(n);
            foreach (var c in n.Children)
                Visit(c);
        }
        Visit(root);
        return list;
    }

    /// <summary>Lower-cased bone name without side prefix/suffix: "Upperarm_L" and "upperarm_r" both give "upperarm".</summary>
    public static string BoneBaseName(string boneName)
    {
        var name = SideSuffix.Replace(boneName.ToLowerInvariant(), string.Empty);
        return SidePrefix.Replace(name, string.Empty);
    }

    /// <summary>Multiplies the translation of every bone under <paramref name="armature"/> by <paramref name="scalar"/>.</summary>
    public static void ScaleArmature(Node armature, float scalar)
    {
        foreach (var node in armature.VisitAllChildren().Prepend(armature))
        {
            if (node.Mesh != null)
                continue;
            var t = node.Transform.ToTRS();
            node.Transform = new TRSTransform(t.Translation * scalar, t.Rotation, t.Scale);
        }
    }
}

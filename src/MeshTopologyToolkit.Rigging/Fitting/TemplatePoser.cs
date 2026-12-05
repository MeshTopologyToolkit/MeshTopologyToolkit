using System.Numerics;
using MeshTopologyToolkit.Rigging.Skeletons;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>
/// Moves the bones of a template skeleton to given joint positions. The joints that are given (<c>targets</c>, by bone name) are put exactly there,
/// a bone that has a given next joint in its chain is turned to point at it by the shortest rotation from where it pointed in the template (its roll is kept),
/// and the bones without a target (fingers, end markers) follow their parent: they keep their place in the parent's frame, scaled for a hand.
/// The result is a bind pose: write it to the bone transforms and the inverse bind matrices of the skin follow.
/// </summary>
internal static class TemplatePoser
{
    /// <summary>For a bone with a given position: the bone that ends it (the joint it points at).</summary>
    private static readonly Dictionary<string, string> NextJoint = new Dictionary<string, string>
    {
        ["pelvis"] = "spine_01",
        ["spine_01"] = "spine_02",
        ["spine_02"] = "spine_03",
        ["spine_03"] = "neck_01",
        ["neck_01"] = "head",
        ["head"] = "head_leaf",
        ["clavicle_l"] = "upperarm_l",
        ["upperarm_l"] = "lowerarm_l",
        ["lowerarm_l"] = "hand_l",
        ["clavicle_r"] = "upperarm_r",
        ["upperarm_r"] = "lowerarm_r",
        ["lowerarm_r"] = "hand_r",
        ["thigh_l"] = "calf_l",
        ["calf_l"] = "foot_l",
        ["foot_l"] = "ball_l",
        ["ball_l"] = "ball_leaf_l",
        ["thigh_r"] = "calf_r",
        ["calf_r"] = "foot_r",
        ["foot_r"] = "ball_r",
        ["ball_r"] = "ball_leaf_r",
    };

    /// <summary>The rotation matrix (row-vector convention) that turns the direction <paramref name="from"/> into <paramref name="to"/> by the shortest way.</summary>
    public static Matrix4x4 Arc(Vector3 from, Vector3 to)
    {
        float lf = from.Length(), lt = to.Length();
        if (lf < 1e-9f || lt < 1e-9f)
            return Matrix4x4.Identity;
        from /= lf;
        to /= lt;
        float dot = Vector3.Dot(from, to);
        Quaternion q;
        if (dot < -0.999999f)
        {
            // Opposite: a half turn about any axis perpendicular to the direction.
            var axis = Vector3.Cross(from, Math.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            q = Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        else
        {
            var c = Vector3.Cross(from, to);
            q = Quaternion.Normalize(new Quaternion(c.X, c.Y, c.Z, 1f + dot));
        }
        return Matrix4x4.CreateFromQuaternion(q);
    }

    /// <summary>The rotation matrix about <paramref name="axis"/> by <paramref name="angle"/> radians (right-handed, like <see cref="Arc"/>).</summary>
    public static Matrix4x4 Twist(Vector3 axis, float angle)
        => Matrix4x4.CreateFromQuaternion(Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), angle));

    /// <summary>The bones of the template that carry the finger and hand geometry: the hand bone's descendants.</summary>
    public static bool IsHandBone(Node bone, out string handName)
    {
        for (var n = bone; n != null; n = n.Parent)
        {
            if (n.Name == "hand_l" || n.Name == "hand_r")
            {
                handName = n.Name;
                return true;
            }
        }
        handName = string.Empty;
        return false;
    }

    /// <summary>
    /// Poses the skeleton under <paramref name="root"/> (the "root" bone of a template, as loaded) and writes the bone transforms.
    /// </summary>
    /// <param name="targets">Joint positions by bone name, in the space of the template (that is, of the armature's parent).</param>
    /// <param name="hands">For "hand_l" and "hand_r": the rotation of the hand relative to the template and the scale of its fingers.</param>
    public static void Pose(Node root, IReadOnlyDictionary<string, Vector3> targets, IReadOnlyDictionary<string, (Matrix4x4 Delta, float Scale)> hands)
    {
        var bones = BoneUtilities.BoneListFromHierarchy(root);
        var armatureWorld = root.Parent != null ? root.Parent.GetWorldSpaceTransform().ToMatrix() : Matrix4x4.Identity;

        var templatePosition = new Dictionary<Node, Vector3>();
        var templateRotation = new Dictionary<Node, Matrix4x4>();
        foreach (var bone in bones)
        {
            var restWorld = bone.GetWorldSpaceTransform().ToMatrix();
            if (!Matrix4x4.Decompose(restWorld, out _, out var rotation, out var translation))
                throw new InvalidOperationException($"The template bone '{bone.Name}' has a world transform that cannot be decomposed");
            templatePosition[bone] = translation;
            templateRotation[bone] = Matrix4x4.CreateFromQuaternion(rotation);
        }

        var byName = new Dictionary<string, Node>();
        foreach (var bone in bones)
        {
            if (bone.Name != null)
                byName[bone.Name] = bone;
        }

        var position = new Dictionary<Node, Vector3>();
        var rotationOf = new Dictionary<Node, Matrix4x4>();
        var delta = new Dictionary<Node, Matrix4x4>();

        foreach (var bone in bones)
        {
            var name = bone.Name ?? string.Empty;
            var parent = bone.Parent != null && position.ContainsKey(bone.Parent) ? bone.Parent : null;
            Matrix4x4 parentDelta = Matrix4x4.Identity;
            if (parent != null)
                parentDelta = delta[parent];

            Matrix4x4 d;
            if (targets.TryGetValue(name, out var target))
            {
                position[bone] = target;
                if (hands.TryGetValue(name, out var hand))
                {
                    d = hand.Delta;
                }
                else if (NextJoint.TryGetValue(name, out var nextName) && byName.TryGetValue(nextName, out var next) && targets.TryGetValue(nextName, out var nextTarget))
                {
                    d = Arc(templatePosition[next] - templatePosition[bone], nextTarget - target);
                }
                else if (parent == null)
                {
                    d = Matrix4x4.Identity;
                }
                else
                {
                    d = parentDelta;
                }
            }
            else if (parent != null)
            {
                float scale = 1f;
                if (IsHandBone(bone, out var handName) && hands.TryGetValue(handName, out var hand))
                    scale = hand.Scale;
                position[bone] = position[parent] + Vector3.TransformNormal(templatePosition[bone] - templatePosition[parent], parentDelta) * scale;
                d = parentDelta;
            }
            else
            {
                position[bone] = templatePosition[bone];
                d = Matrix4x4.Identity;
            }

            delta[bone] = d;
            rotationOf[bone] = templateRotation[bone] * d;
        }

        // Back to local transforms, parents first.
        var world = new Dictionary<Node, Matrix4x4>();
        foreach (var bone in bones)
        {
            var w = rotationOf[bone];
            w.Translation = position[bone];
            world[bone] = w;

            Matrix4x4 parentWorld = bone.Parent != null && world.TryGetValue(bone.Parent, out var pw) ? pw : armatureWorld;
            if (!Matrix4x4.Invert(parentWorld, out var parentInverse))
                throw new InvalidOperationException($"The parent of bone '{bone.Name}' has a world transform that cannot be inverted");
            var local = w * parentInverse;
            if (!Matrix4x4.Decompose(local, out _, out var localRotation, out var localTranslation))
                throw new InvalidOperationException($"The pose of bone '{bone.Name}' cannot be decomposed");
            bone.Transform = new TRSTransform(localTranslation, Quaternion.Normalize(localRotation), Vector3.One);
        }
    }
}

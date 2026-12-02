using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Playback;

using Animation = MeshTopologyToolkit.Animation;

/// <summary>
/// Cached world matrices of a node hierarchy (row-vector convention, <c>world = local * parentWorld</c>) and the skin matrices
/// derived from them. Call <see cref="Update"/> after the node transforms changed.
/// </summary>
public sealed class ScenePose
{
    /// <summary>Number of floats <see cref="PackBoneRows"/> writes per bone (3 vec4 rows).</summary>
    public const int FloatsPerBone = 12;

    private readonly Node _root;
    private readonly Dictionary<Node, Matrix4x4> _world = new();

    public ScenePose(Node root)
    {
        _root = root;
        Update();
    }

    public Node Root => _root;

    /// <summary>Recomputes the world matrices of the root and all of its descendants.</summary>
    public void Update()
    {
        _world.Clear();
        var parentWorld = _root.Parent != null ? _root.Parent.GetWorldSpaceTransform().ToMatrix() : Matrix4x4.Identity;
        Visit(_root, parentWorld);
    }

    private void Visit(Node node, Matrix4x4 parentWorld)
    {
        var world = node.Transform.ToMatrix() * parentWorld;
        _world[node] = world;
        foreach (var child in node.Children)
            Visit(child, world);
    }

    /// <summary>World matrix of a node; nodes outside the hierarchy are evaluated on the fly.</summary>
    public Matrix4x4 GetWorld(Node node)
        => _world.TryGetValue(node, out var world) ? world : node.GetWorldSpaceTransform().ToMatrix();

    /// <summary>
    /// Fills <paramref name="destination"/> with <c>IBM[i] * world(joint[i])</c>, the matrices that move a bind-pose vertex to world space.
    /// Returns false (writing nothing) if the destination is too small.
    /// </summary>
    public bool TryGetSkinMatrices(Skin skin, Matrix4x4[] destination)
    {
        int count = skin.Joints.Count;
        if (destination.Length < count)
            return false;
        for (int i = 0; i < count; ++i)
        {
            var ibm = i < skin.InverseBindMatrices.Count ? skin.InverseBindMatrices[i] : Matrix4x4.Identity;
            destination[i] = ibm * GetWorld(skin.Joints[i]);
        }
        return true;
    }

    /// <summary>
    /// Packs matrices as 3 vec4 rows per bone for a GLSL <c>uniform vec4 uBones[N*3]</c>:
    /// row0 = (M11,M21,M31,M41), row1 = (M12,M22,M32,M42), row2 = (M13,M23,M33,M43), so that
    /// <c>vec3(dot(vec4(p,1),row0), dot(vec4(p,1),row1), dot(vec4(p,1),row2))</c> equals <c>Vector3.Transform(p, M)</c>.
    /// </summary>
    public static void PackBoneRows(ReadOnlySpan<Matrix4x4> matrices, Span<float> destination)
    {
        if (destination.Length < matrices.Length * FloatsPerBone)
            throw new ArgumentException("Destination is too small.", nameof(destination));
        for (int i = 0; i < matrices.Length; ++i)
        {
            var m = matrices[i];
            var d = destination.Slice(i * FloatsPerBone, FloatsPerBone);
            d[0] = m.M11; d[1] = m.M21; d[2] = m.M31; d[3] = m.M41;
            d[4] = m.M12; d[5] = m.M22; d[6] = m.M32; d[7] = m.M42;
            d[8] = m.M13; d[9] = m.M23; d[10] = m.M33; d[11] = m.M43;
        }
    }
}

/// <summary>CPU reference of the vertex-shader linear blend skinning.</summary>
public static class SkinningMath
{
    /// <summary>Blends <paramref name="p"/> by up to four skin matrices (joint indices stored as floats). Zero weights are skipped.</summary>
    public static Vector3 SkinPosition(Vector3 p, Vector4 joints, Vector4 weights, ReadOnlySpan<Matrix4x4> skinMatrices)
    {
        var result = Vector3.Zero;
        Accumulate(ref result, p, joints.X, weights.X, skinMatrices);
        Accumulate(ref result, p, joints.Y, weights.Y, skinMatrices);
        Accumulate(ref result, p, joints.Z, weights.Z, skinMatrices);
        Accumulate(ref result, p, joints.W, weights.W, skinMatrices);
        return result;
    }

    private static void Accumulate(ref Vector3 result, Vector3 p, float joint, float weight, ReadOnlySpan<Matrix4x4> skinMatrices)
    {
        if (weight == 0f)
            return;
        result += Vector3.Transform(p, skinMatrices[(int)joint]) * weight;
    }
}

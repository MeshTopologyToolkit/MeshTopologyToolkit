using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Skeletons;

/// <summary>World/local conversions for <see cref="Node"/>s (three.js getWorldPosition / worldToLocal equivalents).</summary>
internal static class NodeSpace
{
    public static Matrix4x4 WorldMatrix(Node node) => node.GetWorldSpaceTransform().ToMatrix();

    /// <summary>Converts a world-space point into the node's local space (inverse of its world matrix).</summary>
    public static Vector3 WorldToLocal(Node node, Vector3 worldPoint)
    {
        if (!Matrix4x4.Invert(WorldMatrix(node), out var inv))
            return worldPoint;
        return Vector3.Transform(worldPoint, inv);
    }

    public static void SetLocalPosition(Node node, Vector3 position)
    {
        var t = node.Transform.ToTRS();
        node.Transform = new TRSTransform(position, t.Rotation, t.Scale);
    }

    public static void SetLocalRotation(Node node, Quaternion rotation)
    {
        var t = node.Transform.ToTRS();
        node.Transform = new TRSTransform(t.Translation, rotation, t.Scale);
    }

    public static bool IsBone(Node node) => node.Mesh == null;
}

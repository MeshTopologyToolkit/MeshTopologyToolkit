using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Maths;

/// <summary>
/// Rotation / position / scale transform with parent-child composition (column convention:
/// <c>world = parent * child</c>), ported from the swing-twist retargeting code's Transform.ts.
/// Distinct from the core <c>TRSTransform</c> because it composes with component-wise scale exactly like the original.
/// </summary>
public readonly struct RigTransform
{
    public readonly Quaternion Rotation;
    public readonly Vector3 Position;
    public readonly Vector3 Scale;

    public RigTransform(Quaternion rotation, Vector3 position, Vector3 scale)
    {
        Rotation = rotation;
        Position = position;
        Scale = scale;
    }

    public static RigTransform Identity => new RigTransform(Quaternion.Identity, Vector3.Zero, Vector3.One);

    public RigTransform WithRotation(Quaternion rotation) => new RigTransform(rotation, Position, Scale);
    public RigTransform WithPosition(Vector3 position) => new RigTransform(Rotation, position, Scale);

    /// <summary>World transform of <paramref name="child"/> under <paramref name="parent"/>.</summary>
    public static RigTransform Combine(in RigTransform parent, in RigTransform child)
    {
        var p = Vector3.Transform(parent.Scale * child.Position, parent.Rotation);
        return new RigTransform(parent.Rotation * child.Rotation, parent.Position + p, parent.Scale * child.Scale);
    }

    /// <summary>Inverse (rotation and scale inverted; position as in the original: <c>rotInv * (-pos * invScale)</c>).</summary>
    public RigTransform Inverted()
    {
        var invRot = QuaternionUtils.SafeInverse(Rotation);
        var invScale = new Vector3(1f / Scale.X, 1f / Scale.Y, 1f / Scale.Z);
        var pos = Vector3.Transform(-Position * invScale, invRot);
        return new RigTransform(invRot, pos, invScale);
    }

    /// <summary>Transforms a point from local space to the space this transform maps into.</summary>
    public Vector3 TransformPoint(Vector3 v) => Vector3.Transform(v * Scale, Rotation) + Position;

    /// <summary>Converts a world-space position into this transform's local space.</summary>
    public Vector3 ToLocalPosition(Vector3 worldPosition)
    {
        var invRot = QuaternionUtils.SafeInverse(Rotation);
        var invScale = new Vector3(1f / Scale.X, 1f / Scale.Y, 1f / Scale.Z);
        var pi = Vector3.Transform(-Position * invScale, invRot);
        var p = Vector3.Transform(invScale * worldPosition, invRot);
        return pi + p;
    }

    /// <summary>Converts a world-space rotation into this transform's local space.</summary>
    public Quaternion ToLocalRotation(Quaternion worldRotation) => QuaternionUtils.ToLocal(Rotation, worldRotation);
}

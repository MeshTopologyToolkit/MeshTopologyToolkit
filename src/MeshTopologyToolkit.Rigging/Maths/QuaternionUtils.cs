using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Maths;

/// <summary>
/// Quaternion helpers used by the swing-twist retargeting code.
/// <c>a * b</c> is the Hamilton product (rotation <c>b</c> applied first, then <c>a</c>), the same convention
/// as three.js <c>a.multiply(b)</c> and the original Quat.ts <c>qMul(a, b)</c>.
/// </summary>
public static class QuaternionUtils
{
    /// <summary>
    /// Shortest-arc rotation taking unit vector <paramref name="a"/> onto unit vector <paramref name="b"/>.
    /// Handles the parallel and anti-parallel cases.
    /// </summary>
    public static Quaternion FromSwing(Vector3 a, Vector3 b)
    {
        float dot = Vector3.Dot(a, b);
        if (dot < -0.999999f)
        {
            // 180 degrees apart: pick any axis perpendicular to a.
            var axis = Vector3.Cross(new Vector3(-1, 0, 0), a);
            if (axis.Length() < 0.000001f)
                axis = Vector3.Cross(new Vector3(0, 1, 0), a);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }
        if (dot > 0.999999f)
            return Quaternion.Identity;

        var v = Vector3.Cross(a, b);
        var q = new Quaternion(v.X, v.Y, v.Z, 1 + dot);
        return Quaternion.Normalize(q);
    }

    /// <summary>Inverse that returns a zero quaternion for a zero input instead of NaN.</summary>
    public static Quaternion SafeInverse(Quaternion q)
    {
        float lenSq = q.LengthSquared();
        if (lenSq == 0f)
            return new Quaternion(0, 0, 0, 0);
        float inv = 1f / lenSq;
        return new Quaternion(-q.X * inv, -q.Y * inv, -q.Z * inv, q.W * inv);
    }

    /// <summary>Converts a world rotation to a rotation local to <paramref name="parentWorld"/>: <c>inv(parent) * world</c>.</summary>
    public static Quaternion ToLocal(Quaternion parentWorld, Quaternion world)
        => SafeInverse(parentWorld) * world;

    /// <summary>Rotates a vector by a quaternion (<c>q * v * q^-1</c>).</summary>
    public static Vector3 Rotate(Quaternion q, Vector3 v) => Vector3.Transform(v, q);

    /// <summary>Flips the sign of <paramref name="q"/> if needed so that it lies in the same hemisphere as <paramref name="reference"/>.</summary>
    public static Quaternion SameHemisphere(Quaternion q, Quaternion reference)
        => Quaternion.Dot(q, reference) < 0f ? Quaternion.Negate(q) : q;
}

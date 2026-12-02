using System.Numerics;

namespace MeshTopologyToolkit.Rigging.Maths;

/// <summary>Euler angles in three.js 'XYZ' order (rotation matrix R = Rx * Ry * Rz), in radians.</summary>
public static class EulerXyz
{
    public static Quaternion ToQuaternion(Vector3 euler)
    {
        var qx = Quaternion.CreateFromAxisAngle(Vector3.UnitX, euler.X);
        var qy = Quaternion.CreateFromAxisAngle(Vector3.UnitY, euler.Y);
        var qz = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, euler.Z);
        return qx * qy * qz;
    }

    public static Vector3 FromQuaternion(Quaternion q)
    {
        q = Quaternion.Normalize(q);
        float x = q.X, y = q.Y, z = q.Z, w = q.W;
        float m11 = 1 - 2 * (y * y + z * z);
        float m12 = 2 * (x * y - z * w);
        float m13 = 2 * (x * z + y * w);
        float m22 = 1 - 2 * (x * x + z * z);
        float m23 = 2 * (y * z - x * w);
        float m32 = 2 * (y * z + x * w);
        float m33 = 1 - 2 * (x * x + y * y);

        float ey = MathF.Asin(System.Math.Clamp(m13, -1f, 1f));
        float ex, ez;
        if (MathF.Abs(m13) < 0.9999999f)
        {
            ex = MathF.Atan2(-m23, m33);
            ez = MathF.Atan2(-m12, m11);
        }
        else
        {
            ex = MathF.Atan2(m32, m22);
            ez = 0f;
        }
        return new Vector3(ex, ey, ez);
    }
}

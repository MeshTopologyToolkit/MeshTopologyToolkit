using System.Numerics;

namespace MeshTopologyToolkit.Destruction;

/// <summary>Attribute values of the vertices of the new faces: box-projected UVs, the face normal, a matching tangent.</summary>
internal static class CapMapping
{
    /// <summary>
    /// Values for the vertex at <paramref name="position"/> of a face with the given outward normal.
    /// The UV comes from projecting along the dominant axis of the normal, so neighbouring faces of a similar direction line up.
    /// </summary>
    public static Func<MeshAttributeKey, Vector4> Values(Vector3d position, Vector3d normal, double uvScale)
    {
        var ax = Math.Abs(normal.X);
        var ay = Math.Abs(normal.Y);
        var az = Math.Abs(normal.Z);
        Vector3 uAxis, vAxis;
        if (az >= ax && az >= ay)
        {
            uAxis = Vector3.UnitX;
            vAxis = Vector3.UnitY;
        }
        else if (ay >= ax)
        {
            uAxis = Vector3.UnitX;
            vAxis = Vector3.UnitZ;
        }
        else
        {
            uAxis = Vector3.UnitZ;
            vAxis = Vector3.UnitY;
        }

        var p = position.ToVector3();
        var n = normal.ToVector3();
        var scale = (float)(uvScale > 0 ? uvScale : 1.0);
        var uv = new Vector2(Vector3.Dot(p, uAxis), Vector3.Dot(p, vAxis)) / scale;
        // The tangent follows U. Its handedness tells which way V runs relative to the normal.
        var handedness = Vector3.Dot(Vector3.Cross(n, uAxis), vAxis) >= 0 ? 1f : -1f;

        return key =>
        {
            switch (key.Name)
            {
                case MeshAttributeNames.Normal: return new Vector4(n, 0);
                case MeshAttributeNames.Tangent: return new Vector4(uAxis, handedness);
                case MeshAttributeNames.TexCoord: return new Vector4(uv.X, uv.Y, 0, 0);
                case MeshAttributeNames.Color: return Vector4.One;
                default: return Vector4.Zero;
            }
        };
    }
}

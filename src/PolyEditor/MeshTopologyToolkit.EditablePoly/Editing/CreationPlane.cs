using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Where a click in the viewport puts a new object: the point where the pick ray meets a plane through the origin.</summary>
public static class CreationPlane
{
    /// <summary>
    /// The intersection of the ray with the plane through the origin whose normal is <paramref name="planeNormal"/>.
    /// Null when the ray is parallel to the plane or the plane is behind it.
    /// </summary>
    /// <param name="snapSpacing">When positive, the point is rounded to a multiple of it in the plane (the normal component stays 0).</param>
    public static Vector3? Intersect(Vector3 origin, Vector3 direction, Vector3 planeNormal, float snapSpacing = 0f)
    {
        if (planeNormal.LengthSquared() < 1e-12f)
            return null;
        planeNormal = Vector3.Normalize(planeNormal);
        float denominator = Vector3.Dot(direction, planeNormal);
        if (MathF.Abs(denominator) < 1e-6f)
            return null;
        float t = -Vector3.Dot(origin, planeNormal) / denominator;
        if (t < 0f || !float.IsFinite(t))
            return null;
        var hit = origin + direction * t;
        // Remove the rounding error along the normal so the point is exactly on the plane.
        hit -= planeNormal * Vector3.Dot(hit, planeNormal);
        if (snapSpacing > 0f)
        {
            hit = new Vector3(Snap(hit.X, snapSpacing), Snap(hit.Y, snapSpacing), Snap(hit.Z, snapSpacing));
            hit -= planeNormal * Vector3.Dot(hit, planeNormal);
        }
        return hit;
    }

    private static float Snap(float value, float spacing) => MathF.Round(value / spacing) * spacing;
}

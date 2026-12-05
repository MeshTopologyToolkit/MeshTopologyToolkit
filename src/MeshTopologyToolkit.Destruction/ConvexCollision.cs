using System.Numerics;

namespace MeshTopologyToolkit.Destruction;

internal static class ConvexCollision
{
    /// <summary>Convex hull of the points. A flat or degenerate set of points gets the box around it.</summary>
    public static IMesh BuildHull(IReadOnlyList<Vector3> points, string name)
    {
        IMesh hull;
        try
        {
            hull = Shapes.BuildConvexHull(points);
        }
        catch (Exception e) when (e is ArgumentException || e.GetType().Name == "InternalHullException")
        {
            hull = BuildBox(points);
        }
        hull.Name = name;
        return hull;
    }

    private static IMesh BuildBox(IReadOnlyList<Vector3> points)
    {
        var bounds = new BoundingBox3(points);
        var size = bounds.Size();
        // A box can't be flat, so give it a minimal thickness.
        var minimal = Math.Max(Math.Max(size.X, size.Y), Math.Max(size.Z, 1e-6f)) * 1e-3f;
        size = new Vector3(Math.Max(size.X, minimal), Math.Max(size.Y, minimal), Math.Max(size.Z, minimal));
        var matrix = Matrix4x4.CreateScale(size) * Matrix4x4.CreateTranslation(bounds.Center());
        return Shapes.BuildBox(new ShapeGenerationOptions(matrix, MeshAttributeMask.None, false));
    }
}

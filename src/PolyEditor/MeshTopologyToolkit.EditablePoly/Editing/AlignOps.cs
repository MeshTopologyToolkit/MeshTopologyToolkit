using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

public enum AlignPoint { Minimum, Center, Pivot, Maximum }

/// <summary>Max's Align: moves (and optionally turns and scales) an object to line up with another one.</summary>
public static class AlignOps
{
    /// <param name="axes">Which display axes (X, Y, Z of the convention) to align the position on.</param>
    public static ObjectTransform Align(SceneObject source, SceneObject target, CoordinateConvention convention, bool[] axes,
        AlignPoint sourcePoint, AlignPoint targetPoint, bool[]? orientation = null, bool matchScale = false)
    {
        var result = ObjectTransform.Of(source);
        if (orientation != null && orientation.Any(o => o))
        {
            // Turn about the pivot, per display axis: take the target's rotation on those axes only.
            var src = ToDisplayEuler(source.Rotation, convention);
            var dst = ToDisplayEuler(target.Rotation, convention);
            var mixed = new Vector3(orientation[0] ? dst.X : src.X, orientation[1] ? dst.Y : src.Y, orientation[2] ? dst.Z : src.Z);
            result = result with { Rotation = FromDisplayEuler(mixed, convention) };
        }
        if (matchScale)
            result = result with { Scale = target.Scale };

        var moved = new SceneObject(source.Id, source.Name, result.Position, result.Rotation, result.Scale, source.Mesh, null, source.Color);
        var delta = Vector3.Zero;
        for (int i = 0; i < 3; ++i)
        {
            if (axes == null || !axes[i])
                continue;
            var direction = convention.AxisDirection(i);
            float from = Coordinate(moved, direction, sourcePoint);
            float to = Coordinate(target, direction, targetPoint);
            delta += direction * (to - from);
        }
        return result with { Position = result.Position + delta };
    }

    /// <summary>The position of a point of the object along a unit direction (min, center or max of the world bounds, or the pivot).</summary>
    public static float Coordinate(SceneObject o, Vector3 direction, AlignPoint point)
    {
        if (point == AlignPoint.Pivot || o.WorldBounds.IsEmpty)
            return Vector3.Dot(o.Position, direction);
        var b = o.WorldBounds;
        var corners = new[]
        {
            new Vector3(b.Min.X, b.Min.Y, b.Min.Z), new Vector3(b.Max.X, b.Min.Y, b.Min.Z), new Vector3(b.Min.X, b.Max.Y, b.Min.Z), new Vector3(b.Max.X, b.Max.Y, b.Min.Z),
            new Vector3(b.Min.X, b.Min.Y, b.Max.Z), new Vector3(b.Max.X, b.Min.Y, b.Max.Z), new Vector3(b.Min.X, b.Max.Y, b.Max.Z), new Vector3(b.Max.X, b.Max.Y, b.Max.Z),
        };
        var values = corners.Select(c => Vector3.Dot(c, direction)).ToList();
        return point switch
        {
            AlignPoint.Minimum => values.Min(),
            AlignPoint.Maximum => values.Max(),
            _ => (values.Min() + values.Max()) * 0.5f,
        };
    }

    private static Vector3 ToDisplayEuler(Quaternion q, CoordinateConvention c) => c.ToDisplayEuler(q);

    private static Quaternion FromDisplayEuler(Vector3 degrees, CoordinateConvention c) => c.FromDisplayEuler(degrees);
}

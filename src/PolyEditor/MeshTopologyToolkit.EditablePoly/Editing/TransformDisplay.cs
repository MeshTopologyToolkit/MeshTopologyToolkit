using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A transform as the user sees and types it: display axes and units, Euler angles in degrees, scale per display axis.</summary>
public readonly record struct DisplayTransform(Vector3 Position, Vector3 Euler, Vector3 Scale);

public static class TransformDisplay
{
    public static DisplayTransform ToDisplay(ObjectTransform t, CoordinateConvention convention) =>
        new(convention.ToDisplayPosition(t.Position), convention.ToDisplayEuler(t.Rotation), convention.ToDisplayScale(t.Scale));

    public static ObjectTransform FromDisplay(DisplayTransform d, CoordinateConvention convention) =>
        new(convention.FromDisplayPosition(d.Position), convention.FromDisplayEuler(d.Euler), convention.FromDisplayScale(d.Scale));
}

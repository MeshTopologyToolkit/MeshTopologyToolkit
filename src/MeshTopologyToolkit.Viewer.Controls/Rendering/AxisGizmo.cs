using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>One line of the gizmo, in view space.</summary>
public readonly record struct GizmoSegment(Vector3 From, Vector3 To, Vector4 Color);

/// <summary>
/// Orientation hint: X/Y/Z axes that rotate with the camera, with letter labels drawn as line strokes.
/// All geometry is produced in view space, so it is drawn with <see cref="Projection"/> only.
/// </summary>
public static class AxisGizmo
{
    public static readonly Vector4 XColor = new(0.9f, 0.25f, 0.25f, 1f);
    public static readonly Vector4 YColor = new(0.35f, 0.85f, 0.3f, 1f);
    public static readonly Vector4 ZColor = new(0.3f, 0.5f, 1f, 1f);

    /// <summary>Distance in front of the gizmo camera at which the origin of the axes sits.</summary>
    public const float Distance = 3f;

    /// <summary>Half extent of the (square) orthographic volume; view-space x/y of 1 is 1/<see cref="HalfExtent"/> of the viewport half.</summary>
    public const float HalfExtent = 1.6f;

    private const float NegativeLength = 0.35f;
    private const float LabelDistance = 1.25f;
    private const float GlyphSize = 0.18f;

    public static Matrix4x4 Projection { get; } = Matrix4x4.CreateOrthographic(HalfExtent * 2, HalfExtent * 2, 0.1f, 10f);

    /// <summary>Builds the segments for a camera whose view matrix is <paramref name="view"/> (only its rotation is used).</summary>
    public static List<GizmoSegment> Build(Matrix4x4 view)
    {
        view.Translation = Vector3.Zero;
        var origin = new Vector3(0, 0, -Distance);
        var result = new List<GizmoSegment>(14);

        AddAxis(result, view, origin, Vector3.UnitX, XColor, Letter.X);
        AddAxis(result, view, origin, Vector3.UnitY, YColor, Letter.Y);
        AddAxis(result, view, origin, Vector3.UnitZ, ZColor, Letter.Z);
        return result;
    }

    private enum Letter { X, Y, Z }

    private static void AddAxis(List<GizmoSegment> segments, Matrix4x4 view, Vector3 origin, Vector3 axis, Vector4 color, Letter letter)
    {
        var dir = Vector3.Transform(axis, view);
        segments.Add(new GizmoSegment(origin, origin + dir, color));
        segments.Add(new GizmoSegment(origin, origin - dir * NegativeLength, new Vector4(color.X, color.Y, color.Z, 0.4f)));

        // Labels face the camera: the strokes are laid out in the view plane around the projected label position.
        var center = origin + dir * LabelDistance;
        foreach (var (a, b) in Strokes(letter))
            segments.Add(new GizmoSegment(center + new Vector3(a * GlyphSize, 0), center + new Vector3(b * GlyphSize, 0), color));
    }

    private static IEnumerable<(Vector2 A, Vector2 B)> Strokes(Letter letter)
    {
        switch (letter)
        {
            case Letter.X:
                yield return (new(-1, -1), new(1, 1));
                yield return (new(-1, 1), new(1, -1));
                break;
            case Letter.Y:
                yield return (new(-1, 1), new(0, 0));
                yield return (new(1, 1), new(0, 0));
                yield return (new(0, 0), new(0, -1));
                break;
            default:
                yield return (new(-1, 1), new(1, 1));
                yield return (new(1, 1), new(-1, -1));
                yield return (new(-1, -1), new(1, -1));
                break;
        }
    }
}

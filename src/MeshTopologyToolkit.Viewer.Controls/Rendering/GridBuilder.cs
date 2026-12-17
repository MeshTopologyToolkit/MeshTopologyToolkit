using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>The plane a grid lies in; the name is the two canonical axes it spans.</summary>
public enum GridPlane
{
    /// <summary>The ground (Y = 0).</summary>
    XZ,
    /// <summary>Seen from the front or back (Z = 0).</summary>
    XY,
    /// <summary>Seen from the left or right (X = 0).</summary>
    ZY,
}

/// <summary>Builds the lines of a viewport grid. GL-free.</summary>
public static class GridBuilder
{
    /// <summary>Most lines in one direction; the spacing grows by ten until the visible area needs no more.</summary>
    public const int MaxLinesPerDirection = 200;

    public static readonly Vector4 MinorColor = new(0.5f, 0.5f, 0.55f, 0.18f);
    public static readonly Vector4 MajorColor = new(0.6f, 0.6f, 0.65f, 0.38f);

    /// <summary>The spacing actually used for a visible area: <paramref name="spacing"/> times a power of ten.</summary>
    public static float EffectiveSpacing(float spacing, float halfExtent)
    {
        if (!(spacing > 0f))
            spacing = 0.1f;
        while (halfExtent * 2f / spacing > MaxLinesPerDirection)
            spacing *= 10f;
        return spacing;
    }

    /// <summary>
    /// Lines covering a square of half size <paramref name="halfExtent"/> around <paramref name="focus"/> (projected on the plane).
    /// The two lines through the origin get <paramref name="axisU"/> and <paramref name="axisV"/> colors (for the first and the second
    /// axis of the plane); every <paramref name="majorEvery"/>th line is brighter.
    /// </summary>
    public static List<OverlayLine> Build(GridPlane plane, Vector3 focus, float halfExtent, float spacing, int majorEvery, Vector4 axisU, Vector4 axisV)
    {
        var lines = new List<OverlayLine>();
        if (!(halfExtent > 0f))
            return lines;
        spacing = EffectiveSpacing(spacing, halfExtent);
        majorEvery = Math.Max(1, majorEvery);

        var (uAxis, vAxis) = Axes(plane);
        float uCenter = Vector3.Dot(focus, uAxis), vCenter = Vector3.Dot(focus, vAxis);
        float uMin = MathF.Floor((uCenter - halfExtent) / spacing) * spacing, uMax = MathF.Ceiling((uCenter + halfExtent) / spacing) * spacing;
        float vMin = MathF.Floor((vCenter - halfExtent) / spacing) * spacing, vMax = MathF.Ceiling((vCenter + halfExtent) / spacing) * spacing;

        // Lines of constant u run along v.
        int first = (int)MathF.Round(uMin / spacing), last = (int)MathF.Round(uMax / spacing);
        for (int i = first; i <= last; ++i)
        {
            float u = i * spacing;
            var color = i == 0 ? axisV : i % majorEvery == 0 ? MajorColor : MinorColor;
            lines.Add(new OverlayLine(uAxis * u + vAxis * vMin, uAxis * u + vAxis * vMax, color));
        }
        first = (int)MathF.Round(vMin / spacing);
        last = (int)MathF.Round(vMax / spacing);
        for (int i = first; i <= last; ++i)
        {
            float v = i * spacing;
            var color = i == 0 ? axisU : i % majorEvery == 0 ? MajorColor : MinorColor;
            lines.Add(new OverlayLine(vAxis * v + uAxis * uMin, vAxis * v + uAxis * uMax, color));
        }
        return lines;
    }

    public static (Vector3 U, Vector3 V) Axes(GridPlane plane) => plane switch
    {
        GridPlane.XY => (Vector3.UnitX, Vector3.UnitY),
        GridPlane.ZY => (Vector3.UnitZ, Vector3.UnitY),
        _ => (Vector3.UnitX, Vector3.UnitZ),
    };

    /// <summary>The plane that faces the camera in a named view; the ground for free views.</summary>
    public static GridPlane PlaneForView(Camera.ViewPreset view) => view switch
    {
        Camera.ViewPreset.Front or Camera.ViewPreset.Back => GridPlane.XY,
        Camera.ViewPreset.Left or Camera.ViewPreset.Right => GridPlane.ZY,
        _ => GridPlane.XZ,
    };
}

using System.Numerics;
using Avalonia;
using MeshTopologyToolkit.Viewer.Controls;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.PolyEditor.Tools;

internal enum HandleKind { None, Axis, Plane, Center, Ring }

/// <summary>A grab point of the gizmo: an axis (A), a plane spanned by two axes (A, B), the center, or a rotation ring around axis A.</summary>
internal readonly record struct Handle(HandleKind Kind, int A = 0, int B = 0)
{
    public static readonly Handle None = new(HandleKind.None);
}

/// <summary>Draws the move, rotate and scale gizmos with overlay layers and finds the handle under the pointer. Sizes are in world units.</summary>
internal static class GizmoOverlay
{
    private static readonly Vector4[] AxisColors =
    {
        new(0.95f, 0.25f, 0.25f, 1f), new(0.35f, 0.85f, 0.30f, 1f), new(0.30f, 0.50f, 1.00f, 1f),
    };

    private static readonly Vector4 Highlight = new(1f, 0.92f, 0.2f, 1f);
    private static readonly Vector4 CenterColor = new(0.9f, 0.9f, 0.9f, 1f);
    private const int RingSegments = 48;
    private const float PickPixels = 9f;

    /// <summary>The display axis (0 X, 1 Y, 2 Z) frame axis <paramref name="i"/> stands for: gizmo axes are the display axes, so it is i.</summary>
    private static Vector4 ColorOf(Handle highlight, Handle h, int axis) => highlight == h ? Highlight : AxisColors[axis];

    public static OverlayLayer Build(ToolMode tool, Vector3 origin, IReadOnlyList<Vector3> axes, float size, Handle highlight)
    {
        var layer = new OverlayLayer { DepthTest = false };
        switch (tool)
        {
            case ToolMode.Move:
                for (int i = 0; i < 3; ++i)
                {
                    var color = ColorOf(highlight, new Handle(HandleKind.Axis, i), i);
                    var tip = origin + axes[i] * size;
                    layer.Lines.Add(new OverlayLine(origin, tip, color));
                    Cone(layer, tip - axes[i] * size * 0.2f, tip, axes[(i + 1) % 3], axes[(i + 2) % 3], size * 0.06f, color);
                    int j = (i + 1) % 3;
                    var plane = new Handle(HandleKind.Plane, i, j);
                    var pc = highlight == plane ? Highlight : Vector4.Lerp(AxisColors[i], AxisColors[j], 0.5f);
                    var (p0, p1, p2, p3) = PlaneCorners(origin, axes, size, i, j);
                    layer.Triangles.Add(new OverlayTriangle(p0, p1, p2, pc with { W = 0.35f }));
                    layer.Triangles.Add(new OverlayTriangle(p0, p2, p3, pc with { W = 0.35f }));
                    layer.Lines.Add(new OverlayLine(p0, p1, pc));
                    layer.Lines.Add(new OverlayLine(p1, p2, pc));
                    layer.Lines.Add(new OverlayLine(p2, p3, pc));
                    layer.Lines.Add(new OverlayLine(p3, p0, pc));
                }
                CenterBox(layer, origin, axes, size * 0.05f, highlight.Kind == HandleKind.Center ? Highlight : CenterColor);
                break;

            case ToolMode.Scale:
                for (int i = 0; i < 3; ++i)
                {
                    var color = ColorOf(highlight, new Handle(HandleKind.Axis, i), i);
                    var tip = origin + axes[i] * size;
                    layer.Lines.Add(new OverlayLine(origin, tip, color));
                    SolidBox(layer, tip, axes, size * 0.05f, color);
                }
                SolidBox(layer, origin, axes, size * 0.06f, highlight.Kind == HandleKind.Center ? Highlight : CenterColor);
                break;

            case ToolMode.Rotate:
                for (int i = 0; i < 3; ++i)
                {
                    var color = ColorOf(highlight, new Handle(HandleKind.Ring, i), i);
                    var ring = RingPoints(origin, axes, size, i);
                    for (int k = 0; k < RingSegments; ++k)
                        layer.Lines.Add(new OverlayLine(ring[k], ring[(k + 1) % RingSegments], color));
                }
                break;
        }
        return layer;
    }

    /// <summary>The square of a move plane handle: from 25% to 45% of the size along both axes.</summary>
    public static (Vector3, Vector3, Vector3, Vector3) PlaneCorners(Vector3 origin, IReadOnlyList<Vector3> axes, float size, int i, int j)
    {
        float a = size * 0.25f, b = size * 0.45f;
        return (origin + axes[i] * a + axes[j] * a, origin + axes[i] * b + axes[j] * a, origin + axes[i] * b + axes[j] * b, origin + axes[i] * a + axes[j] * b);
    }

    public static Vector3[] RingPoints(Vector3 origin, IReadOnlyList<Vector3> axes, float size, int axis)
    {
        var u = axes[(axis + 1) % 3];
        var v = axes[(axis + 2) % 3];
        var points = new Vector3[RingSegments];
        for (int k = 0; k < RingSegments; ++k)
        {
            double a = 2.0 * Math.PI * k / RingSegments;
            points[k] = origin + (u * (float)Math.Cos(a) + v * (float)Math.Sin(a)) * size * 0.9f;
        }
        return points;
    }

    // ---- hit testing (screen space) ----

    public static Handle HitTest(ToolMode tool, Vector3 origin, IReadOnlyList<Vector3> axes, float size, Point pointer, SceneViewerControl viewer)
    {
        if (tool is not (ToolMode.Move or ToolMode.Rotate or ToolMode.Scale))
            return Handle.None;

        if (tool != ToolMode.Rotate && viewer.ProjectToScreen(origin, out var center) && Distance(pointer, center) < PickPixels + 2)
            return new Handle(HandleKind.Center);

        if (tool == ToolMode.Move)
        {
            for (int i = 0; i < 3; ++i)
            {
                int j = (i + 1) % 3;
                var (p0, p1, p2, p3) = PlaneCorners(origin, axes, size, i, j);
                if (viewer.ProjectToScreen(p0, out var s0) && viewer.ProjectToScreen(p1, out var s1) && viewer.ProjectToScreen(p2, out var s2) && viewer.ProjectToScreen(p3, out var s3)
                    && Inside(pointer, new[] { s0, s1, s2, s3 }))
                    return new Handle(HandleKind.Plane, i, j);
            }
        }

        if (tool == ToolMode.Rotate)
        {
            int best = -1;
            double bestDistance = PickPixels;
            for (int i = 0; i < 3; ++i)
            {
                var ring = RingPoints(origin, axes, size, i);
                for (int k = 0; k < ring.Length; ++k)
                {
                    if (!viewer.ProjectToScreen(ring[k], out var a) || !viewer.ProjectToScreen(ring[(k + 1) % ring.Length], out var b))
                        continue;
                    double d = DistanceToSegment(pointer, a, b);
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = i;
                    }
                }
            }
            return best < 0 ? Handle.None : new Handle(HandleKind.Ring, best);
        }

        int axis = -1;
        double nearest = PickPixels;
        for (int i = 0; i < 3; ++i)
        {
            if (!viewer.ProjectToScreen(origin, out var a) || !viewer.ProjectToScreen(origin + axes[i] * size, out var b))
                continue;
            double d = DistanceToSegment(pointer, a, b);
            if (d < nearest)
            {
                nearest = d;
                axis = i;
            }
        }
        return axis < 0 ? Handle.None : new Handle(HandleKind.Axis, axis);
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double DistanceToSegment(Point p, Point a, Point b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        double length2 = dx * dx + dy * dy;
        double t = length2 < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length2, 0, 1);
        return Distance(p, new Point(a.X + dx * t, a.Y + dy * t));
    }

    /// <summary>Point in a convex quad given in order.</summary>
    private static bool Inside(Point p, Point[] quad)
    {
        bool? sign = null;
        for (int i = 0; i < quad.Length; ++i)
        {
            var a = quad[i];
            var b = quad[(i + 1) % quad.Length];
            double cross = (b.X - a.X) * (p.Y - a.Y) - (b.Y - a.Y) * (p.X - a.X);
            if (Math.Abs(cross) < 1e-9)
                continue;
            bool positive = cross > 0;
            if (sign == null)
                sign = positive;
            else if (sign != positive)
                return false;
        }
        return true;
    }

    // ---- shapes ----

    private static void Cone(OverlayLayer layer, Vector3 baseCenter, Vector3 apex, Vector3 u, Vector3 v, float radius, Vector4 color)
    {
        const int sides = 10;
        for (int k = 0; k < sides; ++k)
        {
            double a0 = 2 * Math.PI * k / sides, a1 = 2 * Math.PI * (k + 1) / sides;
            var p0 = baseCenter + (u * (float)Math.Cos(a0) + v * (float)Math.Sin(a0)) * radius;
            var p1 = baseCenter + (u * (float)Math.Cos(a1) + v * (float)Math.Sin(a1)) * radius;
            layer.Triangles.Add(new OverlayTriangle(p0, p1, apex, color));
            layer.Triangles.Add(new OverlayTriangle(p1, p0, baseCenter, color));
        }
    }

    private static Vector3[] BoxCorners(Vector3 center, IReadOnlyList<Vector3> axes, float h)
    {
        var corners = new Vector3[8];
        for (int c = 0; c < 8; ++c)
            corners[c] = center + axes[0] * ((c & 1) == 0 ? -h : h) + axes[1] * ((c & 2) == 0 ? -h : h) + axes[2] * ((c & 4) == 0 ? -h : h);
        return corners;
    }

    private static readonly int[][] BoxFaces =
    {
        new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 }, new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 }, new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 },
    };

    private static void SolidBox(OverlayLayer layer, Vector3 center, IReadOnlyList<Vector3> axes, float h, Vector4 color)
    {
        var c = BoxCorners(center, axes, h);
        foreach (var f in BoxFaces)
        {
            layer.Triangles.Add(new OverlayTriangle(c[f[0]], c[f[1]], c[f[2]], color));
            layer.Triangles.Add(new OverlayTriangle(c[f[0]], c[f[2]], c[f[3]], color));
        }
    }

    private static void CenterBox(OverlayLayer layer, Vector3 center, IReadOnlyList<Vector3> axes, float h, Vector4 color)
    {
        var c = BoxCorners(center, axes, h);
        foreach (var f in BoxFaces)
            for (int k = 0; k < 4; ++k)
                layer.Lines.Add(new OverlayLine(c[f[k]], c[f[(k + 1) % 4]], color));
    }
}

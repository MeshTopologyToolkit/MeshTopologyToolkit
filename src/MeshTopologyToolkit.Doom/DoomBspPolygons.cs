namespace MeshTopologyToolkit.Doom;

/// <summary>
/// Rebuilds the convex polygon of every subsector. Doom stores no floor polygons; the node builder cut the map into
/// convex subsectors, so a subsector is the area on the right of the node partitions that lead to it and on the right of its segs.
/// </summary>
internal static class DoomBspPolygons
{
    public readonly struct Point
    {
        public Point(double x, double y)
        {
            X = x;
            Y = y;
        }

        public readonly double X;
        public readonly double Y;
    }

    /// <summary>A convex polygon, counter-clockwise, of a subsector.</summary>
    public sealed class SubsectorPolygon
    {
        public SubsectorPolygon(int subsector, Point[] points)
        {
            Subsector = subsector;
            Points = points;
        }

        public int Subsector { get; }

        public Point[] Points { get; }
    }

    private const double SnapDistance = 0.05;
    private const double MinArea = 0.01;

    public static List<SubsectorPolygon> Build(DoomMapData map)
    {
        var result = new List<SubsectorPolygon>();
        if (map.Vertices.Length == 0) return result;

        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var v in map.Vertices)
        {
            minX = Math.Min(minX, v.X);
            minY = Math.Min(minY, v.Y);
            maxX = Math.Max(maxX, v.X);
            maxY = Math.Max(maxY, v.Y);
        }
        const double pad = 16;
        var box = new List<Point>
        {
            new Point(minX - pad, minY - pad), new Point(maxX + pad, minY - pad), new Point(maxX + pad, maxY + pad), new Point(minX - pad, maxY + pad),
        };

        if (map.Nodes.Length == 0)
        {
            for (int i = 0; i < map.Subsectors.Length; ++i)
                Emit(map, i, box, result);
            return result;
        }

        // Explicit stack: a badly built map can have a very deep tree.
        var stack = new Stack<(int child, List<Point> polygon)>();
        stack.Push((map.Nodes.Length - 1, box));
        var visited = 0L;
        while (stack.Count > 0)
        {
            var (child, polygon) = stack.Pop();
            if ((child & DoomMapData.SubsectorFlag) != 0)
            {
                var index = child & ~DoomMapData.SubsectorFlag;
                if (index < map.Subsectors.Length)
                    Emit(map, index, polygon, result);
                continue;
            }
            if (child < 0 || child >= map.Nodes.Length || ++visited > (long)map.Nodes.Length * 2 + 8) continue;

            var node = map.Nodes[child];
            if (node.Dx == 0 && node.Dy == 0) continue;
            stack.Push((node.Left, Clip(polygon, node.X, node.Y, node.Dx, node.Dy, keepRight: false)));
            stack.Push((node.Right, Clip(polygon, node.X, node.Y, node.Dx, node.Dy, keepRight: true)));
        }
        return result;
    }

    private static void Emit(DoomMapData map, int subsector, List<Point> polygon, List<SubsectorPolygon> output)
    {
        var sub = map.Subsectors[subsector];
        var ends = new List<Point>();
        for (int i = 0; i < sub.SegCount && polygon.Count >= 3; ++i)
        {
            var segIndex = sub.FirstSeg + i;
            if (segIndex < 0 || segIndex >= map.Segs.Length) break;
            var seg = map.Segs[segIndex];
            if (seg.V1 < 0 || seg.V1 >= map.Vertices.Length || seg.V2 < 0 || seg.V2 >= map.Vertices.Length) continue;
            var a = map.Vertices[seg.V1];
            var b = map.Vertices[seg.V2];
            ends.Add(new Point(a.X, a.Y));
            ends.Add(new Point(b.X, b.Y));
            if (a.X == b.X && a.Y == b.Y) continue;
            polygon = Clip(polygon, a.X, a.Y, b.X - a.X, b.Y - a.Y, keepRight: true);
        }
        if (polygon.Count < 3) return;

        // Snap to the vertices of the segs so the floor meets the walls without cracks, and drop repeated points.
        var points = new List<Point>(polygon.Count);
        foreach (var p in polygon)
        {
            var q = p;
            foreach (var e in ends)
            {
                if (Math.Abs(e.X - p.X) < SnapDistance && Math.Abs(e.Y - p.Y) < SnapDistance) { q = e; break; }
            }
            if (points.Count > 0 && points[points.Count - 1].X == q.X && points[points.Count - 1].Y == q.Y) continue;
            points.Add(q);
        }
        while (points.Count > 1 && points[0].X == points[points.Count - 1].X && points[0].Y == points[points.Count - 1].Y)
            points.RemoveAt(points.Count - 1);
        if (points.Count < 3 || Area(points) < MinArea) return;
        output.Add(new SubsectorPolygon(subsector, points.ToArray()));
    }

    private static double Area(List<Point> points)
    {
        double sum = 0;
        for (int i = 0; i < points.Count; ++i)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum * 0.5;
    }

    /// <summary>
    /// Sutherland-Hodgman clip against the half plane right of the line (x, y) + t (dx, dy), or left of it.
    /// The side of a point is (px - x) * dy - (py - y) * dx, positive on the right (the front of a seg, the right child of a node).
    /// </summary>
    private static List<Point> Clip(List<Point> polygon, double x, double y, double dx, double dy, bool keepRight)
    {
        var sign = keepRight ? 1.0 : -1.0;
        var result = new List<Point>(polygon.Count + 2);
        for (int i = 0; i < polygon.Count; ++i)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var fa = sign * ((a.X - x) * dy - (a.Y - y) * dx);
            var fb = sign * ((b.X - x) * dy - (b.Y - y) * dx);
            var insideA = fa >= 0;
            var insideB = fb >= 0;
            if (insideA) result.Add(a);
            if (insideA != insideB)
            {
                var t = fa / (fa - fb);
                result.Add(new Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t));
            }
        }
        return result;
    }
}

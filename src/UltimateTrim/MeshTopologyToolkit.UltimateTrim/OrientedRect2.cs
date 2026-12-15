using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Minimum area rectangle of a set of 2D points (convex hull and rotating calipers).</summary>
    internal static class OrientedRect2
    {
        public struct Rect
        {
            /// <summary>Unit direction of the first side.</summary>
            public Vector2 AxisU;
            /// <summary>Unit direction of the second side, perpendicular to <see cref="AxisU"/> (rotated 90 degrees counter clockwise).</summary>
            public Vector2 AxisV;
            public float SizeU;
            public float SizeV;
            public float Area => SizeU * SizeV;
        }

        public static Rect MinArea(IReadOnlyList<Vector2> points)
        {
            var hull = ConvexHull(points);
            if (hull.Count < 3)
                return Aligned(points);

            var best = Aligned(points);
            var bestArea = best.Area;
            var bestTilt = 0.0f;
            bool first = true;
            for (int i = 0; i < hull.Count; ++i)
            {
                var edge = hull[(i + 1) % hull.Count] - hull[i];
                var length = edge.Length();
                if (!(length > 1e-12f))
                    continue;
                var u = edge / length;
                var v = new Vector2(-u.Y, u.X);
                float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
                foreach (var p in hull)
                {
                    var du = Vector2.Dot(p, u);
                    var dv = Vector2.Dot(p, v);
                    minU = MathF.Min(minU, du); maxU = MathF.Max(maxU, du);
                    minV = MathF.Min(minV, dv); maxV = MathF.Max(maxV, dv);
                }
                var rect = new Rect { AxisU = u, AxisV = v, SizeU = maxU - minU, SizeV = maxV - minV };
                var area = rect.Area;
                // Among equal rectangles prefer the one closer to the axes.
                var tilt = MathF.Abs(u.X * u.Y);
                if (first || area < bestArea * (1 - 1e-4f) || (area <= bestArea * (1 + 1e-4f) && tilt < bestTilt))
                {
                    best = rect;
                    bestArea = area;
                    bestTilt = tilt;
                    first = false;
                }
            }
            return best;
        }

        private static Rect Aligned(IReadOnlyList<Vector2> points)
        {
            if (points.Count == 0)
                return new Rect { AxisU = Vector2.UnitX, AxisV = Vector2.UnitY };
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var p in points)
            {
                min = Vector2.Min(min, p);
                max = Vector2.Max(max, p);
            }
            return new Rect { AxisU = Vector2.UnitX, AxisV = Vector2.UnitY, SizeU = max.X - min.X, SizeV = max.Y - min.Y };
        }

        public static List<Vector2> ConvexHull(IReadOnlyList<Vector2> points)
        {
            var sorted = points.Distinct().OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
            if (sorted.Count < 3)
                return sorted;
            static float Cross(Vector2 o, Vector2 a, Vector2 b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
            var hull = new List<Vector2>();
            foreach (var p in sorted)
            {
                while (hull.Count >= 2 && Cross(hull[^2], hull[^1], p) <= 0)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            var lower = hull.Count + 1;
            for (int i = sorted.Count - 2; i >= 0; --i)
            {
                var p = sorted[i];
                while (hull.Count >= lower && Cross(hull[^2], hull[^1], p) <= 0)
                    hull.RemoveAt(hull.Count - 1);
                hull.Add(p);
            }
            hull.RemoveAt(hull.Count - 1);
            return hull;
        }
    }
}

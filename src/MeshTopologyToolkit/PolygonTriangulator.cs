using System;
using System.Collections.Generic;
using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// 2D polygon triangulator: ear clipping with hole bridging.
    /// Polygons may have holes and may touch themselves at vertices (vertices that share an index are treated as the same point).
    /// </summary>
    public static class PolygonTriangulator
    {
        /// <summary>
        /// Triangulates a simple polygon of three or more points in 3D: ear clipping in the plane of the polygon (given by its Newell normal),
        /// a triangle fan when the polygon is degenerate or cannot be clipped. The triangles keep the winding of the polygon.
        /// </summary>
        /// <param name="polygon">The corners of the polygon in order.</param>
        /// <param name="result">Receives triples of indices into <paramref name="polygon"/>.</param>
        public static void TriangulatePlanar(IReadOnlyList<Vector3> polygon, List<int> result)
        {
            int n = polygon.Count;
            if (n < 3)
                return;
            if (n == 3)
            {
                result.Add(0);
                result.Add(1);
                result.Add(2);
                return;
            }

            var normal = Vector3.Zero;
            for (int i = 0; i < n; ++i)
            {
                var a = polygon[i];
                var b = polygon[(i + 1) % n];
                normal.X += (a.Y - b.Y) * (a.Z + b.Z);
                normal.Y += (a.Z - b.Z) * (a.X + b.X);
                normal.Z += (a.X - b.X) * (a.Y + b.Y);
            }

            int before = result.Count;
            if (normal.LengthSquared() > 1e-20f)
            {
                normal = Vector3.Normalize(normal);
                var u = Vector3.Normalize(Math.Abs(normal.X) < 0.9f ? Vector3.Cross(normal, Vector3.UnitX) : Vector3.Cross(normal, Vector3.UnitY));
                var v = Vector3.Cross(normal, u);
                var points = new List<Vector2>(n);
                var outer = new int[n];
                for (int i = 0; i < n; ++i)
                {
                    points.Add(new Vector2(Vector3.Dot(polygon[i], u), Vector3.Dot(polygon[i], v)));
                    outer[i] = i;
                }
                if (TryTriangulate(points, outer, Array.Empty<IReadOnlyList<int>>(), result) && result.Count > before)
                    return;
                result.RemoveRange(before, result.Count - before);
            }

            for (int i = 1; i < n - 1; ++i)
            {
                result.Add(0);
                result.Add(i);
                result.Add(i + 1);
            }
        }

        /// <summary>
        /// Triangulates a polygon with optional holes.
        /// </summary>
        /// <param name="points">Point coordinates. Loops refer to points by index; equal indices are the same point.</param>
        /// <param name="outer">Outer boundary. The result is wound counter-clockwise, whatever the winding of the input.</param>
        /// <param name="holes">Hole boundaries, fully inside the outer boundary.</param>
        /// <param name="resultTriangles">Receives triples of point indices.</param>
        /// <returns><c>false</c> if the polygon could not be triangulated; <paramref name="resultTriangles"/> is then unspecified.</returns>
        public static bool TryTriangulate(IReadOnlyList<Vector2> points, IReadOnlyList<int> outer, IReadOnlyList<IReadOnlyList<int>> holes, List<int> resultTriangles)
        {
            if (outer.Count < 3)
                return false;

            var poly = new List<int>(outer);
            if (SignedArea(points, poly) < 0)
                poly.Reverse();

            var holeLoops = new List<List<int>>();
            foreach (var hole in holes)
            {
                if (hole.Count < 3)
                    continue;
                var loop = new List<int>(hole);
                if (SignedArea(points, loop) > 0)
                    loop.Reverse();
                holeLoops.Add(loop);
            }
            holeLoops.Sort((a, b) => MaxX(points, b).CompareTo(MaxX(points, a)));

            foreach (var hole in holeLoops)
            {
                if (!Bridge(points, poly, hole))
                    return false;
            }

            return EarClip(points, poly, resultTriangles);
        }

        private static double SignedArea(IReadOnlyList<Vector2> pts, List<int> loop)
        {
            double sum = 0;
            for (int i = 0; i < loop.Count; i++)
            {
                var a = pts[loop[i]];
                var b = pts[loop[(i + 1) % loop.Count]];
                sum += (double)a.X * b.Y - (double)b.X * a.Y;
            }
            return sum * 0.5;
        }

        private static double MaxX(IReadOnlyList<Vector2> pts, List<int> loop)
        {
            double max = double.MinValue;
            foreach (var i in loop)
                max = Math.Max(max, pts[i].X);
            return max;
        }

        private static double Cross(Vector2 a, Vector2 b, Vector2 c)
        {
            return ((double)b.X - a.X) * ((double)c.Y - b.Y) - ((double)b.Y - a.Y) * ((double)c.X - b.X);
        }

        /// <summary>Merges the hole into the polygon by a zero-width cut (Eberly's method).</summary>
        private static bool Bridge(IReadOnlyList<Vector2> pts, List<int> poly, List<int> hole)
        {
            int mi = 0;
            for (int i = 1; i < hole.Count; i++)
            {
                if (pts[hole[i]].X > pts[hole[mi]].X)
                    mi = i;
            }
            var m = pts[hole[mi]];
            int n = poly.Count;

            // Nearest polygon edge hit by the ray from m towards +X. Edges with the interior on their left go upwards.
            double bestX = double.MaxValue;
            int edge = -1;
            for (int i = 0; i < n; i++)
            {
                var a = pts[poly[i]];
                var b = pts[poly[(i + 1) % n]];
                if (!(a.Y < b.Y) || a.Y > m.Y || b.Y < m.Y)
                    continue;
                double t = ((double)m.Y - a.Y) / ((double)b.Y - a.Y);
                double x = a.X + t * ((double)b.X - a.X);
                if (x < m.X)
                    continue;
                if (x < bestX)
                {
                    bestX = x;
                    edge = i;
                }
            }
            if (edge < 0)
                return false;

            int next = (edge + 1) % n;
            var ea = pts[poly[edge]];
            var eb = pts[poly[next]];
            int p;
            if (ea.Y == m.Y)
                p = edge;
            else if (eb.Y == m.Y)
                p = next;
            else
                p = ea.X > eb.X ? edge : next;

            var hit = new Vector2((float)bestX, m.Y);
            var pp = pts[poly[p]];
            if (pp != hit)
            {
                // Reflex vertices inside the triangle (m, hit, p) can block the view; take the one closest in angle to the ray.
                double bestAngle = double.MaxValue;
                double bestDist = double.MaxValue;
                int bestIndex = -1;
                for (int j = 0; j < n; j++)
                {
                    if (poly[j] == poly[p])
                        continue;
                    var q = pts[poly[j]];
                    if (q == m || q == hit)
                        continue;
                    if (!InTriangle(m, hit, pp, q))
                        continue;
                    var prev = pts[poly[(j + n - 1) % n]];
                    var nxt = pts[poly[(j + 1) % n]];
                    if (Cross(prev, q, nxt) > 0)
                        continue; // convex
                    double dx = q.X - m.X;
                    double dy = q.Y - m.Y;
                    double angle = Math.Abs(Math.Atan2(dy, dx));
                    double dist = dx * dx + dy * dy;
                    if (angle < bestAngle || (angle == bestAngle && dist < bestDist))
                    {
                        bestAngle = angle;
                        bestDist = dist;
                        bestIndex = j;
                    }
                }
                if (bestIndex >= 0)
                    p = bestIndex;
            }

            var spliced = new List<int>(poly.Count + hole.Count + 2);
            for (int i = 0; i <= p; i++)
                spliced.Add(poly[i]);
            for (int k = 0; k < hole.Count; k++)
                spliced.Add(hole[(mi + k) % hole.Count]);
            spliced.Add(hole[mi]);
            spliced.Add(poly[p]);
            for (int i = p + 1; i < n; i++)
                spliced.Add(poly[i]);

            poly.Clear();
            poly.AddRange(spliced);
            return true;
        }

        private static bool InTriangle(Vector2 a, Vector2 b, Vector2 c, Vector2 q)
        {
            double d1 = Cross2(a, b, q);
            double d2 = Cross2(b, c, q);
            double d3 = Cross2(c, a, q);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0;
            bool pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }

        // Signed area (x2) of the triangle (a, b, c).
        private static double Cross2(Vector2 a, Vector2 b, Vector2 c)
        {
            return ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);
        }

        private static bool EarClip(IReadOnlyList<Vector2> pts, List<int> polygon, List<int> result)
        {
            var idx = new List<int>(polygon);

            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            foreach (var i in idx)
            {
                var p = pts[i];
                minX = Math.Min(minX, p.X);
                maxX = Math.Max(maxX, p.X);
                minY = Math.Min(minY, p.Y);
                maxY = Math.Max(maxY, p.Y);
            }
            double extent = Math.Max(maxX - minX, maxY - minY);
            double eps = 1e-10 * extent * extent;

            while (idx.Count > 3)
            {
                int n = idx.Count;
                bool clipped = false;
                for (int i = 0; i < n && !clipped; i++)
                {
                    int ip = (i + n - 1) % n;
                    int inx = (i + 1) % n;
                    var a = pts[idx[ip]];
                    var b = pts[idx[i]];
                    var c = pts[idx[inx]];
                    if (Cross2(a, b, c) <= eps)
                        continue;
                    if (ContainsOther(pts, idx, ip, i, inx, a, b, c, eps))
                        continue;
                    result.Add(idx[ip]);
                    result.Add(idx[i]);
                    result.Add(idx[inx]);
                    idx.RemoveAt(i);
                    clipped = true;
                }
                if (clipped)
                    continue;

                // No proper ear left: drop a zero-area vertex (collinear point or a doubled bridge vertex).
                for (int i = 0; i < n && !clipped; i++)
                {
                    var a = pts[idx[(i + n - 1) % n]];
                    var b = pts[idx[i]];
                    var c = pts[idx[(i + 1) % n]];
                    if (Math.Abs(Cross2(a, b, c)) <= eps)
                    {
                        idx.RemoveAt(i);
                        clipped = true;
                    }
                }
                if (!clipped)
                    return false;
            }

            if (idx.Count == 3 && Cross2(pts[idx[0]], pts[idx[1]], pts[idx[2]]) > eps)
            {
                result.Add(idx[0]);
                result.Add(idx[1]);
                result.Add(idx[2]);
            }
            return true;
        }

        private static bool ContainsOther(IReadOnlyList<Vector2> pts, List<int> idx, int ip, int i, int inx, Vector2 a, Vector2 b, Vector2 c, double eps)
        {
            for (int j = 0; j < idx.Count; j++)
            {
                if (j == ip || j == i || j == inx)
                    continue;
                var q = pts[idx[j]];
                if (q == a || q == b || q == c)
                    continue;
                if (Cross2(a, b, q) >= -eps && Cross2(b, c, q) >= -eps && Cross2(c, a, q) >= -eps)
                    return true;
            }
            return false;
        }
    }
}

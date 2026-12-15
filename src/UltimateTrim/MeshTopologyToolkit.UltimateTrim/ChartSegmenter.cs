using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>A group of triangles that is unfolded and mapped to a trim as a whole.</summary>
    internal sealed class Chart
    {
        public List<int> Triangles = new List<int>();
        public ChartKind Kind;
        public Vector3 Normal;
        public Vector3 Centroid;
        public float Area;
    }

    /// <summary>Splits a mesh into flat charts and merges narrow neighbouring facets into curved bands.</summary>
    internal static class ChartSegmenter
    {
        public static List<Chart> Segment(TriMesh mesh, UnwrapOptions options)
        {
            var tris = mesh.Tris;
            var chartOf = new int[tris.Length];
            Array.Fill(chartOf, -1);

            // 1. Flood fill flat charts.
            var cosPlanar = MathF.Cos(options.PlanarAngle * MathF.PI / 180.0f);
            var flat = new List<List<int>>();
            var stack = new Stack<int>();
            for (int seed = 0; seed < tris.Length; ++seed)
            {
                if (tris[seed].Degenerate || chartOf[seed] >= 0)
                    continue;
                var id = flat.Count;
                var list = new List<int>();
                flat.Add(list);
                var seedNormal = tris[seed].Normal;
                chartOf[seed] = id;
                stack.Push(seed);
                while (stack.Count > 0)
                {
                    var t = stack.Pop();
                    list.Add(t);
                    for (int e = 0; e < 3; ++e)
                    {
                        var n = mesh.Neighbors[3 * t + e];
                        if (n < 0 || chartOf[n] >= 0)
                            continue;
                        if (Vector3.Dot(tris[n].Normal, seedNormal) < cosPlanar || Vector3.Dot(tris[n].Normal, tris[t].Normal) < cosPlanar)
                            continue;
                        chartOf[n] = id;
                        stack.Push(n);
                    }
                }
            }

            // 2. Merge narrow facets that bend around a common axis.
            var count = flat.Count;
            var parent = Enumerable.Range(0, count).ToArray();
            int Find(int x)
            {
                while (parent[x] != x)
                {
                    parent[x] = parent[parent[x]];
                    x = parent[x];
                }
                return x;
            }

            var info = new FlatInfo[count];
            for (int i = 0; i < count; ++i)
                info[i] = Describe(mesh, flat[i]);

            // Largest angle across the border of each pair of neighbouring charts.
            var pairs = new Dictionary<(int, int), float>();
            for (int t = 0; t < tris.Length; ++t)
            {
                if (chartOf[t] < 0)
                    continue;
                for (int e = 0; e < 3; ++e)
                {
                    var n = mesh.Neighbors[3 * t + e];
                    if (n < 0 || chartOf[n] < 0 || chartOf[n] == chartOf[t] || n < t)
                        continue;
                    var a = chartOf[t];
                    var b = chartOf[n];
                    var key = a < b ? (a, b) : (b, a);
                    var angle = MathF.Acos(Math.Clamp(Vector3.Dot(tris[t].Normal, tris[n].Normal), -1f, 1f));
                    pairs[key] = pairs.TryGetValue(key, out var old) ? MathF.Max(old, angle) : angle;
                }
            }

            var maxBand = options.BandAngle * MathF.PI / 180.0f;
            var sinTolerance = MathF.Sin(options.BandAxisTolerance * MathF.PI / 180.0f);
            var sets = new List<(Vector3 Normal, float Area)>[count];
            var covariance = new float[count][];
            for (int i = 0; i < count; ++i)
            {
                sets[i] = new List<(Vector3, float)> { (info[i].Normal, info[i].Area) };
                var n = info[i].Normal;
                var w = info[i].Area;
                covariance[i] = new[] { w * n.X * n.X, w * n.X * n.Y, w * n.X * n.Z, w * n.Y * n.Y, w * n.Y * n.Z, w * n.Z * n.Z };
            }
            var merged = new bool[count];

            foreach (var pair in pairs.OrderBy(p => p.Value).ThenBy(p => p.Key.Item1).ThenBy(p => p.Key.Item2))
            {
                if (pair.Value > maxBand)
                    break;
                var ra = Find(pair.Key.Item1);
                var rb = Find(pair.Key.Item2);
                if (ra == rb)
                    continue;
                bool qualifiesA = merged[ra] || info[pair.Key.Item1].Aspect <= options.BandMaxAspect;
                bool qualifiesB = merged[rb] || info[pair.Key.Item2].Aspect <= options.BandMaxAspect;
                if (!qualifiesA || !qualifiesB)
                    continue;

                var sum = new float[6];
                for (int k = 0; k < 6; ++k)
                    sum[k] = covariance[ra][k] + covariance[rb][k];
                var axis = SmallestEigenVector(sum);
                bool ok = true;
                foreach (var (normal, _) in sets[ra].Concat(sets[rb]))
                {
                    if (MathF.Abs(Vector3.Dot(normal, axis)) > sinTolerance)
                    {
                        ok = false;
                        break;
                    }
                }
                if (!ok)
                    continue;

                parent[rb] = ra;
                covariance[ra] = sum;
                sets[ra].AddRange(sets[rb]);
                merged[ra] = true;
            }

            // 3. Build the result.
            var groups = new Dictionary<int, Chart>();
            for (int i = 0; i < count; ++i)
            {
                var root = Find(i);
                if (!groups.TryGetValue(root, out var chart))
                    groups.Add(root, chart = new Chart { Kind = merged[root] ? ChartKind.Band : ChartKind.Planar });
                chart.Triangles.AddRange(flat[i]);
            }

            var result = new List<Chart>();
            foreach (var chart in groups.Values)
            {
                chart.Triangles.Sort();
                Fill(mesh, chart);
                result.Add(chart);
            }
            result.Sort((a, b) => a.Triangles[0].CompareTo(b.Triangles[0]));
            return result;
        }

        /// <summary>Computes area, area weighted normal and centroid of the chart.</summary>
        public static void Fill(TriMesh mesh, Chart chart)
        {
            var normal = Vector3.Zero;
            var centroid = Vector3.Zero;
            float area = 0;
            foreach (var t in chart.Triangles)
            {
                var tri = mesh.Tris[t];
                if (tri.Degenerate)
                    continue;
                normal += tri.Normal * tri.Area;
                centroid += (mesh.Position(t, 0) + mesh.Position(t, 1) + mesh.Position(t, 2)) / 3.0f * tri.Area;
                area += tri.Area;
            }
            chart.Area = area;
            chart.Normal = normal.LengthSquared() > 1e-18f ? Vector3.Normalize(normal) : Vector3.UnitZ;
            chart.Centroid = area > 0 ? centroid / area : Vector3.Zero;
        }

        private struct FlatInfo
        {
            public Vector3 Normal;
            public float Area;
            public float Aspect;
        }

        private static FlatInfo Describe(TriMesh mesh, List<int> triangles)
        {
            var chart = new Chart { Triangles = triangles };
            Fill(mesh, chart);
            var coords = ChartUnfolder.Unfold(mesh, triangles, ChartKind.Planar, chart.Normal).Coords;
            var rect = OrientedRect2.MinArea(coords);
            var longSide = MathF.Max(rect.SizeU, rect.SizeV);
            var shortSide = MathF.Min(rect.SizeU, rect.SizeV);
            return new FlatInfo { Normal = chart.Normal, Area = chart.Area, Aspect = longSide > 1e-12f ? shortSide / longSide : 1.0f };
        }

        /// <summary>Eigenvector of the smallest eigenvalue of a symmetric matrix given as xx, xy, xz, yy, yz, zz.</summary>
        public static Vector3 SmallestEigenVector(float[] m)
        {
            var a = new double[3, 3]
            {
                { m[0], m[1], m[2] },
                { m[1], m[3], m[4] },
                { m[2], m[4], m[5] },
            };
            var v = new double[3, 3] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            for (int sweep = 0; sweep < 32; ++sweep)
            {
                double off = Math.Abs(a[0, 1]) + Math.Abs(a[0, 2]) + Math.Abs(a[1, 2]);
                if (off < 1e-14)
                    break;
                for (int p = 0; p < 2; ++p)
                {
                    for (int q = p + 1; q < 3; ++q)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300)
                            continue;
                        double theta = (a[q, q] - a[p, p]) / (2.0 * a[p, q]);
                        double t = Math.Sign(theta == 0 ? 1 : theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                        double c = 1.0 / Math.Sqrt(t * t + 1.0);
                        double s = t * c;
                        for (int k = 0; k < 3; ++k)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < 3; ++k)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < 3; ++k)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq;
                            v[k, q] = s * vkp + c * vkq;
                        }
                    }
                }
            }
            int best = 0;
            for (int i = 1; i < 3; ++i)
                if (a[i, i] < a[best, best])
                    best = i;
            var result = new Vector3((float)v[0, best], (float)v[1, best], (float)v[2, best]);
            return result.LengthSquared() > 0 ? Vector3.Normalize(result) : Vector3.UnitZ;
        }
    }
}

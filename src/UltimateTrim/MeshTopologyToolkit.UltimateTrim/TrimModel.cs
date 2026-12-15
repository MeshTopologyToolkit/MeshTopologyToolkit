using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>World space geometry of a model for the tools that inspect a mapping: picking charts, outlines and UV previews.</summary>
    public sealed class TrimModel
    {
        private readonly FileContainer _container;
        private readonly Dictionary<int, TriMesh> _meshes = new Dictionary<int, TriMesh>();

        public TrimModel(FileContainer container)
        {
            _container = container;
            var worlds = TrimUnwrapper.GetWorldMatrices(container);
            for (int m = 0; m < container.Meshes.Count; ++m)
            {
                var mesh = container.Meshes[m];
                if (!TrimUnwrapper.CanUnwrap(mesh))
                    continue;
                _meshes[m] = new TriMesh(mesh, worlds.TryGetValue(mesh, out var world) ? world : Matrix4x4.Identity);
            }
        }

        /// <summary>The nearest triangle hit by the ray, or null.</summary>
        public (int Mesh, int Triangle, float Distance)? Raycast(Vector3 origin, Vector3 direction)
        {
            (int, int, float)? best = null;
            foreach (var (m, mesh) in _meshes)
            {
                for (int t = 0; t < mesh.TriangleCount; ++t)
                {
                    if (mesh.Tris[t].Degenerate)
                        continue;
                    if (RayTriangle(origin, direction, mesh.Position(t, 0), mesh.Position(t, 1), mesh.Position(t, 2), out var distance)
                        && (best == null || distance < best.Value.Item3))
                        best = (m, t, distance);
                }
            }
            return best;
        }

        /// <summary>The chart that contains a triangle.</summary>
        public static ChartMapping? FindChart(TrimMapping mapping, int mesh, int triangle)
        {
            foreach (var chart in mapping.Charts)
            {
                if (chart.Mesh != mesh)
                    continue;
                foreach (var range in chart.Triangles)
                    if (triangle >= range.Start && triangle < range.Start + range.Count)
                        return chart;
            }
            return null;
        }

        /// <summary>The border of the chart as world space segments.</summary>
        public IEnumerable<(Vector3 From, Vector3 To)> GetOutline(ChartMapping chart)
        {
            if (!_meshes.TryGetValue(chart.Mesh, out var mesh))
                yield break;
            var inChart = new HashSet<int>(chart.EnumerateTriangles());
            foreach (var t in inChart)
            {
                if (t < 0 || t >= mesh.TriangleCount || mesh.Tris[t].Degenerate)
                    continue;
                for (int e = 0; e < 3; ++e)
                {
                    var n = mesh.Neighbors[3 * t + e];
                    if (n >= 0 && inChart.Contains(n))
                        continue;
                    yield return (mesh.Position(t, e), mesh.Position(t, (e + 1) % 3));
                }
            }
        }

        /// <summary>The UV triangles (three points each) that the chart gets with its current settings.</summary>
        public IEnumerable<Vector2[]> GetUvTriangles(ChartMapping chart, TrimGenerationArguments args, UnwrapOptions? options = null)
        {
            if (!_meshes.TryGetValue(chart.Mesh, out var mesh))
                return Enumerable.Empty<Vector2[]>();
            return new ChartBaker(mesh, chart, args, options ?? new UnwrapOptions()).GetUvTriangles();
        }

        /// <summary>Re-detects the mesh area of a chart: finds a new orientation and trim for the current kind and triangles.</summary>
        public void Refit(ChartMapping chart, TrimGenerationArguments args)
        {
            if (!_meshes.TryGetValue(chart.Mesh, out var mesh))
                return;
            var triangles = chart.EnumerateTriangles().ToList();
            var detected = new Chart { Triangles = triangles, Kind = chart.Kind };
            ChartSegmenter.Fill(mesh, detected);
            var layout = ChartUnfolder.Unfold(mesh, triangles, chart.Kind, detected.Normal);
            chart.Centroid = new[] { detected.Centroid.X, detected.Centroid.Y, detected.Centroid.Z };
            chart.Normal = new[] { detected.Normal.X, detected.Normal.Y, detected.Normal.Z };
            chart.Area = detected.Area;
            chart.Rotation = 0;
            chart.FlipU = false;
            chart.FlipV = false;
            TrimFitter.Fit(chart, layout, detected.Area, args);
        }

        /// <summary>Merges charts of one mesh into a single chart of the given kind and fits it.</summary>
        public ChartMapping Merge(IReadOnlyList<ChartMapping> charts, ChartKind kind, TrimGenerationArguments args)
        {
            var first = charts[0];
            var merged = first.Clone();
            merged.Triangles = ChartMapping.ToRanges(charts.SelectMany(c => c.EnumerateTriangles()));
            merged.Kind = kind;
            merged.Locked = true;
            Refit(merged, args);
            return merged;
        }

        /// <summary>Re-segments a chart with tighter angles. Returns the parts, or only the chart itself when it can't be split.</summary>
        public List<ChartMapping> Split(ChartMapping chart, UnwrapOptions options, TrimGenerationArguments args)
        {
            if (!_meshes.TryGetValue(chart.Mesh, out var mesh))
                return new List<ChartMapping> { chart };
            var triangles = new HashSet<int>(chart.EnumerateTriangles());
            // Restrict the neighbourhood to the chart by working on a copy of the adjacency.
            var restricted = mesh.Restrict(triangles);
            var parts = ChartSegmenter.Segment(restricted, new UnwrapOptions
            {
                PlanarAngle = options.PlanarAngle,
                BandAngle = 0,
                BandAxisTolerance = options.BandAxisTolerance,
                BandMaxAspect = options.BandMaxAspect,
            });
            var result = new List<ChartMapping>();
            foreach (var part in parts)
            {
                var mapping = chart.Clone();
                mapping.Kind = part.Kind;
                mapping.Triangles = ChartMapping.ToRanges(part.Triangles);
                Refit(mapping, args);
                result.Add(mapping);
            }
            return result.Count == 0 ? new List<ChartMapping> { chart } : result;
        }

        private static bool RayTriangle(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c, out float distance)
        {
            distance = 0;
            var e1 = b - a;
            var e2 = c - a;
            var p = Vector3.Cross(direction, e2);
            var det = Vector3.Dot(e1, p);
            if (MathF.Abs(det) < 1e-12f)
                return false;
            var inv = 1.0f / det;
            var s = origin - a;
            var u = Vector3.Dot(s, p) * inv;
            if (u < 0 || u > 1)
                return false;
            var q = Vector3.Cross(s, e1);
            var v = Vector3.Dot(direction, q) * inv;
            if (v < 0 || u + v > 1)
                return false;
            distance = Vector3.Dot(e2, q) * inv;
            return distance > 0;
        }
    }
}

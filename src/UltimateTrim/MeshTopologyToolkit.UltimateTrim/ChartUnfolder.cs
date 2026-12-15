using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    internal sealed class UnfoldResult
    {
        /// <summary>2D coordinates in world units of the three corners of each chart triangle: 3*i+k for corner k of triangle i.</summary>
        public Vector2[] Coords = Array.Empty<Vector2>();

        /// <summary>The direction of world up in the 2D layout (area weighted, not normalized). Zero for horizontal surfaces.</summary>
        public Vector2 Up;
    }

    /// <summary>Turns a chart into a flat 2D layout in world units.</summary>
    internal static class ChartUnfolder
    {
        public static UnfoldResult Unfold(TriMesh mesh, IReadOnlyList<int> triangles, ChartKind kind, Vector3 chartNormal)
        {
            var result = kind == ChartKind.Band ? UnrollBand(mesh, triangles) : Project(mesh, triangles, kind == ChartKind.Fallback ? DominantAxis(chartNormal) : chartNormal);
            result.Up = ComputeUp(mesh, triangles, result.Coords);
            return result;
        }

        private static Vector3 DominantAxis(Vector3 n)
        {
            var ax = MathF.Abs(n.X);
            var ay = MathF.Abs(n.Y);
            var az = MathF.Abs(n.Z);
            if (ax >= ay && ax >= az)
                return new Vector3(MathF.Sign(n.X), 0, 0);
            if (ay >= az)
                return new Vector3(0, MathF.Sign(n.Y), 0);
            return new Vector3(0, 0, MathF.Sign(n.Z));
        }

        /// <summary>The basis of the plane with the given normal: x to the right and y up when seen from the normal side.</summary>
        public static (Vector3 X, Vector3 Y) PlaneBasis(Vector3 normal)
        {
            var up = MathF.Abs(normal.Y) > 0.99f ? Vector3.UnitZ * (normal.Y > 0 ? -1.0f : 1.0f) : Vector3.UnitY;
            var x = Vector3.Normalize(Vector3.Cross(up, normal));
            var y = Vector3.Cross(normal, x);
            return (x, y);
        }

        private static UnfoldResult Project(TriMesh mesh, IReadOnlyList<int> triangles, Vector3 normal)
        {
            normal = normal.LengthSquared() > 0 ? Vector3.Normalize(normal) : Vector3.UnitZ;
            var (bx, by) = PlaneBasis(normal);
            var coords = new Vector2[triangles.Count * 3];
            for (int i = 0; i < triangles.Count; ++i)
                for (int k = 0; k < 3; ++k)
                {
                    var p = mesh.Position(triangles[i], k);
                    coords[3 * i + k] = new Vector2(Vector3.Dot(p, bx), Vector3.Dot(p, by));
                }
            return new UnfoldResult { Coords = coords };
        }

        private static UnfoldResult UnrollBand(TriMesh mesh, IReadOnlyList<int> triangles)
        {
            var local = new Dictionary<int, int>(triangles.Count);
            for (int i = 0; i < triangles.Count; ++i)
                local[triangles[i]] = i;

            var coords = new Vector2[triangles.Count * 3];
            var placed = new bool[triangles.Count];
            var queue = new Queue<int>();
            float offsetX = 0;

            for (int seed = 0; seed < triangles.Count; ++seed)
            {
                if (placed[seed] || mesh.Tris[triangles[seed]].Degenerate)
                    continue;

                // Place the seed triangle.
                {
                    var t = triangles[seed];
                    var p0 = mesh.Position(t, 0);
                    var e1 = mesh.Position(t, 1) - p0;
                    var e2 = mesh.Position(t, 2) - p0;
                    var l1 = e1.Length();
                    var x = Vector3.Dot(e2, e1) / l1;
                    var y = MathF.Sqrt(MathF.Max(e2.LengthSquared() - x * x, 0));
                    coords[3 * seed + 0] = new Vector2(0, 0);
                    coords[3 * seed + 1] = new Vector2(l1, 0);
                    coords[3 * seed + 2] = new Vector2(x, y);
                    placed[seed] = true;
                }
                var component = new List<int> { seed };
                queue.Enqueue(seed);
                while (queue.Count > 0)
                {
                    var li = queue.Dequeue();
                    var t = triangles[li];
                    for (int e = 0; e < 3; ++e)
                    {
                        var n = mesh.Neighbors[3 * t + e];
                        if (n < 0 || !local.TryGetValue(n, out var ni) || placed[ni])
                            continue;
                        var va = mesh.Tris[t].Vertex(e);
                        var vb = mesh.Tris[t].Vertex((e + 1) % 3);
                        var ca = mesh.CornerOfVertex(n, va);
                        var cb = mesh.CornerOfVertex(n, vb);
                        if (ca < 0 || cb < 0)
                            continue;
                        var cw = 3 - ca - cb;
                        var u = coords[3 * li + e];
                        var v = coords[3 * li + (e + 1) % 3];
                        var opposite = coords[3 * li + (e + 2) % 3];
                        var pu = mesh.Vertices[va];
                        var pv = mesh.Vertices[vb];
                        var pw = mesh.Position(n, cw);
                        var length = (pv - pu).Length();
                        var dir = (v - u) / Math.Max(length, 1e-12f);
                        var perp = new Vector2(-dir.Y, dir.X);
                        var d = (pw - pu).Length();
                        var f = (pw - pv).Length();
                        var s = (d * d - f * f + length * length) / (2 * length);
                        var h = MathF.Sqrt(MathF.Max(d * d - s * s, 0));
                        var side = Vector2.Dot(opposite - u, perp) >= 0 ? -1.0f : 1.0f;
                        coords[3 * ni + ca] = u;
                        coords[3 * ni + cb] = v;
                        coords[3 * ni + cw] = u + dir * s + perp * (side * h);
                        placed[ni] = true;
                        component.Add(ni);
                        queue.Enqueue(ni);
                    }
                }

                // Put every connected piece to the right of the previous one.
                var min = new Vector2(float.MaxValue);
                var max = new Vector2(float.MinValue);
                foreach (var ci in component)
                    for (int k = 0; k < 3; ++k)
                    {
                        min = Vector2.Min(min, coords[3 * ci + k]);
                        max = Vector2.Max(max, coords[3 * ci + k]);
                    }
                var shift = new Vector2(offsetX - min.X, 0);
                foreach (var ci in component)
                    for (int k = 0; k < 3; ++k)
                        coords[3 * ci + k] += shift;
                offsetX += (max.X - min.X) + 0.01f * Math.Max(max.X - min.X, 1e-3f);
            }
            return new UnfoldResult { Coords = coords };
        }

        private static Vector2 ComputeUp(TriMesh mesh, IReadOnlyList<int> triangles, Vector2[] coords)
        {
            var up = Vector3.UnitY;
            var sum = Vector2.Zero;
            for (int i = 0; i < triangles.Count; ++i)
            {
                var tri = mesh.Tris[triangles[i]];
                if (tri.Degenerate)
                    continue;
                var p0 = mesh.Position(triangles[i], 0);
                var e1 = mesh.Position(triangles[i], 1) - p0;
                var e2 = mesh.Position(triangles[i], 2) - p0;
                var f1 = coords[3 * i + 1] - coords[3 * i];
                var f2 = coords[3 * i + 2] - coords[3 * i];
                float g11 = Vector3.Dot(e1, e1), g12 = Vector3.Dot(e1, e2), g22 = Vector3.Dot(e2, e2);
                float r1 = Vector3.Dot(up, e1), r2 = Vector3.Dot(up, e2);
                var det = g11 * g22 - g12 * g12;
                if (!(MathF.Abs(det) > 1e-18f))
                    continue;
                var alpha = (r1 * g22 - r2 * g12) / det;
                var beta = (r2 * g11 - r1 * g12) / det;
                sum += (f1 * alpha + f2 * beta) * tri.Area;
            }
            return sum;
        }
    }
}

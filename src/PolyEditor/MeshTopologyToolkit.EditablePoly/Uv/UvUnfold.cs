using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// Unfolding by least squares conformal maps (LSCM): each chart is flattened with as little angle distortion as possible,
/// then the charts get a common texel density and are packed.
/// </summary>
public static class UvUnfold
{
    public static (PolyMesh Mesh, IReadOnlyList<UvChart> Charts) Unfold(PolyMesh mesh, IEnumerable<int>? faces, IReadOnlySet<EdgeKey>? seams, bool useIslandSeams, float spacing, bool allowRotate = true)
    {
        var picked = faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        var result = mesh.Faces.ToArray();
        var charts = new List<UvChart>();
        bool Cut(EdgeKey edge, int f, int other) =>
            (seams != null && seams.Contains(edge)) || (useIslandSeams && !SameUv(mesh, edge, f, other));
        foreach (var group in BuildCharts(mesh, picked, Cut))
        {
            var list = group.OrderBy(f => f).ToList();
            var uv = SolveChart(mesh, list, Cut);
            if (uv == null)
            {
                // Closed or degenerate: fall back to a planar projection of the chart.
                var fallback = UvFlatten.Flatten(mesh, list, 180f, null, 0f, false).Mesh;
                foreach (var f in list)
                    result[f] = fallback.Faces[f];
            }
            else
            {
                foreach (var f in list)
                    result[f] = mesh.Faces[f].WithUv(uv[f]);
            }
            charts.Add(new UvChart(list));
        }
        var unfolded = new PolyMesh(mesh.Positions, result);
        return (UvPack.NormalizeDensity(unfolded, charts, spacing, allowRotate), charts);
    }

    // ---- charts ----

    private static List<List<int>> BuildCharts(PolyMesh mesh, HashSet<int> picked, Func<EdgeKey, int, int, bool> cut)
    {
        var topology = mesh.Topology;
        var charts = Components(mesh, picked, cut, 1f);
        // A chart without a border (a closed surface) cannot be flattened: cut it by the angle between polygons.
        var result = new List<List<int>>();
        foreach (var chart in charts)
        {
            var set = chart.ToHashSet();
            bool hasBorder = chart.Any(f =>
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                {
                    var users = topology.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count]));
                    if (users.Count < 2 || users.Any(u => !set.Contains(u)))
                        return true;
                }
                return false;
            });
            if (hasBorder)
                result.Add(chart);
            else
                result.AddRange(Components(mesh, set, (_, _, _) => false, MathF.Cos(60f * MathF.PI / 180f)));
        }
        return result;
    }

    private static List<List<int>> Components(PolyMesh mesh, HashSet<int> picked, Func<EdgeKey, int, int, bool> cut, float minCos)
    {
        var topology = mesh.Topology;
        var seen = new HashSet<int>();
        var charts = new List<List<int>>();
        foreach (var start in picked.OrderBy(f => f))
        {
            if (!seen.Add(start))
                continue;
            var group = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                group.Add(f);
                var vs = mesh.Faces[f].Vertices;
                var nf = Vector3.Normalize(topology.FaceNormalVector(f));
                for (int i = 0; i < vs.Count; ++i)
                {
                    var edge = new EdgeKey(vs[i], vs[(i + 1) % vs.Count]);
                    foreach (var other in topology.FacesOfEdge(edge))
                    {
                        if (other == f || !picked.Contains(other) || seen.Contains(other) || cut(edge, f, other))
                            continue;
                        if (minCos < 1f && Vector3.Dot(nf, Vector3.Normalize(topology.FaceNormalVector(other))) < minCos)
                            continue;
                        seen.Add(other);
                        stack.Push(other);
                    }
                }
            }
            charts.Add(group);
        }
        return charts;
    }

    private static bool SameUv(PolyMesh mesh, EdgeKey edge, int f, int g)
    {
        Vector2? Uv(PolyFace face, int vertex)
        {
            for (int i = 0; i < face.Count; ++i)
                if (face.Vertices[i] == vertex)
                    return face.Uv[i];
            return null;
        }
        return Uv(mesh.Faces[f], edge.A) is { } a1 && Uv(mesh.Faces[g], edge.A) is { } a2 && Vector2.Distance(a1, a2) < 1e-5f
            && Uv(mesh.Faces[f], edge.B) is { } b1 && Uv(mesh.Faces[g], edge.B) is { } b2 && Vector2.Distance(b1, b2) < 1e-5f;
    }

    // ---- the solver ----

    /// <summary>The UV of every corner of the chart's polygons (keyed by polygon), or null when the chart cannot be solved.</summary>
    private static Dictionary<int, IReadOnlyList<Vector2>>? SolveChart(PolyMesh mesh, List<int> faces, Func<EdgeKey, int, int, bool> userCut)
    {
        var topology = mesh.Topology;
        var inChart = faces.ToHashSet();
        var extraCuts = new HashSet<EdgeKey>();
        bool Cut(EdgeKey edge, int f, int g) => userCut(edge, f, g) || extraCuts.Contains(edge);

        // Local vertices: the corners around a vertex that are joined through uncut edges are one vertex of the chart.
        int[] cornerBase = new int[mesh.Faces.Count];
        int cornerCount = 0;
        foreach (var f in faces)
        {
            cornerBase[f] = cornerCount;
            cornerCount += mesh.Faces[f].Count;
        }
        int[] root = new int[0];
        List<int> vertexOfLocal = new();
        int[] localOfCorner = new int[0];
        void BuildLocal()
        {
            root = Enumerable.Range(0, cornerCount).ToArray();
            int Find(int i)
            {
                while (root[i] != i)
                    i = root[i] = root[root[i]];
                return i;
            }
            int CornerOf(int f, int vertex) => cornerBase[f] + mesh.Faces[f].Vertices.ToList().IndexOf(vertex);
            foreach (var f in faces)
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                {
                    int a = vs[i], b = vs[(i + 1) % vs.Count];
                    var edge = new EdgeKey(a, b);
                    foreach (var g in topology.FacesOfEdge(edge))
                    {
                        if (g == f || !inChart.Contains(g) || Cut(edge, f, g))
                            continue;
                        root[Find(CornerOf(f, a))] = Find(CornerOf(g, a));
                        root[Find(CornerOf(f, b))] = Find(CornerOf(g, b));
                    }
                }
            }
            var ids = new Dictionary<int, int>();
            vertexOfLocal = new List<int>();
            localOfCorner = new int[cornerCount];
            foreach (var f in faces)
                for (int i = 0; i < mesh.Faces[f].Count; ++i)
                {
                    int r = Find(cornerBase[f] + i);
                    if (!ids.TryGetValue(r, out var id))
                    {
                        id = vertexOfLocal.Count;
                        ids[r] = id;
                        vertexOfLocal.Add(mesh.Faces[f].Vertices[i]);
                    }
                    localOfCorner[cornerBase[f] + i] = id;
                }
        }
        BuildLocal();

        // A chart with more than one border loop (a tube) is cut along the shortest path between two loops, so it becomes a disk.
        for (int attempt = 0; attempt < 8; ++attempt)
        {
            var loops = BorderLoops(mesh, faces, cornerBase, () => localOfCorner, vertexOfLocal.Count);
            if (loops.Count < 2)
                break;
            var path = ShortestCut(mesh, faces, inChart, loops, vertexOfLocal, Cut);
            if (path == null)
                break;
            foreach (var edge in path)
                extraCuts.Add(edge);
            BuildLocal();
        }

        var vertexIds = Enumerable.Range(0, vertexOfLocal.Count).ToList();
        if (vertexIds.Count < 3)
            return null;
        Vector3 Position(int localId) => mesh.Positions[vertexOfLocal[localId]];

        // Fan triangles of the polygons, with their coordinates in the plane of each triangle.
        var triangles = new List<(int A, int B, int C, Vector2 Pa, Vector2 Pb, Vector2 Pc)>();
        double area3 = 0;
        foreach (var f in faces)
        {
            var vs = mesh.Faces[f].Vertices;
            for (int i = 1; i + 1 < vs.Count; ++i)
            {
                var p1 = mesh.Positions[vs[0]];
                var p2 = mesh.Positions[vs[i]];
                var p3 = mesh.Positions[vs[i + 1]];
                var e = p2 - p1;
                float len = e.Length();
                if (len < 1e-9f)
                    continue;
                var dir = e / len;
                var cross = Vector3.Cross(e, p3 - p1).Length();
                if (cross < 1e-12f)
                    continue;
                var q3 = new Vector2(Vector3.Dot(p3 - p1, dir), cross / len);
                triangles.Add((localOfCorner[cornerBase[f]], localOfCorner[cornerBase[f] + i], localOfCorner[cornerBase[f] + i + 1], Vector2.Zero, new Vector2(len, 0), q3));
                area3 += cross * 0.5;
            }
        }
        if (triangles.Count == 0)
            return null;

        // Pin the two vertices that are farthest apart.
        int first = 0;
        int Farthest(int from)
        {
            int best = from;
            float bestDistance = -1f;
            for (int i = 0; i < vertexIds.Count; ++i)
            {
                float d = Vector3.DistanceSquared(Position(i), Position(from));
                if (d > bestDistance)
                {
                    bestDistance = d;
                    best = i;
                }
            }
            return best;
        }
        int pinA = Farthest(first);
        int pinB = Farthest(pinA);
        if (pinA == pinB)
            return null;
        float pinDistance = Vector3.Distance(Position(pinA), Position(pinB));

        int n = vertexIds.Count;
        // Unknown index of vertex i: free vertices get consecutive columns, u at 2k and v at 2k + 1.
        var column = new int[n];
        Array.Fill(column, -1);
        int free = 0;
        for (int i = 0; i < n; ++i)
            if (i != pinA && i != pinB)
                column[i] = free++;
        if (free == 0)
            return null;

        var x = new double[2 * free];
        // The rows of A (two per triangle: real and imaginary part) and the right hand side from the pinned vertices.
        var rows = new List<(int[] Cols, double[] Vals)>();
        var rhs = new List<double>();
        double pinnedU(int i) => i == pinA ? 0 : pinDistance;
        foreach (var t in triangles)
        {
            double dt = Math.Abs((double)(t.Pb.X - t.Pa.X) * (t.Pc.Y - t.Pa.Y) - (double)(t.Pc.X - t.Pa.X) * (t.Pb.Y - t.Pa.Y));
            double scale = 1.0 / Math.Sqrt(dt);
            // W1 = z3 - z2, W2 = z1 - z3, W3 = z2 - z1.
            var w = new (double R, double I)[]
            {
                (t.Pc.X - t.Pb.X, t.Pc.Y - t.Pb.Y),
                (t.Pa.X - t.Pc.X, t.Pa.Y - t.Pc.Y),
                (t.Pb.X - t.Pa.X, t.Pb.Y - t.Pa.Y),
            };
            var ids = new[] { t.A, t.B, t.C };
            var colsRe = new List<int>();
            var valsRe = new List<double>();
            var colsIm = new List<int>();
            var valsIm = new List<double>();
            double constantRe = 0, constantIm = 0;
            for (int j = 0; j < 3; ++j)
            {
                double wr = w[j].R * scale, wi = w[j].I * scale;
                int vtx = ids[j];
                if (column[vtx] < 0)
                {
                    // Pinned: u = pinnedU, v = 0, moves to the right hand side.
                    double u = pinnedU(vtx);
                    constantRe += wr * u;
                    constantIm += wi * u;
                }
                else
                {
                    int cu = 2 * column[vtx], cv = cu + 1;
                    // real = wr*u - wi*v ; imag = wr*v + wi*u
                    colsRe.Add(cu); valsRe.Add(wr);
                    colsRe.Add(cv); valsRe.Add(-wi);
                    colsIm.Add(cv); valsIm.Add(wr);
                    colsIm.Add(cu); valsIm.Add(wi);
                }
            }
            rows.Add((colsRe.ToArray(), valsRe.ToArray()));
            rhs.Add(-constantRe);
            rows.Add((colsIm.ToArray(), valsIm.ToArray()));
            rhs.Add(-constantIm);
        }

        // Warm start: a planar projection of the chart on its average plane.
        var normal = Vector3.Zero;
        foreach (var f in faces)
            normal += mesh.Topology.FaceNormalVector(f);
        normal = MeshEdit.SafeNormalize(normal, Vector3.UnitY);
        var ax = Vector3.Normalize(Position(pinB) - Position(pinA));
        ax = MeshEdit.SafeNormalize(ax - normal * Vector3.Dot(ax, normal), Vector3.UnitX);
        var ay = Vector3.Cross(normal, ax);
        for (int i = 0; i < n; ++i)
        {
            if (column[i] < 0)
                continue;
            var d = Position(i) - Position(pinA);
            x[2 * column[i]] = Vector3.Dot(d, ax);
            x[2 * column[i] + 1] = Vector3.Dot(d, ay);
        }

        Cgnr(rows, rhs, x, 4000);

        var uv = new Vector2[n];
        for (int i = 0; i < n; ++i)
            uv[i] = column[i] < 0 ? new Vector2((float)pinnedU(i), 0f) : new Vector2((float)x[2 * column[i]], (float)x[2 * column[i] + 1]);
        if (uv.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y)))
            return null;

        // Orientation: the map must keep the winding (positive area for counter-clockwise polygons).
        double signed = 0, areaUv = 0;
        foreach (var t in triangles)
        {
            var a = uv[t.A]; var b = uv[t.B]; var c = uv[t.C];
            double s = (b.X - a.X) * (double)(c.Y - a.Y) - (c.X - a.X) * (double)(b.Y - a.Y);
            signed += s;
            areaUv += Math.Abs(s) * 0.5;
        }
        if (areaUv < 1e-18)
            return null;
        float flip = signed < 0 ? -1f : 1f;
        // Scale to the world area of the chart.
        float scaleToArea = (float)Math.Sqrt(area3 / areaUv);
        for (int i = 0; i < n; ++i)
            uv[i] = new Vector2(uv[i].X, uv[i].Y * flip) * scaleToArea;

        // Turn the chart so that its bounding box is as small as possible (a rectangle comes out axis aligned).
        float bestAngle = 0f, bestArea = float.MaxValue;
        for (int degrees = 0; degrees < 90; ++degrees)
        {
            float angle = degrees * MathF.PI / 180f, cos = MathF.Cos(angle), sin = MathF.Sin(angle);
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var p in uv)
            {
                float x2 = p.X * cos - p.Y * sin, y2 = p.X * sin + p.Y * cos;
                minX = MathF.Min(minX, x2); maxX = MathF.Max(maxX, x2);
                minY = MathF.Min(minY, y2); maxY = MathF.Max(maxY, y2);
            }
            float box = (maxX - minX) * (maxY - minY);
            if (box < bestArea - 1e-9f)
            {
                bestArea = box;
                bestAngle = angle;
            }
        }
        float c0 = MathF.Cos(bestAngle), s0 = MathF.Sin(bestAngle);
        for (int i = 0; i < n; ++i)
            uv[i] = new Vector2(uv[i].X * c0 - uv[i].Y * s0, uv[i].X * s0 + uv[i].Y * c0);

        var map = new Dictionary<int, IReadOnlyList<Vector2>>();
        foreach (var f in faces)
            map[f] = Enumerable.Range(0, mesh.Faces[f].Count).Select(i => uv[localOfCorner[cornerBase[f] + i]]).ToList();
        return map;
    }

    /// <summary>The border loops of the chart as sets of local vertices (edges used by only one polygon of the chart).</summary>
    private static List<HashSet<int>> BorderLoops(PolyMesh mesh, List<int> faces, int[] cornerBase, Func<int[]> localOfCorner, int localCount)
    {
        var local = localOfCorner();
        var uses = new Dictionary<(int, int), int>();
        foreach (var f in faces)
        {
            int count = mesh.Faces[f].Count;
            for (int i = 0; i < count; ++i)
            {
                int a = local[cornerBase[f] + i], b = local[cornerBase[f] + (i + 1) % count];
                var key = a < b ? (a, b) : (b, a);
                uses[key] = uses.GetValueOrDefault(key) + 1;
            }
        }
        var parent = Enumerable.Range(0, localCount).ToArray();
        int Find(int i)
        {
            while (parent[i] != i)
                i = parent[i] = parent[parent[i]];
            return i;
        }
        var onBorder = new HashSet<int>();
        foreach (var ((a, b), count) in uses)
        {
            if (count != 1)
                continue;
            onBorder.Add(a);
            onBorder.Add(b);
            parent[Find(a)] = Find(b);
        }
        return onBorder.GroupBy(Find).Select(g => g.ToHashSet()).ToList();
    }

    /// <summary>The edges of the shortest path (through interior vertices) from the first border loop to another one.</summary>
    private static List<EdgeKey>? ShortestCut(PolyMesh mesh, List<int> faces, HashSet<int> inChart, List<HashSet<int>> loops, List<int> vertexOfLocal, Func<EdgeKey, int, int, bool> cut)
    {
        // Work on original vertices: the vertices of each loop.
        var loopOf = new Dictionary<int, int>();
        for (int l = 0; l < loops.Count; ++l)
            foreach (var local in loops[l])
                loopOf.TryAdd(vertexOfLocal[local], l);
        var topology = mesh.Topology;
        var neighbours = new Dictionary<int, HashSet<int>>();
        foreach (var f in faces)
        {
            var vs = mesh.Faces[f].Vertices;
            for (int i = 0; i < vs.Count; ++i)
            {
                int a = vs[i], b = vs[(i + 1) % vs.Count];
                if (!neighbours.TryGetValue(a, out var na)) neighbours[a] = na = new HashSet<int>();
                if (!neighbours.TryGetValue(b, out var nb)) neighbours[b] = nb = new HashSet<int>();
                na.Add(b);
                nb.Add(a);
            }
        }
        var previous = new Dictionary<int, int>();
        var queue = new Queue<int>();
        foreach (var (vertex, loop) in loopOf)
            if (loop == 0)
            {
                previous[vertex] = -1;
                queue.Enqueue(vertex);
            }
        while (queue.Count > 0)
        {
            int v = queue.Dequeue();
            foreach (var w in neighbours[v])
            {
                if (previous.ContainsKey(w))
                    continue;
                if (loopOf.TryGetValue(w, out var loop))
                {
                    if (loop == 0)
                        continue;
                    // Reached another loop: walk back.
                    var path = new List<EdgeKey> { new EdgeKey(v, w) };
                    for (int cur = v; previous[cur] != -1; cur = previous[cur])
                        path.Add(new EdgeKey(cur, previous[cur]));
                    return path;
                }
                previous[w] = v;
                queue.Enqueue(w);
            }
        }
        return null;
    }

    /// <summary>Conjugate gradient on the normal equations: minimizes |A x - b|.</summary>
    private static void Cgnr(List<(int[] Cols, double[] Vals)> rows, List<double> b, double[] x, int maxIterations)
    {
        int m = rows.Count, n = x.Length;
        var r = new double[m];
        for (int i = 0; i < m; ++i)
        {
            double s = b[i];
            var (cols, vals) = rows[i];
            for (int k = 0; k < cols.Length; ++k)
                s -= vals[k] * x[cols[k]];
            r[i] = s;
        }
        var z = Multiply(rows, r, n);
        var p = (double[])z.Clone();
        double zz = Dot(z, z);
        double initial = zz;
        for (int iteration = 0; iteration < maxIterations && zz > 1e-24 * Math.Max(initial, 1e-30); ++iteration)
        {
            var w = new double[m];
            for (int i = 0; i < m; ++i)
            {
                double s = 0;
                var (cols, vals) = rows[i];
                for (int k = 0; k < cols.Length; ++k)
                    s += vals[k] * p[cols[k]];
                w[i] = s;
            }
            double ww = Dot(w, w);
            if (ww < 1e-300)
                break;
            double alpha = zz / ww;
            for (int i = 0; i < n; ++i)
                x[i] += alpha * p[i];
            for (int i = 0; i < m; ++i)
                r[i] -= alpha * w[i];
            z = Multiply(rows, r, n);
            double zzNew = Dot(z, z);
            double beta = zzNew / zz;
            zz = zzNew;
            for (int i = 0; i < n; ++i)
                p[i] = z[i] + beta * p[i];
        }
    }

    private static double[] Multiply(List<(int[] Cols, double[] Vals)> rows, double[] y, int n)
    {
        var result = new double[n];
        for (int i = 0; i < rows.Count; ++i)
        {
            var (cols, vals) = rows[i];
            for (int k = 0; k < cols.Length; ++k)
                result[cols[k]] += vals[k] * y[i];
        }
        return result;
    }

    private static double Dot(double[] a, double[] b)
    {
        double s = 0;
        for (int i = 0; i < a.Length; ++i)
            s += a[i] * b[i];
        return s;
    }
}

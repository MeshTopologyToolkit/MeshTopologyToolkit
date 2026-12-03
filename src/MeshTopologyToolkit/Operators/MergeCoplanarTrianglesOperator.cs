using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace MeshTopologyToolkit.Operators
{
    /// <summary>
    /// Reduces the triangle count of finely sliced meshes (for example BSP levels): connected coplanar triangles whose vertex attributes
    /// (UVs, normals, colors, ...) vary linearly across them are merged into polygons with holes, redundant vertices on straight edges are removed,
    /// and every polygon is triangulated again.
    /// Vertices that another surface needs on a shared edge are kept, so no T-junctions are introduced.
    /// </summary>
    public class MergeCoplanarTrianglesOperator : ContentOperatorBase
    {
        /// <summary>Distance below which positions are the same point and below which a point is on an edge or a plane.</summary>
        public float PositionEpsilon { get; set; } = 1e-4f;

        /// <summary>Triangles are coplanar when the dot product of their normals is at least 1 minus this value.</summary>
        public float PlaneAngleEpsilon { get; set; } = 1e-5f;

        /// <summary>Relative tolerance for attribute values to count as one linear function across neighbouring triangles.</summary>
        public float AttributeEpsilon { get; set; } = 1e-4f;

        public override IMesh Transform(IMesh mesh)
        {
            var source = mesh.AsUnified();
            return new Job(this, source).Run() ?? mesh;
        }

        private sealed class RingPoint
        {
            public int Pos;
            public int Vertex = -1; // The unified vertex for corners of a triangle, -1 for points that lie inside an edge.
            public int SrcA;
            public int SrcB;
            public float F;
        }

        private sealed class Tri
        {
            public readonly int[] V = new int[3];
            public readonly int[] P = new int[3];
            public Vector3 Normal;
            public double D;
            public bool Degenerate;
            public List<RingPoint> Ring = new List<RingPoint>();
            // Barycentric helpers.
            public Vector3 P0;
            public Vector3 E1;
            public Vector3 E2;
            public double D00, D01, D11, Denom;
            public int Parent;
            public double Area;
        }

        private sealed class Region
        {
            public List<Tri> Tris = new List<Tri>();
            public List<List<RingPoint>> Loops = new List<List<RingPoint>>();
            public bool Fallback;
            public Vector3 U, W;
            public List<int> Output = new List<int>();
        }

        private sealed class DrawCallWork
        {
            public MeshDrawCall Call;
            public bool IsTriangles;
            public List<Tri> Tris = new List<Tri>();
            public List<Region> Regions = new List<Region>();
        }

        private sealed class Job
        {
            private readonly MergeCoplanarTrianglesOperator _op;
            private readonly UnifiedIndexedMesh _source;
            private IMeshVertexAttribute<Vector3> _positions = null!;
            private Vector3[] _verts = Array.Empty<Vector3>();
            private readonly List<MeshAttributeKey> _keys = new List<MeshAttributeKey>();
            private readonly List<Vector4[]> _fields = new List<Vector4[]>();
            private readonly List<Vector3> _uniquePos = new List<Vector3>();
            private readonly RTree3 _tree = new RTree3();
            private int[] _posId = Array.Empty<int>();
            private readonly List<(int a, int b, float f)> _virtual = new List<(int, int, float)>();
            private int _numVerts;

            public Job(MergeCoplanarTrianglesOperator op, UnifiedIndexedMesh source)
            {
                _op = op;
                _source = source;
            }

            public IMesh? Run()
            {
                if (!_source.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out _positions))
                    return null;
                _numVerts = _positions.Count;
                if (_numVerts == 0)
                    return null;

                _verts = new Vector3[_numVerts];
                for (int i = 0; i < _numVerts; i++)
                    _verts[i] = _positions[i];

                foreach (var key in _source.GetAttributeKeys())
                {
                    if (key == MeshAttributeKey.Position)
                        continue;
                    if (!_source.TryGetAttribute<Vector4>(key, out var values) || values.Count < _numVerts)
                        return null; // Attributes that cannot be analysed: leave the mesh alone.
                    var copy = new Vector4[_numVerts];
                    for (int i = 0; i < _numVerts; i++)
                        copy[i] = values[i];
                    _keys.Add(key);
                    _fields.Add(copy);
                }

                Weld();

                var works = new List<DrawCallWork>();
                var pinnedBase = new HashSet<int>();
                foreach (var call in _source.DrawCalls)
                {
                    var work = new DrawCallWork { Call = call };
                    works.Add(work);
                    if (call.Type != MeshTopology.TriangleList && call.Type != MeshTopology.TriangleStrip && call.Type != MeshTopology.TriangleFan)
                        continue;
                    work.IsTriangles = true;
                    BuildDrawCall(work, pinnedBase);
                }

                Solve(works, pinnedBase);
                return Assemble(works);
            }

            private void Weld()
            {
                float eps = _op.PositionEpsilon;
                _posId = new int[_numVerts];
                for (int v = 0; v < _numVerts; v++)
                {
                    var p = _verts[v];
                    int found = -1;
                    foreach (var candidate in _tree.Query(new BoundingBox3(p, eps)))
                    {
                        if (Vector3.DistanceSquared(_uniquePos[candidate], p) <= eps * eps)
                        {
                            found = candidate;
                            break;
                        }
                    }
                    if (found < 0)
                    {
                        found = _tree.Insert(new BoundingBox3(p, eps));
                        _uniquePos.Add(p);
                    }
                    _posId[v] = found;
                }
            }

            #region Building regions

            private void BuildDrawCall(DrawCallWork work, HashSet<int> pinnedBase)
            {
                foreach (var face in work.Call.GetFaces(_source.Indices))
                {
                    var t = new Tri();
                    t.V[0] = face.A;
                    t.V[1] = face.B;
                    t.V[2] = face.C;
                    for (int k = 0; k < 3; k++)
                        t.P[k] = _posId[t.V[k]];
                    t.Parent = work.Tris.Count;
                    Prepare(t);
                    work.Tris.Add(t);
                }

                // Edges of every triangle including the welded points that lie inside them.
                var edges = new Dictionary<(int, int), List<int>>();
                for (int i = 0; i < work.Tris.Count; i++)
                {
                    var t = work.Tris[i];
                    if (t.Degenerate)
                        continue;
                    BuildRing(t);
                    for (int k = 0; k < t.Ring.Count; k++)
                    {
                        var key = (t.Ring[k].Pos, t.Ring[(k + 1) % t.Ring.Count].Pos);
                        if (!edges.TryGetValue(key, out var list))
                            edges.Add(key, list = new List<int>());
                        list.Add(i);
                    }
                }

                foreach (var kvp in edges)
                {
                    var (a, b) = kvp.Key;
                    if (a > b || kvp.Value.Count != 1)
                        continue;
                    if (!edges.TryGetValue((b, a), out var reverse) || reverse.Count != 1)
                        continue;
                    var ta = work.Tris[kvp.Value[0]];
                    var tb = work.Tris[reverse[0]];
                    if (Compatible(ta, tb))
                        Union(work.Tris, ta.Parent, tb.Parent);
                }

                var groups = new Dictionary<int, Region>();
                var order = new List<Region>();
                foreach (var t in work.Tris)
                {
                    int root = Find(work.Tris, t.Parent);
                    if (!groups.TryGetValue(root, out var region))
                    {
                        groups.Add(root, region = new Region());
                        order.Add(region);
                    }
                    region.Tris.Add(t);
                }

                foreach (var region in order)
                {
                    work.Regions.Add(region);
                    if (region.Tris.Count < 2 || !BuildLoops(region))
                    {
                        region.Fallback = true;
                        foreach (var t in region.Tris)
                            foreach (var p in t.P)
                                pinnedBase.Add(p);
                    }
                }
            }

            private static int Find(List<Tri> tris, int i)
            {
                while (tris[i].Parent != i)
                {
                    tris[i].Parent = tris[tris[i].Parent].Parent;
                    i = tris[i].Parent;
                }
                return i;
            }

            private static void Union(List<Tri> tris, int a, int b)
            {
                a = Find(tris, a);
                b = Find(tris, b);
                if (a != b)
                    tris[b].Parent = a;
            }

            private void Prepare(Tri t)
            {
                var p0 = _verts[t.V[0]];
                var p1 = _verts[t.V[1]];
                var p2 = _verts[t.V[2]];
                t.P0 = p0;
                t.E1 = p1 - p0;
                t.E2 = p2 - p0;
                var cross = Vector3.Cross(t.E1, t.E2);
                double len = cross.Length();
                t.Area = len * 0.5;
                t.D00 = Vector3.Dot(t.E1, t.E1);
                t.D01 = Vector3.Dot(t.E1, t.E2);
                t.D11 = Vector3.Dot(t.E2, t.E2);
                t.Denom = t.D00 * t.D11 - t.D01 * t.D01;
                t.Degenerate = t.P[0] == t.P[1] || t.P[1] == t.P[2] || t.P[0] == t.P[2]
                    || t.Area <= (double)_op.PositionEpsilon * _op.PositionEpsilon
                    || t.Denom <= 0;
                if (!t.Degenerate)
                {
                    t.Normal = cross / (float)len;
                    t.D = Vector3.Dot(t.Normal, p0);
                }
            }

            private void BuildRing(Tri t)
            {
                float eps = _op.PositionEpsilon;
                for (int k = 0; k < 3; k++)
                {
                    int next = (k + 1) % 3;
                    t.Ring.Add(new RingPoint { Pos = t.P[k], Vertex = t.V[k] });

                    var a = _uniquePos[t.P[k]];
                    var b = _uniquePos[t.P[next]];
                    var dir = b - a;
                    float len2 = dir.LengthSquared();
                    if (len2 <= 0)
                        continue;
                    float len = MathF.Sqrt(len2);
                    var box = new BoundingBox3(Vector3.Min(a, b) - new Vector3(eps), Vector3.Max(a, b) + new Vector3(eps));
                    List<(float f, int pos)>? found = null;
                    foreach (var c in _tree.Query(box))
                    {
                        if (c == t.P[0] || c == t.P[1] || c == t.P[2])
                            continue;
                        var q = _uniquePos[c];
                        float f = Vector3.Dot(q - a, dir) / len2;
                        if (f <= eps / len || f >= 1 - eps / len)
                            continue;
                        if (Vector3.DistanceSquared(q, a + dir * f) > eps * eps)
                            continue;
                        (found ??= new List<(float, int)>()).Add((f, c));
                    }
                    if (found == null)
                        continue;
                    found.Sort((x, y) => x.f.CompareTo(y.f));
                    foreach (var (f, pos) in found)
                        t.Ring.Add(new RingPoint { Pos = pos, SrcA = t.V[k], SrcB = t.V[next], F = f });
                }
            }

            private bool Compatible(Tri a, Tri b)
            {
                if (a.Degenerate || b.Degenerate)
                    return false;
                if (Vector3.Dot(a.Normal, b.Normal) < 1 - _op.PlaneAngleEpsilon)
                    return false;
                for (int k = 0; k < 3; k++)
                {
                    if (Math.Abs(Vector3.Dot(a.Normal, _verts[b.V[k]]) - a.D) > _op.PositionEpsilon)
                        return false;
                    if (Math.Abs(Vector3.Dot(b.Normal, _verts[a.V[k]]) - b.D) > _op.PositionEpsilon)
                        return false;
                }
                return FieldMatches(a, b) && FieldMatches(b, a);
            }

            // Does the linear function through the corner values of "from" reproduce the corner values of "to"?
            private bool FieldMatches(Tri from, Tri to)
            {
                float eps = _op.AttributeEpsilon;
                for (int k = 0; k < 3; k++)
                {
                    var d = _verts[to.V[k]] - from.P0;
                    double d20 = Vector3.Dot(d, from.E1);
                    double d21 = Vector3.Dot(d, from.E2);
                    float v = (float)((from.D11 * d20 - from.D01 * d21) / from.Denom);
                    float w = (float)((from.D00 * d21 - from.D01 * d20) / from.Denom);
                    float u = 1 - v - w;
                    foreach (var field in _fields)
                    {
                        var expected = field[from.V[0]] * u + field[from.V[1]] * v + field[from.V[2]] * w;
                        var actual = field[to.V[k]];
                        if (!Close(expected.X, actual.X, eps) || !Close(expected.Y, actual.Y, eps)
                            || !Close(expected.Z, actual.Z, eps) || !Close(expected.W, actual.W, eps))
                            return false;
                    }
                }
                return true;
            }

            private static bool Close(float a, float b, float eps)
            {
                return Math.Abs(a - b) <= eps * (1 + Math.Max(Math.Abs(a), Math.Abs(b)));
            }

            private sealed class Edge
            {
                public int From, To;
                public RingPoint FromPoint = null!;
                public bool Used;
            }

            // Boundary loops of the region: outer boundaries wind counter-clockwise, holes clockwise.
            private bool BuildLoops(Region region)
            {
                var normal = region.Tris[0].Normal;
                var u = Math.Abs(normal.X) < 0.9f ? Vector3.Cross(normal, Vector3.UnitX) : Vector3.Cross(normal, Vector3.UnitY);
                u = Vector3.Normalize(u);
                region.U = u;
                region.W = Vector3.Cross(normal, u);

                var all = new Dictionary<(int, int), Edge>();
                foreach (var t in region.Tris)
                {
                    for (int k = 0; k < t.Ring.Count; k++)
                    {
                        var from = t.Ring[k];
                        var to = t.Ring[(k + 1) % t.Ring.Count];
                        var key = (from.Pos, to.Pos);
                        if (all.ContainsKey(key))
                            return false; // Overlapping triangles.
                        all.Add(key, new Edge { From = from.Pos, To = to.Pos, FromPoint = from });
                    }
                }

                var boundary = new List<Edge>();
                var outgoing = new Dictionary<int, List<Edge>>();
                foreach (var edge in all.Values)
                {
                    if (all.ContainsKey((edge.To, edge.From)))
                        continue;
                    boundary.Add(edge);
                    if (!outgoing.TryGetValue(edge.From, out var list))
                        outgoing.Add(edge.From, list = new List<Edge>());
                    list.Add(edge);
                }
                if (boundary.Count < 3)
                    return false;

                foreach (var start in boundary)
                {
                    if (start.Used)
                        continue;
                    var loop = new List<RingPoint>();
                    var current = start;
                    while (true)
                    {
                        current.Used = true;
                        loop.Add(current.FromPoint);
                        if (!outgoing.TryGetValue(current.To, out var candidates))
                            return false;

                        // The next boundary edge is the first one clockwise from the way back: it follows the interior wedge.
                        var back = Project(region, _uniquePos[current.From]) - Project(region, _uniquePos[current.To]);
                        Edge? best = null;
                        double bestAngle = double.MaxValue;
                        foreach (var candidate in candidates)
                        {
                            if (candidate.Used && !ReferenceEquals(candidate, start))
                                continue;
                            var dir = Project(region, _uniquePos[candidate.To]) - Project(region, _uniquePos[candidate.From]);
                            double ccw = Math.Atan2((double)back.X * dir.Y - (double)back.Y * dir.X, (double)back.X * dir.X + (double)back.Y * dir.Y);
                            double cw = -ccw;
                            if (cw <= 1e-9)
                                cw += 2 * Math.PI;
                            if (cw < bestAngle)
                            {
                                bestAngle = cw;
                                best = candidate;
                            }
                        }
                        if (best == null)
                            return false;
                        if (ReferenceEquals(best, start))
                            break;
                        current = best;
                    }
                    if (loop.Count < 3)
                        return false;
                    region.Loops.Add(loop);
                }
                return true;
            }

            private static Vector2 Project(Region region, Vector3 p)
            {
                return new Vector2(Vector3.Dot(p, region.U), Vector3.Dot(p, region.W));
            }

            #endregion

            #region Solving

            private bool IsRedundant(List<RingPoint> loop, int i)
            {
                int n = loop.Count;
                var prev = _uniquePos[loop[(i + n - 1) % n].Pos];
                var cur = _uniquePos[loop[i].Pos];
                var next = _uniquePos[loop[(i + 1) % n].Pos];
                var d = next - prev;
                float len2 = d.LengthSquared();
                if (len2 <= 0)
                    return false;
                float t = Vector3.Dot(cur - prev, d) / len2;
                if (t <= 0 || t >= 1)
                    return false;
                return Vector3.DistanceSquared(cur, prev + d * t) <= _op.PositionEpsilon * _op.PositionEpsilon;
            }

            private void Solve(List<DrawCallWork> works, HashSet<int> pinnedBase)
            {
                var pinned = new HashSet<int>(pinnedBase);
                var regions = works.SelectMany(w => w.Regions).ToList();
                for (int iteration = 0; iteration < 8; iteration++)
                {
                    _virtual.Clear();
                    var active = regions.Where(r => !r.Fallback).ToList();
                    var loops = new Dictionary<Region, List<List<RingPoint>>>();
                    var pins = new HashSet<int>(pinned);
                    foreach (var region in active)
                    {
                        var copy = region.Loops.Select(l => new List<RingPoint>(l)).ToList();
                        loops.Add(region, copy);
                        foreach (var loop in copy)
                            for (int i = 0; i < loop.Count; i++)
                                if (!IsRedundant(loop, i))
                                    pins.Add(loop[i].Pos);
                    }

                    foreach (var region in active)
                    {
                        foreach (var loop in loops[region])
                        {
                            bool changed = true;
                            while (changed)
                            {
                                changed = false;
                                int i = 0;
                                while (i < loop.Count && loop.Count > 3)
                                {
                                    if (!pins.Contains(loop[i].Pos) && IsRedundant(loop, i))
                                    {
                                        loop.RemoveAt(i);
                                        changed = true;
                                    }
                                    else
                                    {
                                        i++;
                                    }
                                }
                            }
                        }
                    }

                    bool failed = false;
                    foreach (var region in active)
                    {
                        if (!TriangulateRegion(region, loops[region]))
                        {
                            region.Fallback = true;
                            foreach (var t in region.Tris)
                                foreach (var p in t.P)
                                    pinned.Add(p);
                            failed = true;
                        }
                    }
                    if (!failed)
                        break;
                }
            }

            private bool TriangulateRegion(Region region, List<List<RingPoint>> loops)
            {
                region.Output.Clear();

                var local = new Dictionary<int, int>();
                var points = new List<Vector2>();
                var ringOf = new Dictionary<int, RingPoint>();
                int Local(RingPoint rp)
                {
                    if (!local.TryGetValue(rp.Pos, out var index))
                    {
                        index = points.Count;
                        local.Add(rp.Pos, index);
                        points.Add(Project(region, _uniquePos[rp.Pos]));
                        ringOf.Add(rp.Pos, rp);
                    }
                    return index;
                }

                var outers = new List<(List<int> loop, double area)>();
                var holes = new List<List<int>>();
                foreach (var loop in loops)
                {
                    var indices = loop.Select(Local).ToList();
                    double area = 0;
                    for (int i = 0; i < indices.Count; i++)
                    {
                        var a = points[indices[i]];
                        var b = points[indices[(i + 1) % indices.Count]];
                        area += (double)a.X * b.Y - (double)b.X * a.Y;
                    }
                    area *= 0.5;
                    if (area > 1e-12)
                        outers.Add((indices, area));
                    else if (area < -1e-12)
                        holes.Add(indices);
                    else
                        return false;
                }
                if (outers.Count == 0)
                    return false;

                var holesOf = new List<List<IReadOnlyList<int>>>();
                foreach (var _ in outers)
                    holesOf.Add(new List<IReadOnlyList<int>>());
                foreach (var hole in holes)
                {
                    int owner = -1;
                    for (int o = 0; o < outers.Count; o++)
                    {
                        if (ContainsLoop(points, outers[o].loop, hole) && (owner < 0 || outers[o].area < outers[owner].area))
                            owner = o;
                    }
                    if (owner < 0)
                        return false;
                    holesOf[owner].Add(hole);
                }

                var triangles = new List<int>();
                for (int o = 0; o < outers.Count; o++)
                {
                    if (!PolygonTriangulator.TryTriangulate(points, outers[o].loop, holesOf[o], triangles))
                        return false;
                }
                if (triangles.Count / 3 >= region.Tris.Count)
                    return false;

                double expected = 0;
                foreach (var t in region.Tris)
                    expected += t.Area;
                double actual = 0;
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    var a = points[triangles[i]];
                    var b = points[triangles[i + 1]];
                    var c = points[triangles[i + 2]];
                    double twice = ((double)b.X - a.X) * ((double)c.Y - a.Y) - ((double)b.Y - a.Y) * ((double)c.X - a.X);
                    if (twice < -1e-9)
                        return false;
                    actual += twice * 0.5;
                }
                if (Math.Abs(actual - expected) > 1e-4 * expected + 1e-9)
                    return false;

                var corners = new Dictionary<int, int>();
                foreach (var t in region.Tris)
                    for (int k = 0; k < 3; k++)
                        if (!corners.ContainsKey(t.P[k]))
                            corners.Add(t.P[k], t.V[k]);

                var vertexOfLocal = new Dictionary<int, int>();
                foreach (var kvp in local)
                {
                    int vertex;
                    if (corners.TryGetValue(kvp.Key, out var corner))
                    {
                        vertex = corner;
                    }
                    else
                    {
                        var rp = ringOf[kvp.Key];
                        vertex = _numVerts + _virtual.Count;
                        _virtual.Add((rp.SrcA, rp.SrcB, rp.F));
                    }
                    vertexOfLocal.Add(kvp.Value, vertex);
                }
                foreach (var index in triangles)
                    region.Output.Add(vertexOfLocal[index]);
                return true;
            }

            private static bool ContainsLoop(List<Vector2> points, List<int> outer, List<int> hole)
            {
                // The hole is inside when one of its points, that is not on the outer boundary, is inside.
                foreach (var h in hole)
                {
                    var p = points[h];
                    bool onBoundary = false;
                    bool inside = false;
                    for (int i = 0, j = outer.Count - 1; i < outer.Count; j = i++)
                    {
                        var a = points[outer[i]];
                        var b = points[outer[j]];
                        if (a == p || b == p)
                        {
                            onBoundary = true;
                            break;
                        }
                        if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                            inside = !inside;
                    }
                    if (!onBoundary)
                        return inside;
                }
                return false;
            }

            #endregion

            #region Output

            private IMesh? Assemble(List<DrawCallWork> works)
            {
                var indices = new List<int>();
                var calls = new List<MeshDrawCall>();
                foreach (var work in works)
                {
                    int start = indices.Count;
                    if (!work.IsTriangles)
                    {
                        for (int i = work.Call.StartIndex; i < work.Call.StartIndex + work.Call.NumIndices; i++)
                            indices.Add(_source.Indices[i]);
                        calls.Add(new MeshDrawCall(work.Call.LodLevel, work.Call.MaterialIndex, work.Call.Type, start, indices.Count - start));
                        continue;
                    }

                    foreach (var region in work.Regions)
                    {
                        if (region.Fallback)
                        {
                            foreach (var t in region.Tris)
                                indices.AddRange(t.V);
                        }
                        else
                        {
                            indices.AddRange(region.Output);
                        }
                    }
                    calls.Add(new MeshDrawCall(work.Call.LodLevel, work.Call.MaterialIndex, MeshTopology.TriangleList, start, indices.Count - start));
                }

                // Keep only the vertices that are in use; the interpolated ones (index >= _numVerts) go last.
                var used = new bool[_numVerts];
                foreach (var index in indices)
                    if (index < _numVerts)
                        used[index] = true;
                var usedVirtual = new SortedSet<int>();
                foreach (var index in indices)
                    if (index >= _numVerts)
                        usedVirtual.Add(index - _numVerts);
                foreach (var v in usedVirtual)
                {
                    used[_virtual[v].a] = true;
                    used[_virtual[v].b] = true;
                }

                var oldToNew = new int[_numVerts];
                var keep = new List<int>();
                for (int i = 0; i < _numVerts; i++)
                {
                    if (used[i])
                    {
                        oldToNew[i] = keep.Count;
                        keep.Add(i);
                    }
                }
                var virtualToNew = new Dictionary<int, int>();
                int next = keep.Count;
                foreach (var v in usedVirtual)
                    virtualToNew.Add(v, next++);

                var result = new UnifiedIndexedMesh(_source.Name);
                foreach (var key in _source.GetAttributeKeys())
                {
                    if (!_source.TryGetAttribute(key, out var attribute))
                        continue;
                    var remapped = attribute.Remap(keep);
                    foreach (var v in usedVirtual)
                    {
                        var (a, b, f) = _virtual[v];
                        int index = remapped.Lerp(oldToNew[a], oldToNew[b], f);
                        if (index != virtualToNew[v])
                            return null; // The attribute cannot append values: keep the mesh as it was.
                    }
                    result.AddAttribute(key, remapped);
                }

                foreach (var index in indices)
                    result.Indices.Add(index < _numVerts ? oldToNew[index] : virtualToNew[index - _numVerts]);
                foreach (var call in calls)
                    result.DrawCalls.Add(call);

                result.Lods.Clear();
                foreach (var lod in _source.Lods)
                    result.Lods.Add(lod);
                return result;
            }

            #endregion
        }
    }
}

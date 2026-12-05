using System.Numerics;
using MeshTopologyToolkit.Rigging.Skinning;

namespace MeshTopologyToolkit.Rigging.Fitting;

/// <summary>
/// One connected piece of a planar cut through a mesh: the cut segments of the triangles it crosses, joined where they share an edge,
/// and merged with every piece that overlaps it in the plane (a torso and the arm that grows out of it, or a hair shell over a head,
/// are one region, a torus cut through its axis is two). The mesh does not need to be watertight.
/// </summary>
public sealed class SliceRegion
{
    private readonly List<(Vector3 A, Vector3 B)> _segments;
    private readonly Vector3 _origin;
    private readonly Vector3 _u;
    private readonly Vector3 _v;

    internal SliceRegion(List<(Vector3 A, Vector3 B)> segments, Vector3 origin, Vector3 u, Vector3 v)
    {
        _segments = segments;
        _origin = origin;
        _u = u;
        _v = v;

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var sum = Vector3.Zero;
        float perimeter = 0f;
        foreach (var (a, b) in segments)
        {
            min = Vector3.Min(min, Vector3.Min(a, b));
            max = Vector3.Max(max, Vector3.Max(a, b));
            float length = Vector3.Distance(a, b);
            sum += (a + b) * 0.5f * length;
            perimeter += length;
        }
        Min = min;
        Max = max;
        Perimeter = perimeter;
        Centroid = perimeter > 0f ? sum / perimeter : (min + max) * 0.5f;
    }

    /// <summary>Centre of the cut outline (averaged by outline length): the middle of a limb's cross section.</summary>
    public Vector3 Centroid { get; }

    /// <summary>Axis-aligned bounds of the cut outline.</summary>
    public Vector3 Min { get; }

    /// <summary>Axis-aligned bounds of the cut outline.</summary>
    public Vector3 Max { get; }

    /// <summary>Length of all the cut outline.</summary>
    public float Perimeter { get; }

    /// <summary>The cut segments.</summary>
    public IReadOnlyList<(Vector3 A, Vector3 B)> Segments => _segments;

    /// <summary>True when the point (which should lie in the cutting plane) is inside the outline (even-odd rule).</summary>
    public bool Contains(Vector3 point)
    {
        float pu = Vector3.Dot(point - _origin, _u);
        float pv = Vector3.Dot(point - _origin, _v);
        bool inside = false;
        foreach (var (a, b) in _segments)
        {
            float au = Vector3.Dot(a - _origin, _u), av = Vector3.Dot(a - _origin, _v);
            float bu = Vector3.Dot(b - _origin, _u), bv = Vector3.Dot(b - _origin, _v);
            if ((av > pv) != (bv > pv) && pu < (bu - au) * (pv - av) / (bv - av) + au)
                inside = !inside;
        }
        return inside;
    }

    /// <summary>Outline vertices (the ends of the segments) for sampling, at most <paramref name="count"/> of them spread over the outline.</summary>
    internal IEnumerable<Vector3> Samples(int count)
    {
        int step = Math.Max(1, _segments.Count / Math.Max(1, count));
        for (int i = 0; i < _segments.Count; i += step)
            yield return _segments[i].A;
    }
}

/// <summary>
/// Cuts a triangle mesh with planes and returns the connected pieces of each cut (<see cref="SliceRegion"/>). Vertices at the same position are
/// welded first, so the seams of a mesh whose vertices are split by normals or UVs do not break a region apart.
/// </summary>
public sealed class MeshSlicer
{
    private readonly Vector3[] _positions;
    private readonly int[] _triangles;

    public MeshSlicer(SkinGeometry geometry) : this(geometry.Positions, geometry.TriangleIndices)
    {
    }

    public MeshSlicer(Vector3[] positions, int[] triangleIndices)
    {
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in positions)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (positions.Length == 0)
        {
            min = max = Vector3.Zero;
        }
        Min = min;
        Max = max;
        Size = Math.Max(1e-6f, (max - min).Length());

        // Weld positions on a grid of a millionth of the size of the mesh.
        float cell = Size * 1e-6f;
        var map = new Dictionary<(long, long, long), int>();
        var remap = new int[positions.Length];
        var welded = new List<Vector3>();
        for (int i = 0; i < positions.Length; ++i)
        {
            var p = positions[i];
            var key = ((long)MathF.Round(p.X / cell), (long)MathF.Round(p.Y / cell), (long)MathF.Round(p.Z / cell));
            if (!map.TryGetValue(key, out int id))
            {
                id = welded.Count;
                map[key] = id;
                welded.Add(p);
            }
            remap[i] = id;
        }
        _positions = welded.ToArray();

        var triangles = new List<int>(triangleIndices.Length);
        for (int i = 0; i + 2 < triangleIndices.Length; i += 3)
        {
            int a = remap[triangleIndices[i]], b = remap[triangleIndices[i + 1]], c = remap[triangleIndices[i + 2]];
            if (a == b || b == c || a == c)
                continue;
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
        _triangles = triangles.ToArray();
    }

    /// <summary>Lower corner of the bounds of the mesh.</summary>
    public Vector3 Min { get; }

    /// <summary>Upper corner of the bounds of the mesh.</summary>
    public Vector3 Max { get; }

    /// <summary>Length of the bounds diagonal.</summary>
    public float Size { get; }

    /// <summary>The welded vertices.</summary>
    public IReadOnlyList<Vector3> Positions => _positions;

    /// <summary>
    /// Points all over the surface: the vertices and a grid inside every triangle that is larger than <paramref name="spacing"/>, so that
    /// a mesh with few vertices (long thin triangles, boxes) is as well covered as a dense one.
    /// </summary>
    public List<Vector3> SurfaceSamples(float spacing)
    {
        var points = new List<Vector3>(_positions.Length * 2);
        for (int t = 0; t < _triangles.Length; t += 3)
        {
            var a = _positions[_triangles[t]];
            var b = _positions[_triangles[t + 1]];
            var c = _positions[_triangles[t + 2]];
            float longest = Math.Max(Vector3.Distance(a, b), Math.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
            int n = Math.Clamp((int)MathF.Ceiling(longest / Math.Max(spacing, 1e-9f)), 1, 8);
            for (int i = 0; i <= n; ++i)
            {
                for (int j = 0; j <= n - i; ++j)
                {
                    float u = (float)i / n, v = (float)j / n;
                    points.Add(a + (b - a) * u + (c - a) * v);
                }
            }
        }
        return points;
    }

    /// <summary>The cut of the plane y = <paramref name="y"/>.</summary>
    public List<SliceRegion> SliceHorizontal(float y) => Slice(new Vector3(0f, y, 0f), Vector3.UnitY);

    /// <summary>The pieces of the cut of the plane through <paramref name="point"/> with the normal <paramref name="normal"/>.</summary>
    public List<SliceRegion> Slice(Vector3 point, Vector3 normal)
    {
        normal = Vector3.Normalize(normal);
        var helper = MathF.Abs(normal.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
        var u = Vector3.Normalize(Vector3.Cross(normal, helper));
        var v = Vector3.Cross(normal, u);

        // Signed distances, nudged off zero so that a vertex exactly in the plane belongs to one side only.
        float bias = Size * 1e-7f;
        var distance = new float[_positions.Length];
        for (int i = 0; i < distance.Length; ++i)
        {
            float d = Vector3.Dot(_positions[i] - point, normal);
            distance[i] = d >= 0f && d < bias ? bias : (d < 0f && d > -bias ? -bias : d);
        }

        // Segments between edge ids: an edge crossed by the plane is a node, a triangle joins two of them.
        var edgeIds = new Dictionary<long, int>();
        var edgePoints = new List<Vector3>();
        var parent = new List<int>();
        var segments = new List<(int A, int B)>();

        int EdgeNode(int a, int b)
        {
            if (a > b)
                (a, b) = (b, a);
            long key = ((long)a << 32) | (uint)b;
            if (edgeIds.TryGetValue(key, out int id))
                return id;
            float da = distance[a], db = distance[b];
            var p = _positions[a] + (_positions[b] - _positions[a]) * (da / (da - db));
            id = edgePoints.Count;
            edgeIds[key] = id;
            edgePoints.Add(p);
            parent.Add(id);
            return id;
        }

        for (int t = 0; t < _triangles.Length; t += 3)
        {
            int i0 = _triangles[t], i1 = _triangles[t + 1], i2 = _triangles[t + 2];
            bool s0 = distance[i0] > 0f, s1 = distance[i1] > 0f, s2 = distance[i2] > 0f;
            if (s0 == s1 && s1 == s2)
                continue;
            // The vertex alone on its side and the other two.
            int a, b, c;
            if (s0 == s1) { a = i2; b = i0; c = i1; }
            else if (s0 == s2) { a = i1; b = i2; c = i0; }
            else { a = i0; b = i1; c = i2; }
            segments.Add((EdgeNode(a, b), EdgeNode(a, c)));
        }

        // Join the segments that share an edge.
        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }
        foreach (var (a, b) in segments)
        {
            int ra = Find(a), rb = Find(b);
            if (ra != rb)
                parent[ra] = rb;
        }

        var pieces = new Dictionary<int, List<(Vector3 A, Vector3 B)>>();
        foreach (var (a, b) in segments)
        {
            int root = Find(a);
            if (!pieces.TryGetValue(root, out var list))
                pieces[root] = list = new List<(Vector3, Vector3)>();
            list.Add((edgePoints[a], edgePoints[b]));
        }

        var regions = pieces.Values.Select(_ => new SliceRegion(_, point, u, v)).ToList();
        return MergeOverlapping(regions, point, u, v);
    }

    /// <summary>Merges the pieces that lie inside each other (a hole's outline in the outline around it, a shell in another shell).</summary>
    private static List<SliceRegion> MergeOverlapping(List<SliceRegion> regions, Vector3 origin, Vector3 u, Vector3 v)
    {
        if (regions.Count < 2)
            return regions;

        var group = Enumerable.Range(0, regions.Count).ToArray();
        int Find(int x)
        {
            while (group[x] != x)
            {
                group[x] = group[group[x]];
                x = group[x];
            }
            return x;
        }

        for (int i = 0; i < regions.Count; ++i)
        {
            for (int j = i + 1; j < regions.Count; ++j)
            {
                var a = regions[i];
                var b = regions[j];
                if (a.Min.X > b.Max.X || b.Min.X > a.Max.X || a.Min.Y > b.Max.Y || b.Min.Y > a.Max.Y || a.Min.Z > b.Max.Z || b.Min.Z > a.Max.Z)
                    continue;
                if (Find(i) == Find(j))
                    continue;
                if (a.Samples(8).Any(b.Contains) || b.Samples(8).Any(a.Contains))
                    group[Find(i)] = Find(j);
            }
        }

        return regions
            .Select((region, index) => (region, root: Find(index)))
            .GroupBy(_ => _.root)
            .Select(g => g.Count() == 1 ? g.First().region : new SliceRegion(g.SelectMany(_ => _.region.Segments).ToList(), origin, u, v))
            .ToList();
    }
}

using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A group of polygons that share one connected piece of the UV map.</summary>
public sealed record UvChart(IReadOnlyList<int> Faces);

/// <summary>UV islands, packing and texel density.</summary>
public static class UvPack
{
    private const float Same = 1e-5f;

    private static HashSet<int> Targets(PolyMesh mesh, IEnumerable<int>? faces) =>
        faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();

    /// <summary>The islands of the given polygons: polygons that share an edge whose two ends have the same UV on both sides.</summary>
    public static IReadOnlyList<UvChart> Islands(PolyMesh mesh, IEnumerable<int>? faces = null)
    {
        var picked = Targets(mesh, faces);
        var topology = mesh.Topology;
        var seen = new HashSet<int>();
        var charts = new List<UvChart>();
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
                var face = mesh.Faces[f];
                for (int i = 0; i < face.Count; ++i)
                {
                    int a = face.Vertices[i], b = face.Vertices[(i + 1) % face.Count];
                    foreach (var other in topology.FacesOfEdge(new EdgeKey(a, b)))
                    {
                        if (other == f || !picked.Contains(other) || seen.Contains(other))
                            continue;
                        if (UvAt(mesh.Faces[other], a) is { } ua && UvAt(mesh.Faces[other], b) is { } ub
                            && Vector2.Distance(ua, face.Uv[i]) < Same && Vector2.Distance(ub, face.Uv[(i + 1) % face.Count]) < Same)
                        {
                            seen.Add(other);
                            stack.Push(other);
                        }
                    }
                }
            }
            charts.Add(new UvChart(group));
        }
        return charts;
    }

    private static Vector2? UvAt(PolyFace face, int vertex)
    {
        for (int i = 0; i < face.Count; ++i)
            if (face.Vertices[i] == vertex)
                return face.Uv[i];
        return null;
    }

    private static (Vector2 Min, Vector2 Max) Bounds(PolyMesh mesh, UvChart chart)
    {
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var f in chart.Faces)
            foreach (var uv in mesh.Faces[f].Uv)
            {
                min = Vector2.Min(min, uv);
                max = Vector2.Max(max, uv);
            }
        return (min, max);
    }

    private static PolyMesh Transform(PolyMesh mesh, IEnumerable<(UvChart Chart, Func<Vector2, Vector2> Map)> edits)
    {
        var faces = mesh.Faces.ToArray();
        foreach (var (chart, map) in edits)
            foreach (var f in chart.Faces)
                faces[f] = faces[f].WithUv(faces[f].Uv.Select(map).ToList());
        return new PolyMesh(mesh.Positions, faces);
    }

    /// <summary>
    /// Packs the charts into the unit square with <paramref name="padding"/> between them (and half of it at the border): shelves of charts
    /// sorted by height, one uniform scale for everything. With <paramref name="allowRotate"/> charts taller than wide are turned by 90 degrees.
    /// </summary>
    public static PolyMesh Pack(PolyMesh mesh, IReadOnlyList<UvChart> charts, float padding, bool allowRotate)
    {
        if (charts.Count == 0)
            return mesh;
        padding = MathF.Max(0f, padding);
        var info = charts.Select(c =>
        {
            var (min, max) = Bounds(mesh, c);
            var size = max - min;
            bool rotate = allowRotate && size.Y > size.X;
            if (rotate)
                size = new Vector2(size.Y, size.X);
            return (Chart: c, Min: min, Max: max, Size: size, Rotate: rotate);
        }).OrderByDescending(i => i.Size.Y).ToList();

        float pad = 0f, scale = 1f;
        var placed = new List<(int Index, Vector2 At)>();
        for (int pass = 0; pass < 6; ++pass)
        {
            float totalArea = info.Sum(i => (i.Size.X + pad) * (i.Size.Y + pad));
            float rowWidth = MathF.Max(MathF.Sqrt(totalArea * 1.15f), info.Max(i => i.Size.X + pad));
            placed.Clear();
            float x = 0, y = 0, rowHeight = 0, usedWidth = 0;
            for (int k = 0; k < info.Count; ++k)
            {
                float w = info[k].Size.X + pad, h = info[k].Size.Y + pad;
                if (x > 0 && x + w > rowWidth + 1e-6f)
                {
                    y += rowHeight;
                    x = 0;
                    rowHeight = 0;
                }
                placed.Add((k, new Vector2(x, y)));
                x += w;
                usedWidth = MathF.Max(usedWidth, x);
                rowHeight = MathF.Max(rowHeight, h);
            }
            float extent = MathF.Max(usedWidth, y + rowHeight);
            scale = extent > 1e-12f ? 1f / extent : 1f;
            pad = padding / scale;
        }

        var edits = new List<(UvChart, Func<Vector2, Vector2>)>();
        foreach (var (index, at) in placed)
        {
            var i = info[index];
            var origin = at + new Vector2(pad * 0.5f);
            Func<Vector2, Vector2> map = i.Rotate
                ? uv => (origin + new Vector2(i.Max.Y - uv.Y, uv.X - i.Min.X)) * scale
                : uv => (origin + (uv - i.Min)) * scale;
            edits.Add((i.Chart, map));
        }
        return Transform(mesh, edits);
    }

    private static float WorldArea(PolyMesh mesh, UvChart chart) => chart.Faces.Sum(f => mesh.Topology.FaceNormalVector(f).Length() * 0.5f);

    private static float UvArea(PolyMesh mesh, UvChart chart)
    {
        float total = 0;
        foreach (var f in chart.Faces)
        {
            var uv = mesh.Faces[f].Uv;
            float a = 0;
            for (int i = 0; i < uv.Count; ++i)
            {
                var p = uv[i];
                var q = uv[(i + 1) % uv.Count];
                a += p.X * q.Y - q.X * p.Y;
            }
            total += MathF.Abs(a) * 0.5f;
        }
        return total;
    }

    /// <summary>Scales every chart so all of them have the same UV area per world area, then packs them.</summary>
    public static PolyMesh NormalizeDensity(PolyMesh mesh, IReadOnlyList<UvChart> charts, float padding, bool allowRotate)
    {
        var usable = charts.Where(c => WorldArea(mesh, c) > 1e-12f && UvArea(mesh, c) > 1e-12f).ToList();
        if (usable.Count == 0)
            return mesh;
        float target = usable.Sum(c => UvArea(mesh, c)) / usable.Sum(c => WorldArea(mesh, c));
        var edits = usable.Select(c =>
        {
            float factor = MathF.Sqrt(target / (UvArea(mesh, c) / WorldArea(mesh, c)));
            var (min, max) = Bounds(mesh, c);
            var center = (min + max) * 0.5f;
            return (c, (Func<Vector2, Vector2>)(uv => center + (uv - center) * factor));
        }).ToList();
        return Pack(Transform(mesh, edits), charts, padding, allowRotate);
    }

    /// <summary>The UV-area-to-world-area ratio of a chart (texel density, in UV units per meter squared).</summary>
    public static float Density(PolyMesh mesh, UvChart chart)
    {
        float world = WorldArea(mesh, chart);
        return world > 1e-12f ? UvArea(mesh, chart) / world : 0f;
    }
}

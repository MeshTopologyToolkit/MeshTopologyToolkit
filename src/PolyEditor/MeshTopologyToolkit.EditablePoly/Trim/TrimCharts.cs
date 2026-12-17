using System.Numerics;
using MeshTopologyToolkit.UltimateTrim;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>A connected group of polygons that share one trim group number.</summary>
public sealed record TrimChart(int Group, IReadOnlyList<int> Faces);

/// <summary>A chart flattened into 2D in world units: the corners of every polygon, the world-up direction and the basis of the seed polygon.</summary>
public sealed class ChartLayout
{
    public required IReadOnlyDictionary<int, Vector2[]> Corners { get; init; }

    /// <summary>The direction of world up in the layout (area weighted, not normalized); zero for horizontal charts.</summary>
    public Vector2 Up { get; init; }

    public float Area { get; init; }

    /// <summary>The layout of the first polygon is <c>(dot(p, SeedX), dot(p, SeedY))</c>; for flat charts that holds for all polygons.</summary>
    public Vector3 SeedX { get; init; }

    public Vector3 SeedY { get; init; }

    /// <summary>True when all polygons lie in one plane.</summary>
    public bool Flat { get; init; }
}

/// <summary>Finding charts (assigned polygons) and unrolling them.</summary>
public static class TrimCharts
{
    /// <summary>The charts of the mesh; with <paramref name="faces"/> only the charts that contain one of those polygons.</summary>
    public static IReadOnlyList<TrimChart> Charts(PolyMesh mesh, IEnumerable<int>? faces = null)
    {
        var wanted = faces?.ToHashSet();
        var topology = mesh.Topology;
        var seen = new HashSet<int>();
        var charts = new List<TrimChart>();
        for (int start = 0; start < mesh.Faces.Count; ++start)
        {
            if (mesh.Faces[start].Trim is not { } trim || !seen.Add(start))
                continue;
            var group = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                group.Add(f);
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                    foreach (var other in topology.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count])))
                        if (mesh.Faces[other].Trim is { } t && t.Group == trim.Group && seen.Add(other))
                            stack.Push(other);
            }
            group.Sort();
            if (wanted == null || group.Any(wanted.Contains))
                charts.Add(new TrimChart(trim.Group, group));
        }
        return charts;
    }

    public static int NextGroup(PolyMesh mesh) => mesh.Faces.Select(f => f.Trim?.Group ?? 0).DefaultIfEmpty(0).Max() + 1;

    /// <summary>Flattens the polygons of a chart without stretching each polygon: the first one is projected on its plane, every next one is unrolled across the edge it shares with a placed one.</summary>
    public static ChartLayout Unroll(PolyMesh mesh, IReadOnlyList<int> faces)
    {
        var topology = mesh.Topology;
        var set = faces.ToHashSet();
        var placed = new Dictionary<int, Vector2[]>();
        var basis = new Dictionary<int, (Vector3 Ex, Vector3 Ey, Vector2 E2x, Vector2 E2y)>();

        var seed = faces[0];
        var seedNormal = MeshEdit.SafeNormalize(topology.FaceNormalVector(seed), Vector3.UnitY);
        var (bx, by) = ChartUnfolder.PlaneBasis(seedNormal);
        Vector2[] Project(int f) => mesh.Faces[f].Vertices.Select(v => new Vector2(Vector3.Dot(mesh.Positions[v], bx), Vector3.Dot(mesh.Positions[v], by))).ToArray();

        bool flat = true;
        var queue = new Queue<int>();
        foreach (var start in faces)
        {
            if (placed.ContainsKey(start))
                continue;
            if (start == seed)
            {
                placed[start] = Project(start);
                basis[start] = (bx, by, Vector2.UnitX, Vector2.UnitY);
            }
            else
            {
                // A piece that is not connected to the seed (should not happen for charts): place it separately.
                var n = MeshEdit.SafeNormalize(topology.FaceNormalVector(start), Vector3.UnitY);
                var (px, py) = ChartUnfolder.PlaneBasis(n);
                placed[start] = mesh.Faces[start].Vertices.Select(v => new Vector2(Vector3.Dot(mesh.Positions[v], px), Vector3.Dot(mesh.Positions[v], py)) + new Vector2(1000f, 0)).ToArray();
                basis[start] = (px, py, Vector2.UnitX, Vector2.UnitY);
            }
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                int f = queue.Dequeue();
                var face = mesh.Faces[f];
                int n = face.Count;
                for (int i = 0; i < n; ++i)
                {
                    int a = face.Vertices[i], b = face.Vertices[(i + 1) % n];
                    foreach (var g in topology.FacesOfEdge(new EdgeKey(a, b)))
                    {
                        if (g == f || !set.Contains(g) || placed.ContainsKey(g))
                            continue;
                        var gf = mesh.Faces[g];
                        int ia = IndexOf(gf, a), ib = IndexOf(gf, b);
                        if (ia < 0 || ib < 0)
                            continue;
                        var a2 = placed[f][i];
                        var b2 = placed[f][(i + 1) % n];
                        var dir = b2 - a2;
                        float dl = dir.Length();
                        if (!(dl > 1e-12f))
                            continue;
                        dir /= dl;
                        var perp = new Vector2(-dir.Y, dir.X);
                        var centroid = placed[f].Aggregate(Vector2.Zero, (s, p) => s + p) / n;
                        float side = Vector2.Dot(centroid - a2, perp) >= 0 ? 1f : -1f;
                        float target = -side;

                        var pa = mesh.Positions[a];
                        var ex = MeshEdit.SafeNormalize(mesh.Positions[b] - pa, Vector3.UnitX);
                        var ng = MeshEdit.SafeNormalize(topology.FaceNormalVector(g), Vector3.UnitY);
                        var ey = Vector3.Cross(ng, ex);
                        var local = gf.Vertices.Select(v => new Vector2(Vector3.Dot(mesh.Positions[v] - pa, ex), Vector3.Dot(mesh.Positions[v] - pa, ey))).ToArray();
                        float t = local.Average(p => p.Y);
                        float k = target * (t >= 0 ? 1f : -1f);
                        placed[g] = local.Select(p => a2 + dir * p.X + perp * (p.Y * k)).ToArray();
                        basis[g] = (ex, ey, dir, perp * k);
                        if (Vector3.Dot(ng, seedNormal) < 0.9999f)
                            flat = false;
                        queue.Enqueue(g);
                    }
                }
            }
        }

        var up = Vector2.Zero;
        float area = 0;
        foreach (var f in faces)
        {
            float a = topology.FaceNormalVector(f).Length() * 0.5f;
            area += a;
            var (ex3, ey3, e2x, e2y) = basis[f];
            up += (e2x * Vector3.Dot(Vector3.UnitY, ex3) + e2y * Vector3.Dot(Vector3.UnitY, ey3)) * a;
        }
        return new ChartLayout { Corners = placed, Up = up, Area = area, SeedX = bx, SeedY = by, Flat = flat };
    }

    private static int IndexOf(PolyFace face, int vertex)
    {
        for (int i = 0; i < face.Count; ++i)
            if (face.Vertices[i] == vertex)
                return i;
        return -1;
    }
}

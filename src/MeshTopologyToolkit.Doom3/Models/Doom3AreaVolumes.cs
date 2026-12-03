using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>A convex piece of the space of an area: the region in front of all of its planes.</summary>
public sealed class Doom3AreaCell
{
    public Doom3AreaCell(IReadOnlyList<Vector4> planes, Vector3 boundsMin, Vector3 boundsMax)
    {
        Planes = planes;
        BoundsMin = boundsMin;
        BoundsMax = boundsMax;
    }

    /// <summary>
    /// The planes that cut the cell out of the world, all facing into the cell: dot(normal, p) + w is not negative for a point inside.
    /// A cell that touches the edge of the world has fewer planes than a closed room needs; <see cref="BoundsMin"/> and <see cref="BoundsMax"/> are cut at the extent of the map.
    /// </summary>
    public IReadOnlyList<Vector4> Planes { get; }

    /// <summary>The box around the cell (clipped at the extent of the map).</summary>
    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    public bool Contains(Vector3 point)
    {
        foreach (var p in Planes)
        {
            if (p.X * point.X + p.Y * point.Y + p.Z * point.Z + p.W < 0) return false;
        }
        return true;
    }
}

/// <summary>
/// Works out the space of every area from the node tree of the proc file. Doom 3 stores no room meshes: the tree cuts the world with planes until every
/// leaf is either solid or inside one area, so the space of an area is the set of its leaves, each one the intersection of the half spaces on the way down.
/// </summary>
internal static class Doom3AreaVolumes
{
    /// <summary>Returns the cells of every area; <paramref name="worldMin"/> and <paramref name="worldMax"/> limit cells that are open to the outside.</summary>
    public static List<Doom3AreaCell>[] Build(IReadOnlyList<Doom3AreaNode> nodes, int areaCount, Vector3 worldMin, Vector3 worldMax)
    {
        var result = new List<Doom3AreaCell>[areaCount];
        for (int i = 0; i < areaCount; ++i)
            result[i] = new List<Doom3AreaCell>();
        if (nodes.Count == 0 || areaCount == 0) return result;

        var boxPlanes = new[]
        {
            new Vector4(1, 0, 0, -worldMin.X), new Vector4(-1, 0, 0, worldMax.X),
            new Vector4(0, 1, 0, -worldMin.Y), new Vector4(0, -1, 0, worldMax.Y),
            new Vector4(0, 0, 1, -worldMin.Z), new Vector4(0, 0, -1, worldMax.Z),
        };
        var size = Math.Max(1f, (worldMax - worldMin).Length()) * 2f;

        // Depth first with an explicit stack: the trees of big maps are deep.
        var stack = new Stack<(int node, Vector4[] planes, int depth)>();
        stack.Push((0, Array.Empty<Vector4>(), 0));
        var visited = 0;
        while (stack.Count > 0)
        {
            var (index, planes, depth) = stack.Pop();
            if (++visited > nodes.Count * 2 + 8 || depth > nodes.Count) break; // a damaged tree that loops
            var node = nodes[index];
            Visit(node.PositiveChild, node.Plane, planes, depth);
            Visit(node.NegativeChild, -node.Plane, planes, depth);
        }
        return result;

        void Visit(int child, Vector4 plane, Vector4[] parent, int depth)
        {
            var planes = new Vector4[parent.Length + 1];
            Array.Copy(parent, planes, parent.Length);
            planes[parent.Length] = plane;
            if (child > 0 && child < nodes.Count)
            {
                stack.Push((child, planes, depth + 1));
            }
            else if (child < 0 && -1 - child < areaCount)
            {
                var (min, max) = Bounds(planes, boxPlanes, size);
                result[-1 - child].Add(new Doom3AreaCell(planes, min, max));
            }
        }
    }

    /// <summary>The box around the convex region that the planes (facing inwards) and the box cut out: the corners of the faces of the region.</summary>
    private static (Vector3 min, Vector3 max) Bounds(Vector4[] cellPlanes, Vector4[] boxPlanes, float size)
    {
        var all = new Vector4[cellPlanes.Length + boxPlanes.Length];
        cellPlanes.CopyTo(all, 0);
        boxPlanes.CopyTo(all, cellPlanes.Length);

        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        var polygon = new List<Vector3>(16);
        var scratch = new List<Vector3>(16);
        for (int i = 0; i < all.Length; ++i)
        {
            var normal = new Vector3(all[i].X, all[i].Y, all[i].Z);
            var length = normal.Length();
            if (length < 1e-6f) continue;
            normal /= length;
            var d = all[i].W / length;

            // A big square on the plane, cut by all the other planes.
            var helper = MathF.Abs(normal.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
            var u = Vector3.Normalize(Vector3.Cross(normal, helper));
            var v = Vector3.Cross(normal, u);
            var center = -d * normal;
            polygon.Clear();
            polygon.Add(center - u * size - v * size);
            polygon.Add(center + u * size - v * size);
            polygon.Add(center + u * size + v * size);
            polygon.Add(center - u * size + v * size);
            for (int j = 0; j < all.Length && polygon.Count > 0; ++j)
            {
                if (j != i) Clip(polygon, scratch, all[j]);
            }
            foreach (var p in polygon)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        if (min.X > max.X) return (Vector3.Zero, Vector3.Zero);
        return (min, max);
    }

    /// <summary>Cuts a convex polygon to the side of the plane where dot(normal, p) + w is not negative.</summary>
    private static void Clip(List<Vector3> polygon, List<Vector3> scratch, Vector4 plane)
    {
        scratch.Clear();
        var normal = new Vector3(plane.X, plane.Y, plane.Z);
        for (int i = 0; i < polygon.Count; ++i)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            var da = Vector3.Dot(normal, a) + plane.W;
            var db = Vector3.Dot(normal, b) + plane.W;
            if (da >= -1e-3f) scratch.Add(a);
            if ((da > 1e-3f && db < -1e-3f) || (da < -1e-3f && db > 1e-3f))
                scratch.Add(a + (b - a) * (da / (da - db)));
        }
        polygon.Clear();
        polygon.AddRange(scratch);
        if (polygon.Count < 3) polygon.Clear();
    }
}

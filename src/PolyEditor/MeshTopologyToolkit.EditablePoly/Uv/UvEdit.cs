using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Editing UVs of a selection of polygon corners, the way the UV editor does.</summary>
public static class UvEdit
{
    public static PolyMesh Apply(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> selection, Func<Vector2, Vector2> map)
    {
        if (selection.Count == 0)
            return mesh;
        var faces = mesh.Faces.ToArray();
        foreach (var group in selection.GroupBy(s => s.Face))
        {
            if (group.Key < 0 || group.Key >= faces.Length)
                continue;
            var uv = faces[group.Key].Uv.ToArray();
            foreach (var (_, corner) in group)
                if (corner >= 0 && corner < uv.Length)
                    uv[corner] = map(uv[corner]);
            faces[group.Key] = faces[group.Key].WithUv(uv);
        }
        return new PolyMesh(mesh.Positions, faces);
    }

    public static (Vector2 Min, Vector2 Max)? Bounds(PolyMesh mesh, IEnumerable<(int Face, int Corner)> selection)
    {
        bool any = false;
        var min = new Vector2(float.MaxValue);
        var max = new Vector2(float.MinValue);
        foreach (var (f, c) in selection)
        {
            if (f < 0 || f >= mesh.Faces.Count || c < 0 || c >= mesh.Faces[f].Count)
                continue;
            var uv = mesh.Faces[f].Uv[c];
            min = Vector2.Min(min, uv);
            max = Vector2.Max(max, uv);
            any = true;
        }
        return any ? (min, max) : null;
    }

    public static Vector2 Center(PolyMesh mesh, IEnumerable<(int Face, int Corner)> selection) =>
        Bounds(mesh, selection) is { } b ? (b.Min + b.Max) * 0.5f : Vector2.Zero;

    public static PolyMesh Move(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel, Vector2 delta) => Apply(mesh, sel, uv => uv + delta);

    public static PolyMesh Rotate(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel, Vector2 pivot, float degrees)
    {
        float r = degrees * MathF.PI / 180f, c = MathF.Cos(r), s = MathF.Sin(r);
        return Apply(mesh, sel, uv => { var d = uv - pivot; return pivot + new Vector2(d.X * c - d.Y * s, d.X * s + d.Y * c); });
    }

    public static PolyMesh Scale(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel, Vector2 pivot, Vector2 factors) =>
        Apply(mesh, sel, uv => pivot + (uv - pivot) * factors);

    public static PolyMesh Flip(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel, bool horizontal)
    {
        var c = Center(mesh, sel);
        return Apply(mesh, sel, uv => horizontal ? new Vector2(2 * c.X - uv.X, uv.Y) : new Vector2(uv.X, 2 * c.Y - uv.Y));
    }

    public static PolyMesh Rotate90(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel) => Rotate(mesh, sel, Center(mesh, sel), 90f);

    /// <summary>Scales and moves the selection to fill the unit square (keeping its proportions when <paramref name="keepAspect"/> is set).</summary>
    public static PolyMesh FitToSquare(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel, bool keepAspect)
    {
        if (Bounds(mesh, sel) is not { } b)
            return mesh;
        var size = b.Max - b.Min;
        var factor = new Vector2(size.X > 1e-9f ? 1f / size.X : 1f, size.Y > 1e-9f ? 1f / size.Y : 1f);
        if (keepAspect)
            factor = new Vector2(MathF.Min(factor.X, factor.Y));
        var center = (b.Min + b.Max) * 0.5f;
        return Apply(mesh, sel, uv => new Vector2(0.5f) + (uv - center) * factor);
    }

    /// <summary>Gives the selected corners that belong to one mesh vertex the same UV (their average).</summary>
    public static PolyMesh Weld(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel)
    {
        var groups = sel.Where(s => s.Face >= 0 && s.Face < mesh.Faces.Count && s.Corner >= 0 && s.Corner < mesh.Faces[s.Face].Count)
            .GroupBy(s => mesh.Faces[s.Face].Vertices[s.Corner]);
        var faces = mesh.Faces.Select(f => f.Uv.ToArray()).ToArray();
        foreach (var g in groups)
        {
            var average = g.Aggregate(Vector2.Zero, (sum, s) => sum + mesh.Faces[s.Face].Uv[s.Corner]) / g.Count();
            foreach (var (f, c) in g)
                faces[f][c] = average;
        }
        return new PolyMesh(mesh.Positions, mesh.Faces.Select((f, i) => f.WithUv(faces[i])).ToList());
    }

    /// <summary>All corners of the polygons.</summary>
    public static HashSet<(int Face, int Corner)> CornersOf(PolyMesh mesh, IEnumerable<int> faces) =>
        faces.Where(f => f >= 0 && f < mesh.Faces.Count).SelectMany(f => Enumerable.Range(0, mesh.Faces[f].Count).Select(c => (f, c))).ToHashSet();

    /// <summary>The polygons all of whose corners are selected.</summary>
    public static HashSet<int> FullyCoveredFaces(PolyMesh mesh, IReadOnlySet<(int Face, int Corner)> sel) =>
        sel.Select(s => s.Face).Distinct().Where(f => f >= 0 && f < mesh.Faces.Count && Enumerable.Range(0, mesh.Faces[f].Count).All(c => sel.Contains((f, c)))).ToHashSet();
}

/// <summary>Picking in UV space (all distances in UV units).</summary>
public static class UvPicking
{
    private const float Same = 1e-5f;

    /// <summary>The nearest corner within <paramref name="radius"/>, plus the corners of other polygons that sit on the same mesh vertex and UV.</summary>
    public static HashSet<(int Face, int Corner)> PickCorner(PolyMesh mesh, IEnumerable<int> faces, Vector2 point, float radius)
    {
        (int Face, int Corner)? best = null;
        float bestDistance = radius;
        var list = faces.ToList();
        foreach (var f in list)
            for (int c = 0; c < mesh.Faces[f].Count; ++c)
            {
                float d = Vector2.Distance(mesh.Faces[f].Uv[c], point);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = (f, c);
                }
            }
        var result = new HashSet<(int, int)>();
        if (best is not { } b)
            return result;
        int vertex = mesh.Faces[b.Face].Vertices[b.Corner];
        var uv = mesh.Faces[b.Face].Uv[b.Corner];
        foreach (var f in list)
            for (int c = 0; c < mesh.Faces[f].Count; ++c)
                if (mesh.Faces[f].Vertices[c] == vertex && Vector2.Distance(mesh.Faces[f].Uv[c], uv) < Same)
                    result.Add((f, c));
        return result;
    }

    /// <summary>The corners of the nearest UV edge within <paramref name="radius"/> (both ends, in every polygon that has that edge at that place).</summary>
    public static HashSet<(int Face, int Corner)> PickEdge(PolyMesh mesh, IEnumerable<int> faces, Vector2 point, float radius)
    {
        (int Face, int Corner)? best = null;
        float bestDistance = radius;
        var list = faces.ToList();
        foreach (var f in list)
            for (int c = 0; c < mesh.Faces[f].Count; ++c)
            {
                var a = mesh.Faces[f].Uv[c];
                var b = mesh.Faces[f].Uv[(c + 1) % mesh.Faces[f].Count];
                float d = DistanceToSegment(point, a, b);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = (f, c);
                }
            }
        var result = new HashSet<(int, int)>();
        if (best is not { } e)
            return result;
        var face = mesh.Faces[e.Face];
        int n = face.Count;
        int va = face.Vertices[e.Corner], vb = face.Vertices[(e.Corner + 1) % n];
        var ua = face.Uv[e.Corner];
        var ub = face.Uv[(e.Corner + 1) % n];
        foreach (var f in list)
        {
            var other = mesh.Faces[f];
            for (int c = 0; c < other.Count; ++c)
            {
                int k = (c + 1) % other.Count;
                bool same = other.Vertices[c] == va && other.Vertices[k] == vb && Vector2.Distance(other.Uv[c], ua) < Same && Vector2.Distance(other.Uv[k], ub) < Same;
                bool reversed = other.Vertices[c] == vb && other.Vertices[k] == va && Vector2.Distance(other.Uv[c], ub) < Same && Vector2.Distance(other.Uv[k], ua) < Same;
                if (same || reversed)
                {
                    result.Add((f, c));
                    result.Add((f, k));
                }
            }
        }
        return result;
    }

    /// <summary>All corners of the topmost polygon under the point (the last one in the list wins).</summary>
    public static HashSet<(int Face, int Corner)> PickFace(PolyMesh mesh, IEnumerable<int> faces, Vector2 point)
    {
        int? hit = null;
        foreach (var f in faces)
            if (Contains(mesh.Faces[f].Uv, point))
                hit = f;
        return hit is { } h ? UvEdit.CornersOf(mesh, new[] { h }) : new HashSet<(int, int)>();
    }

    /// <summary>Corners inside the rectangle; with <paramref name="polygons"/> all corners of polygons that have any corner inside.</summary>
    public static HashSet<(int Face, int Corner)> PickRect(PolyMesh mesh, IEnumerable<int> faces, Vector2 min, Vector2 max, bool polygons)
    {
        var result = new HashSet<(int, int)>();
        foreach (var f in faces)
        {
            var uv = mesh.Faces[f].Uv;
            var inside = Enumerable.Range(0, uv.Count).Where(c => uv[c].X >= min.X && uv[c].X <= max.X && uv[c].Y >= min.Y && uv[c].Y <= max.Y).ToList();
            if (polygons && inside.Count == uv.Count)
                inside = Enumerable.Range(0, uv.Count).ToList();
            else if (polygons)
                inside.Clear();
            foreach (var c in inside)
                result.Add((f, c));
        }
        return result;
    }

    public static bool Contains(IReadOnlyList<Vector2> polygon, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X)
                inside = !inside;
        }
        return inside;
    }

    private static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float l2 = ab.LengthSquared();
        float t = l2 < 1e-18f ? 0f : Math.Clamp(Vector2.Dot(p - a, ab) / l2, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }
}

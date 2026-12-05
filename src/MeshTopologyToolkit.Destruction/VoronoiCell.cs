namespace MeshTopologyToolkit.Destruction;

/// <summary>Face of a convex cell. The normal points out of the cell and the vertices run counter-clockwise seen from outside.</summary>
internal sealed class CellFace
{
    public List<Vector3d> Vertices = new List<Vector3d>();
    public Vector3d Normal;
    public double W;

    /// <summary>Index of the seed on the other side of the face, or -1 for a face of the bounding box.</summary>
    public int Neighbor;
}

/// <summary>
/// Convex cell of the Voronoi diagram of a set of seeds, clipped to a box.
/// Built by cutting the box with the bisector plane of the seed and every other seed that can reach the cell.
/// </summary>
internal sealed class VoronoiCell
{
    public readonly List<CellFace> Faces = new List<CellFace>();
    public Vector3d Min;
    public Vector3d Max;

    /// <summary>Largest distance from the seed to a vertex of the cell.</summary>
    public double MaxRadius;

    public static VoronoiCell Build(int index, IReadOnlyList<Vector3d> seeds, Vector3d boxMin, Vector3d boxMax, double eps)
    {
        var seed = seeds[index];
        var cell = CreateBox(boxMin, boxMax);
        cell.UpdateBounds(seed);

        var order = new List<(double Distance, int Index)>(seeds.Count);
        for (int j = 0; j < seeds.Count; ++j)
        {
            if (j != index)
                order.Add((Math.Sqrt(Vector3d.DistanceSquared(seed, seeds[j])), j));
        }
        order.Sort((a, b) => a.Distance.CompareTo(b.Distance));

        foreach (var (distance, j) in order)
        {
            // The bisector is half way to the other seed. If that is farther than the cell reaches, no later seed can cut it.
            if (distance * 0.5 > cell.MaxRadius + eps)
                break;
            if (distance <= eps)
                continue;
            var normal = (seeds[j] - seed) * (1.0 / distance);
            var w = Vector3d.Dot(normal, (seed + seeds[j]) * 0.5);
            cell.Clip(normal, w, j, eps);
            cell.UpdateBounds(seed);
        }
        return cell;
    }

    private static VoronoiCell CreateBox(Vector3d min, Vector3d max)
    {
        var cell = new VoronoiCell();
        Vector3d P(double x, double y, double z) => new Vector3d(x, y, z);
        void Add(Vector3d normal, double w, params Vector3d[] vertices)
        {
            var face = new CellFace { Normal = normal, W = w, Neighbor = -1 };
            face.Vertices.AddRange(vertices);
            cell.Faces.Add(face);
        }
        Add(P(-1, 0, 0), -min.X, P(min.X, min.Y, min.Z), P(min.X, min.Y, max.Z), P(min.X, max.Y, max.Z), P(min.X, max.Y, min.Z));
        Add(P(1, 0, 0), max.X, P(max.X, min.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, max.Y, max.Z), P(max.X, min.Y, max.Z));
        Add(P(0, -1, 0), -min.Y, P(min.X, min.Y, min.Z), P(max.X, min.Y, min.Z), P(max.X, min.Y, max.Z), P(min.X, min.Y, max.Z));
        Add(P(0, 1, 0), max.Y, P(min.X, max.Y, min.Z), P(min.X, max.Y, max.Z), P(max.X, max.Y, max.Z), P(max.X, max.Y, min.Z));
        Add(P(0, 0, -1), -min.Z, P(min.X, min.Y, min.Z), P(min.X, max.Y, min.Z), P(max.X, max.Y, min.Z), P(max.X, min.Y, min.Z));
        Add(P(0, 0, 1), max.Z, P(min.X, min.Y, max.Z), P(max.X, min.Y, max.Z), P(max.X, max.Y, max.Z), P(min.X, max.Y, max.Z));
        return cell;
    }

    private void UpdateBounds(Vector3d seed)
    {
        var min = new Vector3d(double.MaxValue, double.MaxValue, double.MaxValue);
        var max = new Vector3d(double.MinValue, double.MinValue, double.MinValue);
        double radiusSq = 0;
        foreach (var face in Faces)
        {
            foreach (var v in face.Vertices)
            {
                min = new Vector3d(Math.Min(min.X, v.X), Math.Min(min.Y, v.Y), Math.Min(min.Z, v.Z));
                max = new Vector3d(Math.Max(max.X, v.X), Math.Max(max.Y, v.Y), Math.Max(max.Z, v.Z));
                radiusSq = Math.Max(radiusSq, Vector3d.DistanceSquared(seed, v));
            }
        }
        Min = min;
        Max = max;
        MaxRadius = Math.Sqrt(radiusSq);
    }

    /// <summary>Cuts away the part of the cell in front of the plane and closes the cut with a new face.</summary>
    private void Clip(Vector3d normal, double w, int neighbor, double eps)
    {
        // Nothing to cut if every vertex is behind the plane.
        bool cuts = false;
        foreach (var face in Faces)
        {
            foreach (var v in face.Vertices)
            {
                if (Vector3d.Dot(normal, v) - w > eps)
                {
                    cuts = true;
                    break;
                }
            }
            if (cuts)
                break;
        }
        if (!cuts)
            return;

        var faces = new List<CellFace>();
        var onPlane = new List<Vector3d>();
        foreach (var face in Faces)
        {
            var clipped = new List<Vector3d>();
            var vertices = face.Vertices;
            for (int i = 0; i < vertices.Count; ++i)
            {
                var a = vertices[i];
                var b = vertices[(i + 1) % vertices.Count];
                var da = Vector3d.Dot(normal, a) - w;
                var db = Vector3d.Dot(normal, b) - w;
                if (da <= eps)
                    clipped.Add(a);
                if (Math.Abs(da) <= eps)
                    onPlane.Add(a);
                if ((da < -eps && db > eps) || (da > eps && db < -eps))
                {
                    var p = a + (b - a) * (da / (da - db));
                    clipped.Add(p);
                    onPlane.Add(p);
                }
            }
            if (clipped.Count >= 3)
                faces.Add(new CellFace { Vertices = clipped, Normal = face.Normal, W = face.W, Neighbor = face.Neighbor });
        }

        var cap = BuildCap(onPlane, normal, w, neighbor, eps);
        if (cap != null)
            faces.Add(cap);
        Faces.Clear();
        Faces.AddRange(faces);
    }

    private static CellFace? BuildCap(List<Vector3d> points, Vector3d normal, double w, int neighbor, double eps)
    {
        // The cut produces every point twice (once for each face that shares the edge), so join the close ones.
        var unique = new List<Vector3d>();
        var tolerance = Math.Max(eps * 4, 1e-12);
        foreach (var p in points)
        {
            bool found = false;
            foreach (var q in unique)
            {
                if (Vector3d.DistanceSquared(p, q) <= tolerance * tolerance)
                {
                    found = true;
                    break;
                }
            }
            if (!found)
                unique.Add(p);
        }
        if (unique.Count < 3)
            return null;

        var center = new Vector3d(0, 0, 0);
        foreach (var p in unique)
            center += p;
        center = center * (1.0 / unique.Count);

        // Basis of the plane with e1 x e2 = normal, so a growing angle runs counter-clockwise seen from outside.
        var helper = Math.Abs(normal.X) < 0.9 ? new Vector3d(1, 0, 0) : new Vector3d(0, 1, 0);
        var e1 = Vector3d.Cross(helper, normal);
        e1 = e1 * (1.0 / Math.Sqrt(e1.LengthSquared()));
        var e2 = Vector3d.Cross(normal, e1);
        unique.Sort((a, b) =>
        {
            var da = a - center;
            var db = b - center;
            return Math.Atan2(Vector3d.Dot(da, e2), Vector3d.Dot(da, e1)).CompareTo(Math.Atan2(Vector3d.Dot(db, e2), Vector3d.Dot(db, e1)));
        });

        var face = new CellFace { Normal = normal, W = w, Neighbor = neighbor };
        face.Vertices.AddRange(unique);
        return face;
    }
}

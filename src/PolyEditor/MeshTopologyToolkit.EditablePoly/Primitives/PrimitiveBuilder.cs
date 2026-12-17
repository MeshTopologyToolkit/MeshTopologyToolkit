using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Builds the polygons of the parametric primitives.</summary>
public static class PrimitiveBuilder
{
    public static PolyMesh Build(PrimitiveParams parameters) => parameters switch
    {
        BoxParams p => BuildBox(p),
        PlaneParams p => BuildPlane(p),
        CylinderParams p => BuildRevolved(p.Radius, p.Radius, p.Height, p.HeightSegs, p.CapSegs, p.Sides, p.Smooth),
        ConeParams p => BuildRevolved(p.Radius1, p.Radius2, p.Height, p.HeightSegs, p.CapSegs, p.Sides, p.Smooth),
        SphereParams p => BuildSphere(p),
        GeoSphereParams p => BuildGeoSphere(p),
        TubeParams p => BuildTube(p),
        TorusParams p => BuildTorus(p),
        PyramidParams p => BuildPyramid(p),
        _ => throw new NotSupportedException($"Unknown primitive {parameters.GetType().Name}."),
    };

    private const uint SideGroup = 1;
    private const uint CapGroup = 2;
    private const uint InnerGroup = 4;

    /// <summary>Collects polygons given by their corner positions; coincident positions become one vertex, and corners that collapse are dropped.</summary>
    private sealed class Shape
    {
        private readonly PolyMeshBuilder _builder = new();
        private readonly Dictionary<(long, long, long), int> _weld = new();

        private int Vertex(Vector3 p)
        {
            var key = ((long)Math.Round(p.X * 1e5), (long)Math.Round(p.Y * 1e5), (long)Math.Round(p.Z * 1e5));
            if (!_weld.TryGetValue(key, out var index))
            {
                index = _builder.AddVertex(p);
                _weld[key] = index;
            }
            return index;
        }

        public void Face(IReadOnlyList<Vector3> corners, IReadOnlyList<Vector2> uv, int material, uint smoothing)
        {
            var vertices = new List<int>(corners.Count);
            var uvs = new List<Vector2>(corners.Count);
            for (int i = 0; i < corners.Count; ++i)
            {
                int v = Vertex(corners[i]);
                if (vertices.Count > 0 && vertices[^1] == v)
                    continue;
                vertices.Add(v);
                uvs.Add(uv[i]);
            }
            while (vertices.Count > 1 && vertices[0] == vertices[^1])
            {
                vertices.RemoveAt(vertices.Count - 1);
                uvs.RemoveAt(uvs.Count - 1);
            }
            if (vertices.Count < 3 || vertices.Distinct().Count() != vertices.Count)
                return;
            _builder.AddFace(vertices, uvs, material, smoothing);
        }

        /// <summary>A grid of quads over the parallelogram origin + u * s + v * t, wound counter-clockwise seen from where cross(u, v) points.</summary>
        public void Patch(Vector3 origin, Vector3 u, Vector3 v, int segsU, int segsV, int material, uint smoothing)
        {
            for (int j = 0; j < segsV; ++j)
            {
                for (int i = 0; i < segsU; ++i)
                {
                    float u0 = i / (float)segsU, u1 = (i + 1) / (float)segsU, v0 = j / (float)segsV, v1 = (j + 1) / (float)segsV;
                    Face(
                        new[] { origin + u * u0 + v * v0, origin + u * u1 + v * v0, origin + u * u1 + v * v1, origin + u * u0 + v * v1 },
                        new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1) },
                        material, smoothing);
                }
            }
        }

        public PolyMesh ToMesh() => _builder.ToMesh();
    }

    private static PolyMesh BuildBox(BoxParams p)
    {
        float w = p.Width, d = p.Depth, h = p.Height;
        var s = new Shape();
        // Material IDs as in 3ds Max: 1 bottom, 2 top, 3 front (+Z), 4 right (+X), 5 back (-Z), 6 left (-X).
        s.Patch(new Vector3(-w / 2, 0, -d / 2), new Vector3(w, 0, 0), new Vector3(0, 0, d), p.WidthSegs, p.DepthSegs, 1, 0);
        s.Patch(new Vector3(-w / 2, h, d / 2), new Vector3(w, 0, 0), new Vector3(0, 0, -d), p.WidthSegs, p.DepthSegs, 2, 0);
        s.Patch(new Vector3(-w / 2, 0, d / 2), new Vector3(w, 0, 0), new Vector3(0, h, 0), p.WidthSegs, p.HeightSegs, 3, 0);
        s.Patch(new Vector3(w / 2, 0, d / 2), new Vector3(0, 0, -d), new Vector3(0, h, 0), p.DepthSegs, p.HeightSegs, 4, 0);
        s.Patch(new Vector3(w / 2, 0, -d / 2), new Vector3(-w, 0, 0), new Vector3(0, h, 0), p.WidthSegs, p.HeightSegs, 5, 0);
        s.Patch(new Vector3(-w / 2, 0, -d / 2), new Vector3(0, 0, d), new Vector3(0, h, 0), p.DepthSegs, p.HeightSegs, 6, 0);
        return s.ToMesh();
    }

    private static PolyMesh BuildPlane(PlaneParams p)
    {
        var s = new Shape();
        s.Patch(new Vector3(-p.Width / 2, 0, p.Depth / 2), new Vector3(p.Width, 0, 0), new Vector3(0, 0, -p.Depth), p.WidthSegs, p.DepthSegs, 1, 0);
        return s.ToMesh();
    }

    /// <summary>The point at angle number <paramref name="i"/> of <paramref name="n"/>, counter-clockwise seen from above. The index wraps so that the seam is exact.</summary>
    private static Vector3 Ring(float radius, float y, int i, int n)
    {
        double a = 2.0 * Math.PI * (i % n) / n;
        return new Vector3((float)(radius * Math.Cos(a)), y, (float)(-radius * Math.Sin(a)));
    }

    /// <summary>The wall of a revolved shape between two radii, wound to face outward; <paramref name="inward"/> reverses it.</summary>
    private static void Wall(Shape s, Func<float, float> radiusAt, float height, int heightSegs, int sides, int material, uint smoothing, bool inward)
    {
        for (int j = 0; j < heightSegs; ++j)
        {
            float t0 = j / (float)heightSegs, t1 = (j + 1) / (float)heightSegs;
            for (int i = 0; i < sides; ++i)
            {
                var corners = new[]
                {
                    Ring(radiusAt(t0), height * t0, i, sides), Ring(radiusAt(t0), height * t0, i + 1, sides),
                    Ring(radiusAt(t1), height * t1, i + 1, sides), Ring(radiusAt(t1), height * t1, i, sides),
                };
                var uv = new[]
                {
                    new Vector2(i / (float)sides, t0), new Vector2((i + 1) / (float)sides, t0),
                    new Vector2((i + 1) / (float)sides, t1), new Vector2(i / (float)sides, t1),
                };
                if (inward)
                {
                    Array.Reverse(corners);
                    Array.Reverse(uv);
                }
                s.Face(corners, uv, material, smoothing);
            }
        }
    }

    /// <summary>A flat disc or ring at height <paramref name="y"/> from <paramref name="inner"/> to <paramref name="outer"/>, facing up (or down when <paramref name="up"/> is false).</summary>
    private static void Cap(Shape s, float inner, float outer, float y, int rings, int sides, int material, uint smoothing, bool up)
    {
        float radiusOf(int k) => inner + (outer - inner) * k / rings;
        Vector2 Uv(float radius, int i)
        {
            double a = 2.0 * Math.PI * i / sides;
            float q = outer > 0 ? radius / outer : 0;
            return new Vector2(0.5f + 0.5f * q * (float)Math.Cos(a), 0.5f + 0.5f * q * (float)Math.Sin(a));
        }

        if (inner <= 1e-6f && rings == 1)
        {
            var corners = new List<Vector3>();
            var uv = new List<Vector2>();
            for (int i = 0; i < sides; ++i)
            {
                corners.Add(Ring(outer, y, i, sides));
                uv.Add(Uv(outer, i));
            }
            if (!up)
            {
                corners.Reverse();
                uv.Reverse();
            }
            s.Face(corners, uv, material, smoothing);
            return;
        }

        for (int k = 0; k < rings; ++k)
        {
            float r0 = radiusOf(k), r1 = radiusOf(k + 1);
            for (int i = 0; i < sides; ++i)
            {
                var corners = new[] { Ring(r0, y, i, sides), Ring(r1, y, i, sides), Ring(r1, y, i + 1, sides), Ring(r0, y, i + 1, sides) };
                var uv = new[] { Uv(r0, i), Uv(r1, i), Uv(r1, i + 1), Uv(r0, i + 1) };
                if (!up)
                {
                    Array.Reverse(corners);
                    Array.Reverse(uv);
                }
                // A ring of zero radius collapses its two corners, which leaves a triangle.
                s.Face(corners, uv, material, smoothing);
            }
        }
    }

    private static PolyMesh BuildRevolved(float radius1, float radius2, float height, int heightSegs, int capSegs, int sides, bool smooth)
    {
        var s = new Shape();
        // IDs: 1 side, 2 top, 3 bottom.
        Wall(s, t => radius1 + (radius2 - radius1) * t, height, heightSegs, sides, 1, smooth ? SideGroup : 0, inward: false);
        if (radius2 > 1e-6f)
            Cap(s, 0, radius2, height, capSegs, sides, 2, smooth ? CapGroup : 0, up: true);
        if (radius1 > 1e-6f)
            Cap(s, 0, radius1, 0, capSegs, sides, 3, smooth ? CapGroup : 0, up: false);
        return s.ToMesh();
    }

    private static PolyMesh BuildTube(TubeParams p)
    {
        float outer = p.Radius1, inner = Math.Min(p.Radius2, outer * 0.99f);
        var s = new Shape();
        // IDs: 1 outer wall, 2 top, 3 bottom, 4 inner wall.
        Wall(s, _ => outer, p.Height, p.HeightSegs, p.Sides, 1, p.Smooth ? SideGroup : 0, inward: false);
        Wall(s, _ => inner, p.Height, p.HeightSegs, p.Sides, 4, p.Smooth ? InnerGroup : 0, inward: true);
        Cap(s, inner, outer, p.Height, p.CapSegs, p.Sides, 2, p.Smooth ? CapGroup : 0, up: true);
        Cap(s, inner, outer, 0, p.CapSegs, p.Sides, 3, p.Smooth ? CapGroup : 0, up: false);
        return s.ToMesh();
    }

    private static PolyMesh BuildSphere(SphereParams p)
    {
        float r = p.Radius;
        int segments = p.Segments, rings = Math.Max(2, segments / 2);
        uint sg = p.Smooth ? SideGroup : 0;
        Vector3 Point(int i, int j)
        {
            double phi = -Math.PI / 2 + Math.PI * j / rings;
            float ring = j == 0 || j == rings ? 0f : (float)(r * Math.Cos(phi));
            float y = j == 0 ? 0f : j == rings ? 2 * r : r + (float)(r * Math.Sin(phi));
            return Ring(ring, y, i, segments);
        }

        var s = new Shape();
        for (int j = 0; j < rings; ++j)
        {
            for (int i = 0; i < segments; ++i)
            {
                float u0 = i / (float)segments, u1 = (i + 1) / (float)segments, v0 = j / (float)rings, v1 = (j + 1) / (float)rings;
                s.Face(
                    new[] { Point(i, j), Point(i + 1, j), Point(i + 1, j + 1), Point(i, j + 1) },
                    new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1) },
                    1, sg);
            }
        }
        return s.ToMesh();
    }

    private static PolyMesh BuildGeoSphere(GeoSphereParams p)
    {
        float t = (1f + MathF.Sqrt(5f)) / 2f;
        var v = new[]
        {
            new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0),
            new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t),
            new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1),
        }.Select(Vector3.Normalize).ToArray();
        var faces = new (int, int, int)[]
        {
            (0, 11, 5), (0, 5, 1), (0, 1, 7), (0, 7, 10), (0, 10, 11), (1, 5, 9), (5, 11, 4), (11, 10, 2), (10, 7, 6), (7, 1, 8),
            (3, 9, 4), (3, 4, 2), (3, 2, 6), (3, 6, 8), (3, 8, 9), (4, 9, 5), (2, 4, 11), (6, 2, 10), (8, 6, 7), (9, 8, 1),
        };

        int n = p.Segments;
        float r = p.Radius;
        uint sg = p.Smooth ? SideGroup : 0;
        Vector3 Place(Vector3 direction) => Vector3.Normalize(direction) * r + new Vector3(0, r, 0);
        Vector2 Uv(Vector3 direction)
        {
            var d = Vector3.Normalize(direction);
            return new Vector2(0.5f + MathF.Atan2(-d.Z, d.X) / (2f * MathF.PI), 0.5f + MathF.Asin(Math.Clamp(d.Y, -1f, 1f)) / MathF.PI);
        }

        var s = new Shape();
        foreach (var (ia, ib, ic) in faces)
        {
            var a = v[ia];
            var b = v[ib];
            var c = v[ic];
            // Make sure the base triangle faces outward whatever the listing order.
            if (Vector3.Dot(Vector3.Cross(b - a, c - a), a + b + c) < 0)
                (b, c) = (c, b);
            Vector3 P(int i, int j) => a + (b - a) * (i / (float)n) + (c - a) * (j / (float)n);
            void Tri(Vector3 x, Vector3 y, Vector3 z) =>
                s.Face(new[] { Place(x), Place(y), Place(z) }, new[] { Uv(x), Uv(y), Uv(z) }, 1, sg);
            for (int i = 0; i < n; ++i)
            {
                for (int j = 0; j < n - i; ++j)
                {
                    Tri(P(i, j), P(i + 1, j), P(i, j + 1));
                    if (i + j < n - 1)
                        Tri(P(i + 1, j), P(i + 1, j + 1), P(i, j + 1));
                }
            }
        }
        return s.ToMesh();
    }

    private static PolyMesh BuildTorus(TorusParams p)
    {
        float major = p.Radius1, minor = p.Radius2;
        int segments = p.Segments, sides = p.Sides;
        uint sg = p.Smooth ? SideGroup : 0;
        Vector3 Point(int i, int j)
        {
            double phi = 2.0 * Math.PI * (j % sides) / sides;
            float ring = major + (float)(minor * Math.Cos(phi));
            return Ring(ring, minor + (float)(minor * Math.Sin(phi)), i, segments);
        }

        var s = new Shape();
        for (int j = 0; j < sides; ++j)
        {
            for (int i = 0; i < segments; ++i)
            {
                float u0 = i / (float)segments, u1 = (i + 1) / (float)segments, v0 = j / (float)sides, v1 = (j + 1) / (float)sides;
                s.Face(
                    new[] { Point(i, j), Point(i + 1, j), Point(i + 1, j + 1), Point(i, j + 1) },
                    new[] { new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1) },
                    1, sg);
            }
        }
        return s.ToMesh();
    }

    private static PolyMesh BuildPyramid(PyramidParams p)
    {
        float w = p.Width, d = p.Depth, h = p.Height;
        var apex = new Vector3(0, h, 0);
        var s = new Shape();
        // IDs: 1 base, 2 front (+Z), 3 right (+X), 4 back (-Z), 5 left (-X).
        s.Patch(new Vector3(-w / 2, 0, -d / 2), new Vector3(w, 0, 0), new Vector3(0, 0, d), p.WidthSegs, p.DepthSegs, 1, 0);

        void Side(Vector3 from, Vector3 to, int segs, int material)
        {
            for (int j = 0; j < p.HeightSegs; ++j)
            {
                float t0 = j / (float)p.HeightSegs, t1 = (j + 1) / (float)p.HeightSegs;
                for (int i = 0; i < segs; ++i)
                {
                    float u0 = i / (float)segs, u1 = (i + 1) / (float)segs;
                    var b0 = Vector3.Lerp(from, to, u0);
                    var b1 = Vector3.Lerp(from, to, u1);
                    s.Face(
                        new[] { Vector3.Lerp(b0, apex, t0), Vector3.Lerp(b1, apex, t0), Vector3.Lerp(b1, apex, t1), Vector3.Lerp(b0, apex, t1) },
                        new[] { new Vector2(u0, t0), new Vector2(u1, t0), new Vector2(u1, t1), new Vector2(u0, t1) },
                        material, 0);
                }
            }
        }
        Side(new Vector3(-w / 2, 0, d / 2), new Vector3(w / 2, 0, d / 2), p.WidthSegs, 2);
        Side(new Vector3(w / 2, 0, d / 2), new Vector3(w / 2, 0, -d / 2), p.DepthSegs, 3);
        Side(new Vector3(w / 2, 0, -d / 2), new Vector3(-w / 2, 0, -d / 2), p.WidthSegs, 4);
        Side(new Vector3(-w / 2, 0, -d / 2), new Vector3(-w / 2, 0, d / 2), p.DepthSegs, 5);
        return s.ToMesh();
    }
}

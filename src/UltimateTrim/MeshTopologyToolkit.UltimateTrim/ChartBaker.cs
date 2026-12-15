using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Writes the trim UVs of one chart: turns the unfolded layout into the trim frame, cuts it at the bevels and emits the triangles.</summary>
    internal sealed class ChartBaker
    {
        internal struct PolyVertex
        {
            public float X, Y, W0, W1, W2;
        }

        private readonly TriMesh _mesh;
        private readonly IReadOnlyList<int> _triangles;
        private readonly Vector2[] _local;
        private readonly AxisMap _mapX;
        private readonly AxisMap _mapY;

        /// <summary>A stable color of the chart for the chart color view.</summary>
        public Vector4 Color { get; }

        public float Width { get; }
        public float Height { get; }

        public ChartBaker(TriMesh mesh, ChartMapping mapping, TrimGenerationArguments args, UnwrapOptions options)
        {
            _mesh = mesh;
            Color = ChartColor(mapping.Id);
            _triangles = mapping.EnumerateTriangles().ToList();
            var layout = ChartUnfolder.Unfold(mesh, _triangles, mapping.Kind, mapping.NormalVector);

            // Turn the layout so that the trim runs along x.
            var angle = (mapping.Angle + 90.0f * mapping.Rotation) * MathF.PI / 180.0f;
            var cos = MathF.Cos(angle);
            var sin = MathF.Sin(angle);
            _local = new Vector2[layout.Coords.Length];
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            for (int i = 0; i < _local.Length; ++i)
            {
                var p = layout.Coords[i];
                var q = new Vector2(p.X * cos + p.Y * sin, -p.X * sin + p.Y * cos);
                if (mapping.FlipU)
                    q.X = -q.X;
                if (mapping.FlipV)
                    q.Y = -q.Y;
                _local[i] = q;
                min = Vector2.Min(min, q);
                max = Vector2.Max(max, q);
            }
            if (_local.Length == 0)
            {
                min = max = Vector2.Zero;
            }
            for (int i = 0; i < _local.Length; ++i)
                _local[i] -= min;
            Width = max.X - min.X;
            Height = max.Y - min.Y;

            var recepie = args.TrimRecepies[Math.Clamp(mapping.Trim, 0, args.TrimRecepies.Count - 1)];
            var scale = mapping.Scale > 0 ? mapping.Scale : 1.0f;
            var w = Width > 1e-9f ? Width : 1.0f;
            var h = Height > 1e-9f ? Height : 1.0f;
            var uvLeft = recepie.TexCoord.X;
            var uvRight = recepie.TexCoord.X + recepie.TexCoordSize.X;
            var uvTop = recepie.TexCoord.Y;
            var uvBottom = recepie.TexCoord.Y + recepie.TexCoordSize.Y;

            var request = new Vector2(w, h) * args.UnitsToUV * scale;
            if (!mapping.Slice)
            {
                _mapX = AxisMap.Linear(uvLeft + mapping.OffsetU * recepie.TexCoordSize.X, request.X / w);
                _mapY = AxisMap.Linear(uvBottom + mapping.OffsetV * recepie.TexCoordSize.Y, -request.Y / h);
                return;
            }

            // A chart bigger than the trim is shrunk as a whole.
            if (request.X > recepie.TexCoordSize.X || request.Y > recepie.TexCoordSize.Y)
                request *= MathF.Min(recepie.TexCoordSize.X / request.X, recepie.TexCoordSize.Y / request.Y);

            var (left, right) = TrimSlicer.GetSliceFactors(request.X, recepie.TexCoordSize.X, recepie.BevelSize.X, options.MaxDeviation);
            if (mapping.SnapToRight)
                (left, right) = (right, left);
            var (bottom, top) = TrimSlicer.GetSliceFactors(request.Y, recepie.TexCoordSize.Y, recepie.BevelSize.Y, options.MaxDeviation);
            if (mapping.SnapToBottom)
                (bottom, top) = (top, bottom);
            if (right == 0 || left == 0)
                request.X = recepie.TexCoordSize.X;
            if (bottom == 0 || top == 0)
                request.Y = recepie.TexCoordSize.Y;

            if (right == 0 || left == 0)
                _mapX = AxisMap.Stretch(w, uvLeft, uvRight);
            else
                _mapX = AxisMap.Sliced(w, uvLeft, uvRight, request.X / w, left * w);

            // Local y grows up while V grows down.
            if (top == 0 || bottom == 0)
                _mapY = AxisMap.Stretch(h, uvBottom, uvTop);
            else
                _mapY = AxisMap.Sliced(h, uvBottom, uvTop, -request.Y / h, top * h);
        }

        /// <summary>A color that differs from the colors of the neighbouring chart numbers.</summary>
        public static Vector4 ChartColor(int id)
        {
            var hue = (id * 0.381966f) % 1.0f;
            var h = hue * 6.0f;
            var f = h - MathF.Floor(h);
            const float v = 0.9f, s = 0.55f;
            var p = v * (1 - s);
            var q = v * (1 - s * f);
            var t = v * (1 - s * (1 - f));
            return ((int)h % 6) switch
            {
                0 => new Vector4(v, t, p, 1),
                1 => new Vector4(q, v, p, 1),
                2 => new Vector4(p, v, t, 1),
                3 => new Vector4(p, q, v, 1),
                4 => new Vector4(t, p, v, 1),
                _ => new Vector4(v, p, q, 1),
            };
        }

        public bool HasTriangle(int index) => index >= 0 && index < _triangles.Count;

        public IReadOnlyList<int> Triangles => _triangles;

        /// <summary>Emits the triangle number <paramref name="index"/> of the chart (cut at the bevels when needed).</summary>
        public void Emit(int index, UnwrapMeshBuilder builder)
        {
            var corners = _mesh.Tris[_triangles[index]];
            foreach (var (poly, uv) in Cut(index))
            {
                var vertices = new int[poly.Count][];
                var uvs = new int[poly.Count];
                for (int i = 0; i < poly.Count; ++i)
                {
                    var p = poly[i];
                    vertices[i] = builder.Interpolate(corners, p.W0, p.W1, p.W2);
                    uvs[i] = builder.AddTexCoord(uv[i]);
                }
                for (int i = 1; i + 1 < poly.Count; ++i)
                    builder.AddTriangle(vertices[0], uvs[0], vertices[i], uvs[i], vertices[i + 1], uvs[i + 1]);
            }
        }

        /// <summary>The UV triangles of the whole chart (three points each).</summary>
        public IEnumerable<Vector2[]> GetUvTriangles()
        {
            for (int index = 0; index < _triangles.Count; ++index)
            {
                if (_mesh.Tris[_triangles[index]].Degenerate)
                    continue;
                foreach (var (poly, uv) in Cut(index))
                    for (int i = 1; i + 1 < poly.Count; ++i)
                        yield return new[] { uv[0], uv[i], uv[i + 1] };
            }
        }

        /// <summary>Cuts the triangle at the bevel lines. Returns convex polygons with the barycentric weights and the UV of every vertex.</summary>
        private IEnumerable<(List<PolyVertex> Poly, Vector2[] Uv)> Cut(int index)
        {
            var a = _local[3 * index];
            var b = _local[3 * index + 1];
            var c = _local[3 * index + 2];

            var start = new List<PolyVertex>
            {
                new PolyVertex { X = a.X, Y = a.Y, W0 = 1 },
                new PolyVertex { X = b.X, Y = b.Y, W1 = 1 },
                new PolyVertex { X = c.X, Y = c.Y, W2 = 1 },
            };

            var polygons = new List<(List<PolyVertex> Poly, int SideX, int SideY)> { (start, 0, 0) };
            if (_mapX.Break >= 0)
            {
                var next = new List<(List<PolyVertex>, int, int)>();
                foreach (var (poly, sx, sy) in polygons)
                {
                    var (lo, hi) = Split(poly, true, _mapX.Break);
                    if (lo.Count >= 3) next.Add((lo, 0, sy));
                    if (hi.Count >= 3) next.Add((hi, 1, sy));
                }
                polygons = next;
            }
            if (_mapY.Break >= 0)
            {
                var next = new List<(List<PolyVertex>, int, int)>();
                foreach (var (poly, sx, sy) in polygons)
                {
                    var (lo, hi) = Split(poly, false, _mapY.Break);
                    if (lo.Count >= 3) next.Add((lo, sx, 0));
                    if (hi.Count >= 3) next.Add((hi, sx, 1));
                }
                polygons = next;
            }

            foreach (var (poly, sx, sy) in polygons)
            {
                // Drop slivers produced by cutting exactly through a vertex.
                if (poly.Count == 3 && TinyArea(poly[0], poly[1], poly[2]))
                    continue;
                var uv = new Vector2[poly.Count];
                for (int i = 0; i < poly.Count; ++i)
                    uv[i] = new Vector2(_mapX.Evaluate(poly[i].X, sx), _mapY.Evaluate(poly[i].Y, sy));
                yield return (poly, uv);
            }
        }

        private static bool TinyArea(PolyVertex a, PolyVertex b, PolyVertex c)
        {
            var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            return MathF.Abs(area) < 1e-12f;
        }

        /// <summary>Splits a convex polygon by the line x = value (or y = value).</summary>
        private static (List<PolyVertex> Lo, List<PolyVertex> Hi) Split(List<PolyVertex> poly, bool alongX, float value)
        {
            var lo = new List<PolyVertex>();
            var hi = new List<PolyVertex>();
            float Coord(PolyVertex v) => alongX ? v.X : v.Y;
            for (int i = 0; i < poly.Count; ++i)
            {
                var cur = poly[i];
                var nxt = poly[(i + 1) % poly.Count];
                var dc = Coord(cur) - value;
                var dn = Coord(nxt) - value;
                if (dc <= 0) lo.Add(cur);
                if (dc >= 0) hi.Add(cur);
                if ((dc < 0 && dn > 0) || (dc > 0 && dn < 0))
                {
                    var t = dc / (dc - dn);
                    var mid = new PolyVertex
                    {
                        X = cur.X + (nxt.X - cur.X) * t,
                        Y = cur.Y + (nxt.Y - cur.Y) * t,
                        W0 = cur.W0 + (nxt.W0 - cur.W0) * t,
                        W1 = cur.W1 + (nxt.W1 - cur.W1) * t,
                        W2 = cur.W2 + (nxt.W2 - cur.W2) * t,
                    };
                    if (alongX) mid.X = value; else mid.Y = value;
                    lo.Add(mid);
                    hi.Add(mid);
                }
            }
            return (lo, hi);
        }
    }
}

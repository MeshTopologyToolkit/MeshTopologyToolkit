using System.Numerics;

namespace MeshTopologyToolkit.UltimateTrim
{
    /// <summary>Builds the result mesh of an unwrap: the attributes of the source mesh plus a new first texture coordinate set.</summary>
    internal sealed class UnwrapMeshBuilder
    {
        private readonly SeparatedIndexedMesh _source;
        private readonly MeshAttributeKey[] _keys;
        private readonly IMeshVertexAttribute[] _values;
        private readonly IReadOnlyList<int>[] _sourceIndices;
        private readonly List<int>[] _indices;
        private readonly int _texCoordSlot;
        private readonly IMeshVertexAttribute<Vector2> _texCoords = new ListMeshVertexAttribute<Vector2>();
        private readonly IMeshVertexAttribute<Vector2>? _sourceTexCoords;
        private readonly Dictionary<(int Slot, int From, int To, int T), int> _edgeCache = new Dictionary<(int, int, int, int), int>();
        private readonly List<MeshDrawCall> _drawCalls = new List<MeshDrawCall>();
        private int _drawCallStart;

        private readonly int _colorSlot = -1;
        private readonly IMeshVertexAttribute<Vector4> _colors = new ListMeshVertexAttribute<Vector4>();

        /// <summary>The color given to the triangles added next, when the builder paints charts.</summary>
        public Vector4 CurrentColor { get; set; } = Vector4.One;

        public UnwrapMeshBuilder(SeparatedIndexedMesh source, bool paintCharts = false)
        {
            _source = source;
            var keys = source.GetAttributeKeys().ToList();
            if (!keys.Contains(MeshAttributeKey.TexCoord))
                keys.Add(MeshAttributeKey.TexCoord);
            if (paintCharts && !keys.Contains(MeshAttributeKey.Color))
                keys.Add(MeshAttributeKey.Color);
            _keys = keys.ToArray();
            _values = new IMeshVertexAttribute[_keys.Length];
            _sourceIndices = new IReadOnlyList<int>[_keys.Length];
            _indices = new List<int>[_keys.Length];
            _texCoordSlot = Array.IndexOf(_keys, MeshAttributeKey.TexCoord);
            if (paintCharts)
                _colorSlot = Array.IndexOf(_keys, MeshAttributeKey.Color);
            for (int i = 0; i < _keys.Length; ++i)
            {
                _indices[i] = new List<int>();
                var existing = source.HasAttribute(_keys[i]);
                _sourceIndices[i] = existing ? source.GetAttributeIndices(_keys[i]) : Array.Empty<int>();
                if (i == _texCoordSlot)
                {
                    if (source.TryGetAttribute<Vector2>(_keys[i], out var sourceTexCoords))
                        _sourceTexCoords = sourceTexCoords;
                }
                else if (i != _colorSlot && existing)
                {
                    _values[i] = CopyAsList(source.GetAttribute(_keys[i]));
                }
            }
        }

        /// <summary>A plain list copy of an attribute. Spatially indexed attributes merge equal values when elements are added, which breaks the element numbering.</summary>
        private static IMeshVertexAttribute CopyAsList(IMeshVertexAttribute attribute)
        {
            var method = typeof(UnwrapMeshBuilder).GetMethod(nameof(CopyAsListTyped), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
            return (IMeshVertexAttribute)method.MakeGenericMethod(attribute.GetElementType()).Invoke(null, new object[] { attribute })!;
        }

        private static IMeshVertexAttribute CopyAsListTyped<T>(IMeshVertexAttribute attribute) where T : notnull
            => new ListMeshVertexAttribute<T>((IEnumerable<T>)attribute);

        public int CornerCount => _indices[0].Count;

        public int AddTexCoord(Vector2 uv) => _texCoords.Add(uv);

        /// <summary>The attribute indices (one per attribute slot) of the point with the barycentric weights inside the corners of a triangle.</summary>
        public int[] Interpolate(TriMesh.Tri corners, float w0, float w1, float w2)
        {
            var result = new int[_keys.Length];
            for (int s = 0; s < _keys.Length; ++s)
            {
                if (s == _texCoordSlot || s == _colorSlot)
                    continue;
                var src = _sourceIndices[s];
                int i0 = src[corners.A], i1 = src[corners.B], i2 = src[corners.C];
                result[s] = Blend(s, i0, i1, i2, w0, w1, w2);
            }
            return result;
        }

        private int Blend(int slot, int i0, int i1, int i2, float w0, float w1, float w2)
        {
            const float eps = 1e-5f;
            if (w1 < eps && w2 < eps) return i0;
            if (w0 < eps && w2 < eps) return i1;
            if (w0 < eps && w1 < eps) return i2;
            if (w2 < eps) return Edge(slot, i0, i1, w1 / (w0 + w1));
            if (w0 < eps) return Edge(slot, i1, i2, w2 / (w1 + w2));
            if (w1 < eps) return Edge(slot, i0, i2, w2 / (w0 + w2));
            var ab = _values[slot].Lerp(i0, i1, w1 / (w0 + w1));
            return _values[slot].Lerp(ab, i2, w2);
        }

        private int Edge(int slot, int from, int to, float t)
        {
            if (t < 1e-5f) return from;
            if (t > 1 - 1e-5f) return to;
            if (from > to)
            {
                (from, to) = (to, from);
                t = 1 - t;
            }
            var key = (slot, from, to, (int)MathF.Round(t * 100000.0f));
            if (!_edgeCache.TryGetValue(key, out var index))
            {
                index = _values[slot].Lerp(from, to, t);
                _edgeCache.Add(key, index);
            }
            return index;
        }

        public void AddTriangle(int[] a, int uvA, int[] b, int uvB, int[] c, int uvC)
        {
            for (int s = 0; s < _keys.Length; ++s)
            {
                if (s == _texCoordSlot || s == _colorSlot)
                    continue;
                _indices[s].Add(a[s]);
                _indices[s].Add(b[s]);
                _indices[s].Add(c[s]);
            }
            AddColors();
            _indices[_texCoordSlot].Add(uvA);
            _indices[_texCoordSlot].Add(uvB);
            _indices[_texCoordSlot].Add(uvC);
        }

        private void AddColors()
        {
            if (_colorSlot < 0)
                return;
            var index = _colors.Add(CurrentColor);
            _indices[_colorSlot].Add(index);
            _indices[_colorSlot].Add(index);
            _indices[_colorSlot].Add(index);
        }

        /// <summary>Copies a triangle that is not part of any chart with its original texture coordinates.</summary>
        public void AddOriginalTriangle(TriMesh.Tri corners)
        {
            for (int k = 0; k < 3; ++k)
            {
                var corner = corners.Corner(k);
                for (int s = 0; s < _keys.Length; ++s)
                {
                    if (s == _texCoordSlot || s == _colorSlot)
                        continue;
                    _indices[s].Add(_sourceIndices[s][corner]);
                }
                if (_colorSlot >= 0)
                    _indices[_colorSlot].Add(_colors.Add(CurrentColor));
                var uv = Vector2.Zero;
                if (_sourceTexCoords != null)
                    uv = _sourceTexCoords[_sourceIndices[_texCoordSlot][corner]];
                _indices[_texCoordSlot].Add(_texCoords.Add(uv));
            }
        }

        /// <summary>Closes the draw call (the triangles added since the previous one) that came from the given source draw call.</summary>
        public void EndDrawCall(MeshDrawCall source)
        {
            var count = CornerCount - _drawCallStart;
            _drawCalls.Add(new MeshDrawCall(source.LodLevel, source.MaterialIndex, MeshTopology.TriangleList, _drawCallStart, count));
            _drawCallStart = CornerCount;
        }

        public SeparatedIndexedMesh Build()
        {
            var result = new SeparatedIndexedMesh(_source.Name);
            for (int s = 0; s < _keys.Length; ++s)
            {
                var values = s == _texCoordSlot ? (IMeshVertexAttribute)_texCoords : s == _colorSlot ? _colors : _values[s];
                result.AddAttribute(_keys[s], values, _indices[s]);
            }
            foreach (var call in _drawCalls)
                result.DrawCalls.Add(call);
            return result;
        }
    }
}

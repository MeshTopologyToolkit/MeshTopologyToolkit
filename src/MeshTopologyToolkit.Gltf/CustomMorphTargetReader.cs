using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using System.Collections.Generic;
using System.Numerics;

namespace MeshTopologyToolkit.Gltf
{
    /// <summary>
    /// One morph target of one glTF primitive: the offsets of the vertices that the primitive uses.
    /// </summary>
    internal class CustomMorphTargetReader : IPrimitiveMorphTargetReader
    {
        private readonly IReadOnlyList<IVertexBuilder> _vertices;
        private readonly IReadOnlyList<int> _sourceVertices;
        private readonly IMeshVertexAttribute<Vector3>? _positionDeltas;
        private readonly IMeshVertexAttribute<Vector3>? _normalDeltas;
        private readonly List<int> _targetIndices = new List<int>();

        /// <param name="vertices">The vertices of the primitive.</param>
        /// <param name="sourceVertices">For every vertex of the primitive, its index in the source mesh (and in the deltas).</param>
        public CustomMorphTargetReader(MorphTarget target, IReadOnlyList<IVertexBuilder> vertices, IReadOnlyList<int> sourceVertices)
        {
            _vertices = vertices;
            _sourceVertices = sourceVertices;
            _positionDeltas = target.PositionDeltas;
            _normalDeltas = target.NormalDeltas;

            // Only the vertices that move are listed.
            for (int i = 0; i < sourceVertices.Count; i++)
            {
                if (PositionDelta(i) != Vector3.Zero || NormalDelta(i) != Vector3.Zero)
                    _targetIndices.Add(i);
            }
        }

        private Vector3 PositionDelta(int vertex)
        {
            var source = _sourceVertices[vertex];
            return _positionDeltas != null && source < _positionDeltas.Count ? _positionDeltas[source] : Vector3.Zero;
        }

        private Vector3 NormalDelta(int vertex)
        {
            var source = _sourceVertices[vertex];
            return _normalDeltas != null && source < _normalDeltas.Count ? _normalDeltas[source] : Vector3.Zero;
        }

        public IReadOnlyCollection<int> GetTargetIndices() => _targetIndices;

        public IVertexBuilder GetVertex(int index) => _vertices[index];

        public VertexBuilder<VertexGeometryDelta, VertexMaterialDelta, VertexEmpty> GetVertexDelta(int index)
        {
            var position = PositionDelta(index);
            var normal = NormalDelta(index);
            var tangent = Vector3.Zero;
            var geometry = new VertexGeometryDelta(position, normal, tangent);
            var material = new VertexMaterialDelta();
            var skinning = new VertexEmpty();
            return new VertexBuilder<VertexGeometryDelta, VertexMaterialDelta, VertexEmpty>(geometry, material, skinning);
        }
    }
}

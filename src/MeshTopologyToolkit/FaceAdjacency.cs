using System;
using System.Collections.Generic;
using System.Numerics;

namespace MeshTopologyToolkit
{
    /// <summary>
    /// Adjacency of polygons given as lists of vertex indices: face normals, edges and the faces around edges and vertices.
    /// Built once; it does not follow later changes of the positions or faces.
    /// </summary>
    public sealed class FaceAdjacency
    {
        private readonly Dictionary<EdgeKey, List<int>> _edgeFaces = new Dictionary<EdgeKey, List<int>>();
        private readonly List<int>?[] _vertexFaces;
        private readonly Vector3[] _faceNormals;
        private readonly List<EdgeKey> _edges = new List<EdgeKey>();

        /// <summary>
        /// Builds the adjacency. Each face lists its corners in order; indices outside of <paramref name="positions"/> are skipped.
        /// </summary>
        public FaceAdjacency(IReadOnlyList<Vector3> positions, IReadOnlyList<IReadOnlyList<int>> faces)
        {
            Faces = faces;
            _vertexFaces = new List<int>?[positions.Count];
            _faceNormals = new Vector3[faces.Count];
            for (int f = 0; f < faces.Count; ++f)
            {
                var face = faces[f];
                int n = face.Count;
                var normal = Vector3.Zero;
                for (int i = 0; i < n; ++i)
                {
                    int a = face[i], b = face[(i + 1) % n];
                    if (a < 0 || b < 0 || a >= _vertexFaces.Length || b >= _vertexFaces.Length)
                        continue;
                    (_vertexFaces[a] ??= new List<int>()).Add(f);
                    var key = new EdgeKey(a, b);
                    if (!_edgeFaces.TryGetValue(key, out var around))
                    {
                        _edgeFaces[key] = around = new List<int>(2);
                        _edges.Add(key);
                    }
                    around.Add(f);

                    var pa = positions[a];
                    var pb = positions[b];
                    normal.X += (pa.Y - pb.Y) * (pa.Z + pb.Z);
                    normal.Y += (pa.Z - pb.Z) * (pa.X + pb.X);
                    normal.Z += (pa.X - pb.X) * (pa.Y + pb.Y);
                }
                _faceNormals[f] = normal;
            }
        }

        /// <summary>The vertex indices of every face.</summary>
        public IReadOnlyList<IReadOnlyList<int>> Faces { get; }

        public int FaceCount => _faceNormals.Length;

        public int VertexCount => _vertexFaces.Length;

        /// <summary>Every edge once, in the order the faces introduce them.</summary>
        public IReadOnlyList<EdgeKey> Edges => _edges;

        public IReadOnlyList<int> FacesOfEdge(EdgeKey edge) => _edgeFaces.TryGetValue(edge, out var faces) ? faces : (IReadOnlyList<int>)Array.Empty<int>();

        public IReadOnlyList<int> FacesOfVertex(int vertex) => _vertexFaces[vertex] ?? (IReadOnlyList<int>)Array.Empty<int>();

        /// <summary>The Newell vector of a face: its direction is the face normal and its length is twice the area.</summary>
        public Vector3 FaceNormalVector(int face) => _faceNormals[face];

        public float FaceArea(int face) => _faceNormals[face].Length() * 0.5f;

        /// <summary>The unit normal of a face, or +Y for a degenerate one.</summary>
        public Vector3 FaceNormal(int face)
        {
            var n = _faceNormals[face];
            float length = n.Length();
            return length > 1e-12f ? n / length : Vector3.UnitY;
        }
    }
}

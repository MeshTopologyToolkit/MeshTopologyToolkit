using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>An undirected edge between two vertices; the smaller index is always <see cref="A"/>.</summary>
public readonly record struct EdgeKey
{
    public EdgeKey(int a, int b)
    {
        A = Math.Min(a, b);
        B = Math.Max(a, b);
    }

    public int A { get; }

    public int B { get; }
}

/// <summary>Adjacency of a <see cref="PolyMesh"/>: edges, the faces around edges and vertices, boundaries and elements. Built once per mesh.</summary>
public sealed class PolyTopology
{
    private readonly Dictionary<EdgeKey, List<int>> _edgeFaces = new();
    private readonly List<int>[] _vertexFaces;
    private readonly Vector3[] _faceNormals;
    private readonly int[] _faceElement;

    internal PolyTopology(PolyMesh mesh)
    {
        _vertexFaces = new List<int>[mesh.Positions.Count];
        _faceNormals = new Vector3[mesh.Faces.Count];
        var edges = new List<EdgeKey>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            int n = face.Count;
            var normal = Vector3.Zero;
            for (int i = 0; i < n; ++i)
            {
                int a = face.Vertices[i], b = face.Vertices[(i + 1) % n];
                if (a < 0 || b < 0 || a >= _vertexFaces.Length || b >= _vertexFaces.Length)
                    continue;
                (_vertexFaces[a] ??= new List<int>()).Add(f);
                var key = new EdgeKey(a, b);
                if (!_edgeFaces.TryGetValue(key, out var faces))
                {
                    _edgeFaces[key] = faces = new List<int>(2);
                    edges.Add(key);
                }
                faces.Add(f);

                var pa = mesh.Positions[a];
                var pb = mesh.Positions[b];
                normal.X += (pa.Y - pb.Y) * (pa.Z + pb.Z);
                normal.Y += (pa.Z - pb.Z) * (pa.X + pb.X);
                normal.Z += (pa.X - pb.X) * (pa.Y + pb.Y);
            }
            _faceNormals[f] = normal;
        }
        Edges = edges;
        BoundaryEdges = edges.Where(e => _edgeFaces[e].Count == 1).ToList();

        // Elements: faces connected through shared vertices.
        _faceElement = new int[mesh.Faces.Count];
        Array.Fill(_faceElement, -1);
        int element = 0;
        var stack = new Stack<int>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            if (_faceElement[f] >= 0)
                continue;
            _faceElement[f] = element;
            stack.Push(f);
            while (stack.Count > 0)
            {
                var current = stack.Pop();
                foreach (var v in mesh.Faces[current].Vertices)
                {
                    if (v < 0 || v >= _vertexFaces.Length)
                        continue;
                    foreach (var other in _vertexFaces[v])
                    {
                        if (_faceElement[other] < 0)
                        {
                            _faceElement[other] = element;
                            stack.Push(other);
                        }
                    }
                }
            }
            ++element;
        }
        ElementCount = element;

        UsedVertexCount = _vertexFaces.Count(l => l != null);
    }

    public IReadOnlyList<EdgeKey> Edges { get; }

    /// <summary>Edges that only one face uses (the border of an open surface).</summary>
    public IReadOnlyList<EdgeKey> BoundaryEdges { get; }

    public bool IsClosed => Edges.Count > 0 && BoundaryEdges.Count == 0;

    public int ElementCount { get; }

    /// <summary>The number of vertices that at least one face uses.</summary>
    public int UsedVertexCount { get; }

    public int FaceCount => _faceNormals.Length;

    /// <summary>V - E + F: 2 for a closed sphere-like surface, 0 for a torus.</summary>
    public int EulerCharacteristic => UsedVertexCount - Edges.Count + FaceCount;

    public IReadOnlyList<int> FacesOfEdge(EdgeKey edge) => _edgeFaces.TryGetValue(edge, out var faces) ? faces : Array.Empty<int>();

    public IReadOnlyList<int> FacesOfVertex(int vertex) => _vertexFaces[vertex] ?? (IReadOnlyList<int>)Array.Empty<int>();

    public int ElementOfFace(int face) => _faceElement[face];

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

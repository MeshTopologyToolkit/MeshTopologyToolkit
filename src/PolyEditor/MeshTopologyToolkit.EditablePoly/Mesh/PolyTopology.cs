using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Adjacency of a <see cref="PolyMesh"/>: edges, the faces around edges and vertices, boundaries and elements. Built once per mesh.</summary>
public sealed class PolyTopology
{
    private readonly int[] _faceElement;

    internal PolyTopology(PolyMesh mesh)
    {
        Adjacency = new FaceAdjacency(mesh.Positions, mesh.Faces.Select(f => f.Vertices).ToArray());
        BoundaryEdges = Edges.Where(e => FacesOfEdge(e).Count == 1).ToList();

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
                    if (v < 0 || v >= Adjacency.VertexCount)
                        continue;
                    foreach (var other in FacesOfVertex(v))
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

        UsedVertexCount = Enumerable.Range(0, Adjacency.VertexCount).Count(v => FacesOfVertex(v).Count > 0);
    }

    /// <summary>The part of the adjacency that is shared with the core toolkit.</summary>
    internal FaceAdjacency Adjacency { get; }

    public IReadOnlyList<EdgeKey> Edges => Adjacency.Edges;

    /// <summary>Edges that only one face uses (the border of an open surface).</summary>
    public IReadOnlyList<EdgeKey> BoundaryEdges { get; }

    public bool IsClosed => Edges.Count > 0 && BoundaryEdges.Count == 0;

    public int ElementCount { get; }

    /// <summary>The number of vertices that at least one face uses.</summary>
    public int UsedVertexCount { get; }

    public int FaceCount => Adjacency.FaceCount;

    /// <summary>V - E + F: 2 for a closed sphere-like surface, 0 for a torus.</summary>
    public int EulerCharacteristic => UsedVertexCount - Edges.Count + FaceCount;

    public IReadOnlyList<int> FacesOfEdge(EdgeKey edge) => Adjacency.FacesOfEdge(edge);

    public IReadOnlyList<int> FacesOfVertex(int vertex) => Adjacency.FacesOfVertex(vertex);

    public int ElementOfFace(int face) => _faceElement[face];

    /// <summary>The Newell vector of a face: its direction is the face normal and its length is twice the area.</summary>
    public Vector3 FaceNormalVector(int face) => Adjacency.FaceNormalVector(face);

    public float FaceArea(int face) => Adjacency.FaceArea(face);

    /// <summary>The unit normal of a face, or +Y for a degenerate one.</summary>
    public Vector3 FaceNormal(int face) => Adjacency.FaceNormal(face);
}

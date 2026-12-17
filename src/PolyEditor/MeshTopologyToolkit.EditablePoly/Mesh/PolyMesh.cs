using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// A polygon mesh with n-gons: vertex positions and faces. Immutable, so that undo snapshots and the viewport can share it;
/// build changed copies with <see cref="ToBuilder"/>.
/// </summary>
public sealed class PolyMesh : IEquatable<PolyMesh>
{
    public static readonly PolyMesh Empty = new(Array.Empty<Vector3>(), Array.Empty<PolyFace>());

    private readonly Vector3[] _positions;
    private readonly PolyFace[] _faces;
    private PolyTopology? _topology;

    public PolyMesh(IReadOnlyList<Vector3> positions, IReadOnlyList<PolyFace> faces)
    {
        _positions = positions.ToArray();
        _faces = faces.ToArray();
    }

    public IReadOnlyList<Vector3> Positions => _positions;

    public IReadOnlyList<PolyFace> Faces => _faces;

    /// <summary>Adjacency information, built on first use.</summary>
    public PolyTopology Topology => _topology ??= new PolyTopology(this);

    /// <summary>Bounds of the vertices that faces use.</summary>
    public BoundingBox3 Bounds
    {
        get
        {
            var used = new bool[_positions.Length];
            foreach (var face in _faces)
                foreach (var v in face.Vertices)
                    if (v >= 0 && v < used.Length)
                        used[v] = true;
            var box = BoundingBox3.Empty;
            for (int i = 0; i < _positions.Length; ++i)
                if (used[i])
                    box = box.Merge(_positions[i]);
            return box;
        }
    }

    public PolyMeshBuilder ToBuilder() => new(this);

    private int _hasHidden = -1;

    /// <summary>Whether any polygon is hidden.</summary>
    public bool HasHidden
    {
        get
        {
            if (_hasHidden < 0)
                _hasHidden = _faces.Any(f => f.Hidden) ? 1 : 0;
            return _hasHidden == 1;
        }
    }

    /// <summary>An edge is visible when some polygon of it is not hidden.</summary>
    public bool IsEdgeVisible(EdgeKey edge) => !HasHidden || Topology.FacesOfEdge(edge).Any(f => !_faces[f].Hidden);

    /// <summary>A vertex is visible when some polygon around it is not hidden.</summary>
    public bool IsVertexVisible(int vertex) => !HasHidden || Topology.FacesOfVertex(vertex).Any(f => !_faces[f].Hidden);

    /// <summary>Finds everything that makes the mesh invalid; empty when it is fine.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        for (int i = 0; i < _positions.Length; ++i)
        {
            var p = _positions[i];
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z))
                problems.Add($"Vertex {i} is not finite.");
        }

        bool indicesValid = true;
        for (int f = 0; f < _faces.Length; ++f)
        {
            var face = _faces[f];
            if (face.Count < 3)
                problems.Add($"Face {f} has {face.Count} corners.");
            if (face.Uv.Count != face.Count)
                problems.Add($"Face {f} has {face.Uv.Count} UVs for {face.Count} corners.");
            if (face.MaterialId < 1)
                problems.Add($"Face {f} has material ID {face.MaterialId}.");
            foreach (var uv in face.Uv)
                if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y))
                    problems.Add($"Face {f} has a UV that is not finite.");
            if (face.Vertices.Any(v => v < 0 || v >= _positions.Length))
            {
                problems.Add($"Face {f} refers to a vertex that does not exist.");
                indicesValid = false;
            }
            else if (face.Vertices.Distinct().Count() != face.Count)
            {
                problems.Add($"Face {f} uses a vertex twice.");
            }
        }

        if (!indicesValid)
            return problems;

        var directed = new Dictionary<(int, int), int>();
        foreach (var face in _faces)
        {
            for (int i = 0; i < face.Count; ++i)
            {
                var key = (face.Vertices[i], face.Vertices[(i + 1) % face.Count]);
                directed[key] = directed.GetValueOrDefault(key) + 1;
            }
        }
        var topology = Topology;
        foreach (var edge in topology.Edges)
        {
            int faces = topology.FacesOfEdge(edge).Count;
            if (faces > 2)
                problems.Add($"Edge {edge.A}-{edge.B} is shared by {faces} faces.");
            else if (directed.GetValueOrDefault((edge.A, edge.B)) > 1 || directed.GetValueOrDefault((edge.B, edge.A)) > 1)
                problems.Add($"Edge {edge.A}-{edge.B} has faces that wind in opposite directions.");
        }
        return problems;
    }

    public bool Equals(PolyMesh? other)
    {
        if (other == null || _positions.Length != other._positions.Length || _faces.Length != other._faces.Length)
            return false;
        if (!_positions.AsSpan().SequenceEqual(other._positions))
            return false;
        for (int i = 0; i < _faces.Length; ++i)
            if (!_faces[i].StructurallyEquals(other._faces[i]))
                return false;
        return true;
    }

    public override bool Equals(object? obj) => Equals(obj as PolyMesh);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(_positions.Length);
        hash.Add(_faces.Length);
        foreach (var p in _positions)
            hash.Add(p);
        foreach (var f in _faces)
            foreach (var v in f.Vertices)
                hash.Add(v);
        return hash.ToHashCode();
    }
}

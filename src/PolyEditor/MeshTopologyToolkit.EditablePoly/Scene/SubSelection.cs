namespace MeshTopologyToolkit.EditablePoly;

/// <summary>The sub-object level of an Editable Poly, like the numbered levels of 3ds Max.</summary>
public enum SubLevel { Object, Vertex, Edge, Border, Polygon, Element }

/// <summary>Which of the sets of a <see cref="SubSelection"/> a level works on.</summary>
public enum SubKind { Vertices, Edges, Faces }

public static class SubLevelExtensions
{
    /// <summary>Vertex uses vertices, Edge and Border share edges, Polygon and Element share faces. Object has none.</summary>
    public static SubKind? KindOf(this SubLevel level) => level switch
    {
        SubLevel.Vertex => SubKind.Vertices,
        SubLevel.Edge or SubLevel.Border => SubKind.Edges,
        SubLevel.Polygon or SubLevel.Element => SubKind.Faces,
        _ => null,
    };
}

/// <summary>The selected vertices, edges and polygons of one mesh. Immutable, with value equality. One set per kind, kept while levels change.</summary>
public sealed class SubSelection : IEquatable<SubSelection>
{
    public static readonly SubSelection Empty = new(Array.Empty<int>(), Array.Empty<EdgeKey>(), Array.Empty<int>());

    public SubSelection(IEnumerable<int> vertices, IEnumerable<EdgeKey> edges, IEnumerable<int> faces)
    {
        Vertices = vertices.ToHashSet();
        Edges = edges.ToHashSet();
        Faces = faces.ToHashSet();
    }

    public IReadOnlySet<int> Vertices { get; }

    public IReadOnlySet<EdgeKey> Edges { get; }

    public IReadOnlySet<int> Faces { get; }

    public SubSelection WithVertices(IEnumerable<int> vertices) => new(vertices, Edges, Faces);

    public SubSelection WithEdges(IEnumerable<EdgeKey> edges) => new(Vertices, edges, Faces);

    public SubSelection WithFaces(IEnumerable<int> faces) => new(Vertices, Edges, faces);

    /// <summary>The number of selected items at a level.</summary>
    public int Count(SubLevel level) => level.KindOf() switch
    {
        SubKind.Vertices => Vertices.Count,
        SubKind.Edges => Edges.Count,
        SubKind.Faces => Faces.Count,
        _ => 0,
    };

    /// <summary>Drops what does not exist in the mesh (after the mesh changed or an undo).</summary>
    public SubSelection Clamp(PolyMesh mesh)
    {
        var topology = mesh.Topology;
        var vertices = Vertices.Where(v => v >= 0 && v < mesh.Positions.Count && topology.FacesOfVertex(v).Count > 0);
        var edges = Edges.Where(e => topology.FacesOfEdge(e).Count > 0);
        var faces = Faces.Where(f => f >= 0 && f < mesh.Faces.Count && !mesh.Faces[f].Hidden);
        var clamped = new SubSelection(vertices, edges, faces);
        return clamped.Equals(this) ? this : clamped;
    }

    public bool Equals(SubSelection? other) =>
        other != null && Vertices.SetEquals(other.Vertices) && Edges.SetEquals(other.Edges) && Faces.SetEquals(other.Faces);

    public override bool Equals(object? obj) => Equals(obj as SubSelection);

    public override int GetHashCode() => HashCode.Combine(Vertices.Count, Edges.Count, Faces.Count);
}

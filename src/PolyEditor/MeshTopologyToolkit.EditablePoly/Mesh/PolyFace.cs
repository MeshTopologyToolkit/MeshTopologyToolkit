using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>
/// One polygon of a <see cref="PolyMesh"/>: its corners (counter-clockwise seen from outside), a UV per corner, a material ID (1 based, like
/// 3ds Max) and smoothing groups (a bit set; faces that share a bit are smoothed together, 0 is flat). Immutable.
/// </summary>
public sealed class PolyFace
{
    private readonly int[] _vertices;
    private readonly Vector2[] _uv;

    public PolyFace(IReadOnlyList<int> vertices, IReadOnlyList<Vector2>? uv = null, int materialId = 1, uint smoothingGroups = 0, bool hidden = false, TrimAssignment? trim = null)
    {
        Hidden = hidden;
        Trim = trim;
        _vertices = vertices.ToArray();
        if (uv == null)
            _uv = new Vector2[_vertices.Length];
        else if (uv.Count != _vertices.Length)
            throw new ArgumentException("A face needs one UV per corner.", nameof(uv));
        else
            _uv = uv.ToArray();
        MaterialId = materialId;
        SmoothingGroups = smoothingGroups;
    }

    /// <summary>Indices into <see cref="PolyMesh.Positions"/>. Do not modify.</summary>
    public IReadOnlyList<int> Vertices => _vertices;

    /// <summary>One texture coordinate per corner. Do not modify.</summary>
    public IReadOnlyList<Vector2> Uv => _uv;

    public int MaterialId { get; }

    public uint SmoothingGroups { get; }

    /// <summary>A hidden polygon is not shown or picked while editing; it still exists, is saved and exported.</summary>
    public bool Hidden { get; }

    /// <summary>The Ultimate Trim assignment of the polygon, or null when it is not trim mapped.</summary>
    public TrimAssignment? Trim { get; }

    public PolyFace WithTrim(TrimAssignment? trim) => new(_vertices, _uv, MaterialId, SmoothingGroups, Hidden, trim);

    public PolyFace WithHidden(bool hidden) => new(_vertices, _uv, MaterialId, SmoothingGroups, hidden, Trim);

    public int Count => _vertices.Length;

    public PolyFace WithMaterial(int materialId) => new(_vertices, _uv, materialId, SmoothingGroups, Hidden, Trim);

    public PolyFace WithSmoothingGroups(uint smoothingGroups) => new(_vertices, _uv, MaterialId, smoothingGroups, Hidden, Trim);

    public PolyFace WithUv(IReadOnlyList<Vector2> uv) => new(_vertices, uv, MaterialId, SmoothingGroups, Hidden, Trim);

    /// <summary>The same polygon seen from the other side: the corner order and the UVs are reversed.</summary>
    public PolyFace Flipped() => new(_vertices.Reverse().ToArray(), _uv.Reverse().ToArray(), MaterialId, SmoothingGroups, Hidden, Trim);

    /// <summary>A face with other corners; keeps the material and smoothing groups. UVs are zero unless given.</summary>
    public PolyFace WithVertices(IReadOnlyList<int> vertices, IReadOnlyList<Vector2>? uv = null) => new(vertices, uv, MaterialId, SmoothingGroups, Hidden, Trim);

    public bool StructurallyEquals(PolyFace other) =>
        MaterialId == other.MaterialId && Hidden == other.Hidden && Trim == other.Trim && SmoothingGroups == other.SmoothingGroups && _vertices.AsSpan().SequenceEqual(other._vertices) && _uv.AsSpan().SequenceEqual(other._uv);
}

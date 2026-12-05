using System.Numerics;
using MeshTopologyToolkit.Operators;

namespace MeshTopologyToolkit.Csg;

/// <summary>
/// A solid made of convex polygons. Two solids can be combined with <see cref="Union"/>, <see cref="Subtract"/> and <see cref="Intersect"/>.
/// Operations never modify their operands. The options of the left operand are used for the result.
/// </summary>
public sealed class CsgSolid
{
    private readonly CsgAttributePool _pool;
    private readonly List<CsgPolygon> _polygons;
    private readonly CsgOptions _options;
    private readonly double _extent;

    private CsgSolid(CsgAttributePool pool, List<CsgPolygon> polygons, CsgOptions options, double extent, int skippedTriangles)
    {
        _pool = pool;
        _polygons = polygons;
        _options = options;
        _extent = extent;
        SkippedTriangleCount = skippedTriangles;
    }

    /// <summary>
    /// Number of source triangles that were ignored by <see cref="FromMesh"/> because they are degenerate.
    /// Ignored triangles leave holes, so a non-zero value on a mesh that should be closed means the result may be wrong.
    /// </summary>
    public int SkippedTriangleCount { get; }

    internal CsgAttributePool Pool => _pool;

    internal List<CsgPolygon> Polygons => _polygons;

    internal CsgOptions Options => _options;

    /// <summary>Largest dimension of the source mesh. Epsilons are relative to it.</summary>
    internal double Extent => _extent;

    /// <summary>Distance below which a point lies on a plane.</summary>
    internal double AbsoluteEpsilon => _options.Epsilon * _extent;

    internal static CsgSolid FromPolygons(CsgAttributePool pool, List<CsgPolygon> polygons, CsgOptions options, double extent)
        => new CsgSolid(pool, polygons, options, extent, 0);

    /// <summary>Number of polygons in the solid.</summary>
    public int PolygonCount => _polygons.Count;

    /// <summary>
    /// Builds a solid from the triangles of a mesh (LOD 0, triangle draw calls). The mesh should be closed and wound counter-clockwise when seen from outside.
    /// </summary>
    /// <param name="mesh">Source mesh.</param>
    /// <param name="options">Operation options.</param>
    /// <param name="materialIndexOffset">Value added to the material index of every triangle.</param>
    public static CsgSolid FromMesh(IMesh mesh, CsgOptions? options = null, int materialIndexOffset = 0)
    {
        options ??= new CsgOptions();
        var unified = mesh.AsUnified();
        if (!unified.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions))
            throw new ArgumentException("Mesh has no position attribute.", nameof(mesh));

        var pool = new CsgAttributePool(positions.Count);
        foreach (var key in unified.GetAttributeKeys())
        {
            if (key.Equals(MeshAttributeKey.Position) || key.Name == MeshAttributeNames.Joints || key.Name == MeshAttributeNames.Weights)
                continue; // Skinning data can't be interpolated meaningfully.
            if (!unified.TryGetAttribute(key, out var attribute) || attribute.Count != positions.Count)
                continue;
            var entry = CsgPoolEntry.Create(key, attribute);
            if (entry != null)
                pool.Add(entry);
        }

        var bounds = new BoundingBox3(positions);
        var size = bounds.Size();
        var extent = Math.Max(Math.Max(size.X, size.Y), Math.Max(size.Z, 1e-9f));
        var minCross = 1e-10 * extent * extent;
        int skipped = 0;

        var polygons = new List<CsgPolygon>();
        var drawCalls = unified.DrawCalls.Count > 0
            ? unified.DrawCalls.ToList()
            : new List<MeshDrawCall> { new MeshDrawCall(MeshTopology.TriangleList, 0, unified.Indices.Count) };
        foreach (var drawCall in drawCalls)
        {
            if (drawCall.LodLevel != 0)
                continue;
            if (drawCall.Type != MeshTopology.TriangleList && drawCall.Type != MeshTopology.TriangleStrip && drawCall.Type != MeshTopology.TriangleFan)
                continue;
            foreach (var face in drawCall.GetFaces(unified.Indices))
            {
                var a = new Vector3d(positions[face.A]);
                var b = new Vector3d(positions[face.B]);
                var c = new Vector3d(positions[face.C]);
                var plane = CsgPlane.FromPoints(a, b, c, minCross);
                if (plane == null)
                {
                    ++skipped;
                    continue;
                }
                polygons.Add(new CsgPolygon(
                    new List<CsgVertex> { new CsgVertex(a, face.A), new CsgVertex(b, face.B), new CsgVertex(c, face.C) },
                    plane, drawCall.MaterialIndex + materialIndexOffset, false));
            }
        }
        return new CsgSolid(pool, polygons, options, extent, skipped);
    }

    /// <summary>Returns a solid with solid and empty space switched.</summary>
    public CsgSolid Inverse()
    {
        var polygons = _polygons.Select(p => p.Clone()).ToList();
        foreach (var p in polygons)
            p.Flip();
        return new CsgSolid(_pool, polygons, _options, _extent, SkippedTriangleCount);
    }

    /// <summary>Returns a solid representing the space that is in this solid or in <paramref name="other"/>.</summary>
    public CsgSolid Union(CsgSolid other)
    {
        Prepare(other, out var pool, out var a, out var b);
        a.ClipTo(b);
        b.ClipTo(a);
        b.Invert();
        b.ClipTo(a);
        b.Invert();
        a.Build(b.AllPolygons());
        return new CsgSolid(pool, a.AllPolygons(), _options, Math.Max(_extent, other._extent), SkippedTriangleCount + other.SkippedTriangleCount);
    }

    /// <summary>Returns a solid representing the space that is in this solid but not in <paramref name="other"/>.</summary>
    public CsgSolid Subtract(CsgSolid other)
    {
        Prepare(other, out var pool, out var a, out var b);
        a.Invert();
        a.ClipTo(b);
        b.ClipTo(a);
        b.Invert();
        b.ClipTo(a);
        b.Invert();
        a.Build(b.AllPolygons());
        a.Invert();
        return new CsgSolid(pool, a.AllPolygons(), _options, Math.Max(_extent, other._extent), SkippedTriangleCount + other.SkippedTriangleCount);
    }

    /// <summary>Returns a solid representing the space that is in both this solid and <paramref name="other"/>.</summary>
    public CsgSolid Intersect(CsgSolid other)
    {
        Prepare(other, out var pool, out var a, out var b);
        a.Invert();
        b.ClipTo(a);
        b.Invert();
        a.ClipTo(b);
        b.ClipTo(a);
        a.Build(b.AllPolygons());
        a.Invert();
        return new CsgSolid(pool, a.AllPolygons(), _options, Math.Max(_extent, other._extent), SkippedTriangleCount + other.SkippedTriangleCount);
    }

    private void Prepare(CsgSolid other, out CsgAttributePool pool, out CsgNode a, out CsgNode b)
    {
        pool = _pool.Merge(other._pool, out var offset);
        var eps = _options.Epsilon * Math.Max(_extent, other._extent);
        a = new CsgNode(pool, eps, _polygons.Select(p => p.Clone()).ToList());
        b = new CsgNode(pool, eps, other._polygons.Select(p =>
        {
            var c = p.Clone();
            for (int i = 0; i < c.Vertices.Count; ++i)
                c.Vertices[i] = new CsgVertex(c.Vertices[i].Position, c.Vertices[i].Index + offset);
            return c;
        }).ToList());
    }

    private bool IsSameVertex(int a, int b)
    {
        if (a == b)
            return true;
        foreach (var entry in _pool.Entries)
        {
            if (entry.MaxDifference(a, b) > 1e-5f)
                return false;
        }
        return true;
    }

    /// <summary>
    /// Converts the solid to a triangle mesh. Polygons are grouped into one draw call per material.
    /// </summary>
    public IMesh ToMesh()
    {
        var positions = new ListMeshVertexAttribute<Vector3>();
        var sourceIndices = new List<int>();
        var flipped = new List<bool>();
        // Vertices created by splitting the same edge from both sides are equal up to rounding, so they are welded by position and attribute values.
        var lookup = new Dictionary<(float, float, float, bool), List<int>>();
        var mesh = new UnifiedIndexedMesh((string?)null);

        foreach (var group in _polygons.GroupBy(p => p.MaterialIndex).OrderBy(g => g.Key))
        {
            int start = mesh.Indices.Count;
            foreach (var polygon in group)
            {
                var ids = new int[polygon.Vertices.Count];
                for (int i = 0; i < ids.Length; ++i)
                {
                    var v = polygon.Vertices[i];
                    var position = v.Position.ToVector3();
                    var key = (position.X, position.Y, position.Z, polygon.Flipped);
                    if (!lookup.TryGetValue(key, out var candidates))
                    {
                        candidates = new List<int>(1);
                        lookup.Add(key, candidates);
                    }
                    int id = -1;
                    foreach (var candidate in candidates)
                    {
                        if (IsSameVertex(sourceIndices[candidate], v.Index))
                        {
                            id = candidate;
                            break;
                        }
                    }
                    if (id < 0)
                    {
                        id = positions.Count;
                        candidates.Add(id);
                        positions.Add(position);
                        sourceIndices.Add(v.Index);
                        flipped.Add(polygon.Flipped);
                    }
                    ids[i] = id;
                }
                for (int i = 1; i + 1 < ids.Length; ++i)
                {
                    mesh.Indices.Add(ids[0]);
                    mesh.Indices.Add(ids[i]);
                    mesh.Indices.Add(ids[i + 1]);
                }
            }
            int count = mesh.Indices.Count - start;
            if (count > 0)
                mesh.DrawCalls.Add(new MeshDrawCall(group.Key, MeshTopology.TriangleList, start, count));
        }

        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        foreach (var entry in _pool.Entries)
            mesh.AddAttribute(entry.Key, entry.Build(sourceIndices, flipped));

        if (_options.MergeCoplanarTriangles && mesh.Indices.Count > 0)
            return new MergeCoplanarTrianglesOperator().Transform(mesh);
        return mesh;
    }
}

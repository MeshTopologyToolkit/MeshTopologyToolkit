using System.Numerics;

namespace MeshTopologyToolkit.Csg;

/// <summary>
/// One vertex attribute of the pool. Every polygon vertex stores an index that is valid in all entries of the pool.
/// </summary>
internal abstract class CsgPoolEntry
{
    protected CsgPoolEntry(MeshAttributeKey key)
    {
        Key = key;
    }

    public MeshAttributeKey Key { get; }

    public abstract IMeshVertexAttribute Values { get; }

    public abstract int Lerp(int from, int to, float amount);

    public abstract CsgPoolEntry Clone();

    /// <summary>Appends all values of <paramref name="other"/>. Returns false if the values can't be converted.</summary>
    public abstract bool Append(IMeshVertexAttribute other);

    /// <summary>Builds the attribute of the output mesh. Normals of inverted polygons are negated and tangents change handedness.</summary>
    public abstract IMeshVertexAttribute Build(IReadOnlyList<int> indices, IReadOnlyList<bool> flipped);

    /// <summary>Largest absolute difference between components of two values.</summary>
    public abstract float MaxDifference(int a, int b);

    /// <summary>
    /// Appends a value given as four components. A scalar takes X, a <see cref="Vector2"/> takes X and Y, and so on.
    /// </summary>
    public abstract void AddValue(Vector4 value);

    public static CsgPoolEntry? Create(MeshAttributeKey key, IMeshVertexAttribute attribute)
    {
        var type = attribute.GetElementType();
        if (type == typeof(float)) return CreateTyped<float>(key, attribute);
        if (type == typeof(Vector2)) return CreateTyped<Vector2>(key, attribute);
        if (type == typeof(Vector3)) return CreateTyped<Vector3>(key, attribute);
        if (type == typeof(Vector4)) return CreateTyped<Vector4>(key, attribute);
        return null;
    }

    private static CsgPoolEntry? CreateTyped<T>(MeshAttributeKey key, IMeshVertexAttribute attribute) where T : notnull
    {
        if (!attribute.TryCast<T>(MeshVertexAttributeConverterProvider.Default, out var typed))
            return null;
        return new CsgPoolEntry<T>(key, new ListMeshVertexAttribute<T>(typed));
    }
}

internal sealed class CsgPoolEntry<T> : CsgPoolEntry where T : notnull
{
    private readonly ListMeshVertexAttribute<T> _values;
    private readonly Func<T, bool, T>? _finalize;

    public CsgPoolEntry(MeshAttributeKey key, ListMeshVertexAttribute<T> values) : base(key)
    {
        _values = values;
        _finalize = MakeFinalizer(key);
    }

    public override IMeshVertexAttribute Values => _values;

    public override int Lerp(int from, int to, float amount) => _values.Lerp(from, to, amount);

    public override CsgPoolEntry Clone() => new CsgPoolEntry<T>(Key, new ListMeshVertexAttribute<T>(_values));

    public override bool Append(IMeshVertexAttribute other)
    {
        if (!other.TryCast<T>(MeshVertexAttributeConverterProvider.Default, out var typed))
            return false;
        _values.AddRange(typed);
        return true;
    }

    public override IMeshVertexAttribute Build(IReadOnlyList<int> indices, IReadOnlyList<bool> flipped)
    {
        var result = new ListMeshVertexAttribute<T>(indices.Count);
        for (int i = 0; i < indices.Count; ++i)
        {
            var v = _values[indices[i]];
            result.Add(_finalize != null ? _finalize(v, flipped[i]) : v);
        }
        return result;
    }

    public override void AddValue(Vector4 value)
    {
        object boxed;
        if (typeof(T) == typeof(float)) boxed = value.X;
        else if (typeof(T) == typeof(Vector2)) boxed = new Vector2(value.X, value.Y);
        else if (typeof(T) == typeof(Vector3)) boxed = new Vector3(value.X, value.Y, value.Z);
        else if (typeof(T) == typeof(Vector4)) boxed = value;
        else boxed = default(T)!;
        _values.Add((T)boxed);
    }

    public override float MaxDifference(int a, int b)
    {
        var x = _values[a];
        var y = _values[b];
        switch (x)
        {
            case float f: return Math.Abs(f - (float)(object)y);
            case Vector2 v: { var d = v - (Vector2)(object)y; return Math.Max(Math.Abs(d.X), Math.Abs(d.Y)); }
            case Vector3 v: { var d = v - (Vector3)(object)y; return Math.Max(Math.Max(Math.Abs(d.X), Math.Abs(d.Y)), Math.Abs(d.Z)); }
            case Vector4 v:
                {
                    var d = v - (Vector4)(object)y;
                    return Math.Max(Math.Max(Math.Abs(d.X), Math.Abs(d.Y)), Math.Max(Math.Abs(d.Z), Math.Abs(d.W)));
                }
            default: return x.Equals(y) ? 0 : float.MaxValue;
        }
    }

    private static Func<T, bool, T>? MakeFinalizer(MeshAttributeKey key)
    {
        bool isNormal = key.Name == MeshAttributeNames.Normal;
        bool isTangent = key.Name == MeshAttributeNames.Tangent;

        // Inverting a polygon negates its normal. The tangent keeps pointing along the U axis of the texture,
        // so only its handedness (W) changes to keep the bitangent unchanged.
        if (isNormal && typeof(T) == typeof(Vector3))
        {
            Func<Vector3, bool, Vector3> f = (v, flip) =>
            {
                if (flip) v = -v;
                var len = v.Length();
                return len > 1e-12f ? v / len : v;
            };
            return (Func<T, bool, T>)(object)f;
        }
        if (isTangent && typeof(T) == typeof(Vector4))
        {
            Func<Vector4, bool, Vector4> f = (v, flip) =>
            {
                var xyz = new Vector3(v.X, v.Y, v.Z);
                var len = xyz.Length();
                if (len > 1e-12f) xyz /= len;
                return new Vector4(xyz, flip ? -v.W : v.W);
            };
            return (Func<T, bool, T>)(object)f;
        }
        if (isTangent && typeof(T) == typeof(Vector3))
        {
            Func<Vector3, bool, Vector3> f = (v, flip) =>
            {
                var len = v.Length();
                return len > 1e-12f ? v / len : v;
            };
            return (Func<T, bool, T>)(object)f;
        }
        return null;
    }
}

/// <summary>
/// Vertex attributes of CSG polygons. Splitting an edge appends interpolated values to every attribute of the pool,
/// so all attributes stay aligned and a single index addresses a vertex in each of them.
/// </summary>
internal sealed class CsgAttributePool
{
    private readonly List<CsgPoolEntry> _entries = new List<CsgPoolEntry>();

    public CsgAttributePool(int count)
    {
        Count = count;
    }

    /// <summary>Number of vertices.</summary>
    public int Count { get; private set; }

    public IReadOnlyList<CsgPoolEntry> Entries => _entries;

    public void Add(CsgPoolEntry entry) => _entries.Add(entry);

    /// <summary>Removes the attributes the predicate rejects.</summary>
    public void Retain(Func<MeshAttributeKey, bool> keep) => _entries.RemoveAll(e => !keep(e.Key));

    /// <summary>
    /// Appends a vertex whose attribute values are given by the caller and returns its index.
    /// </summary>
    public int AddVertex(Func<MeshAttributeKey, Vector4> values)
    {
        foreach (var entry in _entries)
            entry.AddValue(values(entry.Key));
        return Count++;
    }

    public int Lerp(int from, int to, float amount)
    {
        foreach (var entry in _entries)
            entry.Lerp(from, to, amount);
        return Count++;
    }

    /// <summary>
    /// Creates a pool holding the attributes that exist in both pools, A's vertices first and B's vertices after them.
    /// Neither source pool is modified.
    /// </summary>
    public CsgAttributePool Merge(CsgAttributePool other, out int otherOffset)
    {
        var result = new CsgAttributePool(Count + other.Count);
        otherOffset = Count;
        foreach (var entry in _entries)
        {
            var match = other._entries.FirstOrDefault(e => e.Key.Equals(entry.Key));
            if (match == null)
                continue;
            var clone = entry.Clone();
            if (clone.Append(match.Values))
                result.Add(clone);
        }
        return result;
    }
}

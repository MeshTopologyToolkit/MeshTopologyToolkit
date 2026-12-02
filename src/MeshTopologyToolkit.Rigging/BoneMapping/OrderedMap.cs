using System.Collections;

namespace MeshTopologyToolkit.Rigging.BoneMapping;

/// <summary>
/// Insertion-ordered dictionary with JS <c>Map</c> semantics: re-setting an existing key keeps its original position.
/// The bone mappers rely on iteration order (first match wins), so a plain <see cref="Dictionary{TKey,TValue}"/> is not used.
/// Enumerates as <see cref="KeyValuePair{TKey,TValue}"/>, so it can be passed wherever a mapping sequence is expected.
/// </summary>
public sealed class OrderedMap<TKey, TValue> : IEnumerable<KeyValuePair<TKey, TValue>> where TKey : notnull
{
    private readonly List<TKey> _keys = new List<TKey>();
    private readonly Dictionary<TKey, TValue> _values = new Dictionary<TKey, TValue>();

    public OrderedMap() { }

    public OrderedMap(IEnumerable<KeyValuePair<TKey, TValue>> source)
    {
        foreach (var kv in source)
            this[kv.Key] = kv.Value;
    }

    public int Count => _keys.Count;

    public IReadOnlyList<TKey> Keys => _keys;

    public IEnumerable<TValue> Values
    {
        get { foreach (var k in _keys) yield return _values[k]; }
    }

    public bool ContainsKey(TKey key) => _values.ContainsKey(key);

    public bool TryGetValue(TKey key, out TValue value) => _values.TryGetValue(key, out value!);

    public TValue this[TKey key]
    {
        get => _values[key];
        set
        {
            if (!_values.ContainsKey(key))
                _keys.Add(key);
            _values[key] = value;
        }
    }

    public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator()
    {
        foreach (var k in _keys)
            yield return new KeyValuePair<TKey, TValue>(k, _values[k]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

internal static class ListExtensions
{
    /// <summary>Stable sort (List.Sort is unstable, JS Array.sort is stable and the ports depend on it).</summary>
    public static void StableSort<T>(this List<T> list, Comparison<T> comparison)
    {
        var indexed = list.Select((v, i) => (v, i)).ToList();
        indexed.Sort((a, b) =>
        {
            int c = comparison(a.v, b.v);
            return c != 0 ? c : a.i.CompareTo(b.i);
        });
        for (int i = 0; i < indexed.Count; i++)
            list[i] = indexed[i].v;
    }
}

using System.Collections;

namespace MeshTopologyToolkit.Rigging.Skinning;

/// <summary>Insertion-ordered set (the solvers depend on JS Set iteration order, which HashSet does not guarantee).</summary>
internal sealed class OrderedSet<T> : IEnumerable<T> where T : notnull
{
    private readonly List<T> _items = new List<T>();
    private readonly HashSet<T> _lookup = new HashSet<T>();

    public int Count => _items.Count;

    public bool Add(T item)
    {
        if (!_lookup.Add(item))
            return false;
        _items.Add(item);
        return true;
    }

    public bool Contains(T item) => _lookup.Contains(item);

    public List<T>.Enumerator GetEnumerator() => _items.GetEnumerator();
    IEnumerator<T> IEnumerable<T>.GetEnumerator() => _items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();
}

namespace MeshTopologyToolkit.EditablePoly;

public enum SelectMode
{
    /// <summary>The picked objects become the selection.</summary>
    Replace,
    /// <summary>The picked objects are added.</summary>
    Add,
    /// <summary>The picked objects are added when absent and removed when present (Ctrl+click).</summary>
    Toggle,
    /// <summary>The picked objects are removed (Alt+click).</summary>
    Remove,
}

public static class SelectionOps
{
    public static IReadOnlyList<int> Combine(IEnumerable<int> current, IEnumerable<int> picked, SelectMode mode)
    {
        var set = current.ToList();
        var pick = picked.Distinct().ToList();
        switch (mode)
        {
            case SelectMode.Replace:
                return pick;
            case SelectMode.Add:
                set.AddRange(pick.Where(p => !set.Contains(p)));
                return set;
            case SelectMode.Toggle:
                foreach (var p in pick)
                {
                    if (!set.Remove(p))
                        set.Add(p);
                }
                return set;
            default:
                set.RemoveAll(pick.Contains);
                return set;
        }
    }
}

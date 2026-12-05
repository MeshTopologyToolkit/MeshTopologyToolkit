namespace MeshTopologyToolkit.Csg;

/// <summary>
/// Node of a BSP tree. All traversals are iterative so deep trees do not overflow the stack.
/// </summary>
internal sealed class CsgNode
{
    private readonly CsgAttributePool _pool;
    private readonly double _epsilon;

    public CsgPlane? Plane;
    public CsgNode? Front;
    public CsgNode? Back;
    public List<CsgPolygon> Polygons = new List<CsgPolygon>();

    public CsgNode(CsgAttributePool pool, double epsilon, List<CsgPolygon>? polygons = null)
    {
        _pool = pool;
        _epsilon = epsilon;
        if (polygons != null)
            Build(polygons);
    }

    private IEnumerable<CsgNode> Nodes()
    {
        var stack = new Stack<CsgNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            if (n.Front != null) stack.Push(n.Front);
            if (n.Back != null) stack.Push(n.Back);
        }
    }

    /// <summary>Converts solid space to empty space and vice versa.</summary>
    public void Invert()
    {
        foreach (var n in Nodes())
        {
            foreach (var p in n.Polygons)
                p.Flip();
            n.Plane?.Flip();
            (n.Front, n.Back) = (n.Back, n.Front);
        }
    }

    /// <summary>Removes all polygons that are inside this tree.</summary>
    public List<CsgPolygon> ClipPolygons(List<CsgPolygon> polygons)
    {
        var result = new List<CsgPolygon>();
        var stack = new Stack<(CsgNode, List<CsgPolygon>)>();
        stack.Push((this, polygons));
        while (stack.Count > 0)
        {
            var (node, list) = stack.Pop();
            if (node.Plane == null)
            {
                result.AddRange(list);
                continue;
            }
            var front = new List<CsgPolygon>();
            var back = new List<CsgPolygon>();
            foreach (var p in list)
                node.Plane.SplitPolygon(p, _epsilon, _pool, front, back, front, back);
            if (node.Front != null)
            {
                if (front.Count > 0)
                    stack.Push((node.Front, front));
            }
            else
            {
                result.AddRange(front);
            }
            // Polygons behind a leaf are inside the solid and get dropped.
            if (node.Back != null && back.Count > 0)
                stack.Push((node.Back, back));
        }
        return result;
    }

    /// <summary>Removes all polygons of this tree that are inside <paramref name="bsp"/>.</summary>
    public void ClipTo(CsgNode bsp)
    {
        foreach (var n in Nodes())
            n.Polygons = bsp.ClipPolygons(n.Polygons);
    }

    public List<CsgPolygon> AllPolygons()
    {
        var result = new List<CsgPolygon>();
        foreach (var n in Nodes())
            result.AddRange(n.Polygons);
        return result;
    }

    /// <summary>Adds polygons to the tree, pushing them down to its leaves.</summary>
    public void Build(List<CsgPolygon> polygons)
    {
        var stack = new Stack<(CsgNode, List<CsgPolygon>)>();
        stack.Push((this, polygons));
        while (stack.Count > 0)
        {
            var (node, list) = stack.Pop();
            if (list.Count == 0)
                continue;
            node.Plane ??= list[0].Plane.Clone();
            var front = new List<CsgPolygon>();
            var back = new List<CsgPolygon>();
            foreach (var p in list)
                node.Plane.SplitPolygon(p, _epsilon, _pool, node.Polygons, node.Polygons, front, back);
            if (front.Count > 0)
            {
                node.Front ??= new CsgNode(_pool, _epsilon);
                stack.Push((node.Front, front));
            }
            if (back.Count > 0)
            {
                node.Back ??= new CsgNode(_pool, _epsilon);
                stack.Push((node.Back, back));
            }
        }
    }
}

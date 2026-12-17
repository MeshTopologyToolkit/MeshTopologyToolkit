namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Pure operations on the sub-object selection of a mesh: grow, shrink, loop, ring, border, element and level conversion.</summary>
public static class SubSelectionOps
{
    // ---- adjacency helpers ----

    private static IEnumerable<int> NeighbourVertices(PolyMesh mesh, int v)
    {
        foreach (var f in mesh.Topology.FacesOfVertex(v))
        {
            var vs = mesh.Faces[f].Vertices;
            int n = vs.Count;
            for (int i = 0; i < n; ++i)
            {
                if (vs[i] != v)
                    continue;
                yield return vs[(i + 1) % n];
                yield return vs[(i + n - 1) % n];
            }
        }
    }

    private static IEnumerable<EdgeKey> EdgesOfVertex(PolyMesh mesh, int v) => NeighbourVertices(mesh, v).Distinct().Select(n => new EdgeKey(v, n));

    private static IEnumerable<EdgeKey> EdgesOfFace(PolyFace face)
    {
        int n = face.Count;
        for (int i = 0; i < n; ++i)
            yield return new EdgeKey(face.Vertices[i], face.Vertices[(i + 1) % n]);
    }

    private static HashSet<int> UsedVertices(PolyMesh mesh)
    {
        var result = new HashSet<int>();
        for (int v = 0; v < mesh.Positions.Count; ++v)
            if (mesh.Topology.FacesOfVertex(v).Count > 0)
                result.Add(v);
        return result;
    }

    private static HashSet<int> AllFaces(PolyMesh mesh) => Enumerable.Range(0, mesh.Faces.Count).ToHashSet();

    private static IEnumerable<EdgeKey> EdgesFor(SubLevel level, PolyMesh mesh) => level == SubLevel.Border ? mesh.Topology.BoundaryEdges : mesh.Topology.Edges;

    // ---- the vertices a selection touches ----

    /// <summary>The vertices a selection affects: the selected vertices, the ends of selected edges, or the corners of selected polygons.</summary>
    public static IReadOnlySet<int> VerticesOf(SubLevel level, SubSelection selection, PolyMesh mesh)
    {
        switch (level.KindOf())
        {
            case SubKind.Vertices:
                return selection.Vertices.Where(v => v >= 0 && v < mesh.Positions.Count).ToHashSet();
            case SubKind.Edges:
                return selection.Edges.SelectMany(e => new[] { e.A, e.B }).ToHashSet();
            case SubKind.Faces:
                return selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).SelectMany(f => mesh.Faces[f].Vertices).ToHashSet();
            default:
                return new HashSet<int>();
        }
    }

    // ---- all, invert ----

    /// <summary>Selects everything at a level (the boundary edges for Border); the other kinds are kept.</summary>
    public static SubSelection SelectAll(SubLevel level, SubSelection selection, PolyMesh mesh) => level.KindOf() switch
    {
        SubKind.Vertices => selection.WithVertices(UsedVertices(mesh)),
        SubKind.Edges => selection.WithEdges(EdgesFor(level, mesh)),
        SubKind.Faces => selection.WithFaces(AllFaces(mesh)),
        _ => selection,
    };

    public static SubSelection Invert(SubLevel level, SubSelection selection, PolyMesh mesh) => level.KindOf() switch
    {
        SubKind.Vertices => selection.WithVertices(UsedVertices(mesh).Where(v => !selection.Vertices.Contains(v))),
        SubKind.Edges => selection.WithEdges(EdgesFor(level, mesh).Where(e => !selection.Edges.Contains(e))),
        SubKind.Faces => selection.WithFaces(AllFaces(mesh).Where(f => !selection.Faces.Contains(f))),
        _ => selection,
    };

    public static SubSelection Clear(SubLevel level, SubSelection selection) => level.KindOf() switch
    {
        SubKind.Vertices => selection.WithVertices(Array.Empty<int>()),
        SubKind.Edges => selection.WithEdges(Array.Empty<EdgeKey>()),
        SubKind.Faces => selection.WithFaces(Array.Empty<int>()),
        _ => selection,
    };

    // ---- grow, shrink ----

    private static HashSet<int> GrowVertices(PolyMesh mesh, IReadOnlySet<int> set)
    {
        var result = new HashSet<int>(set);
        foreach (var v in set)
            if (v >= 0 && v < mesh.Positions.Count)
                result.UnionWith(NeighbourVertices(mesh, v));
        return result;
    }

    private static HashSet<EdgeKey> GrowEdges(PolyMesh mesh, IReadOnlySet<EdgeKey> set, IReadOnlySet<EdgeKey> allowed)
    {
        var result = new HashSet<EdgeKey>(set);
        foreach (var e in set)
        {
            foreach (var n in EdgesOfVertex(mesh, e.A).Concat(EdgesOfVertex(mesh, e.B)))
                if (allowed.Contains(n))
                    result.Add(n);
        }
        return result;
    }

    private static HashSet<int> GrowFaces(PolyMesh mesh, IReadOnlySet<int> set)
    {
        var result = new HashSet<int>(set);
        foreach (var f in set)
            if (f >= 0 && f < mesh.Faces.Count)
                foreach (var v in mesh.Faces[f].Vertices)
                    result.UnionWith(mesh.Topology.FacesOfVertex(v));
        return result;
    }

    /// <summary>Adds everything that touches the selection: neighbouring vertices, edges that share a vertex, polygons that share a vertex.</summary>
    public static SubSelection Grow(SubLevel level, SubSelection selection, PolyMesh mesh)
    {
        switch (level.KindOf())
        {
            case SubKind.Vertices:
                return selection.WithVertices(GrowVertices(mesh, selection.Vertices));
            case SubKind.Edges:
                return selection.WithEdges(GrowEdges(mesh, selection.Edges, EdgesFor(level, mesh).ToHashSet()));
            case SubKind.Faces:
                return selection.WithFaces(GrowFaces(mesh, selection.Faces));
            default:
                return selection;
        }
    }

    /// <summary>Removes what touches something unselected: the reverse of <see cref="Grow"/> on the border of the selection.</summary>
    public static SubSelection Shrink(SubLevel level, SubSelection selection, PolyMesh mesh)
    {
        switch (level.KindOf())
        {
            case SubKind.Vertices:
            {
                var outside = UsedVertices(mesh).Where(v => !selection.Vertices.Contains(v)).ToHashSet();
                var touched = GrowVertices(mesh, outside);
                return selection.WithVertices(selection.Vertices.Where(v => !touched.Contains(v)));
            }
            case SubKind.Edges:
            {
                var allowed = EdgesFor(level, mesh).ToHashSet();
                var outside = allowed.Where(e => !selection.Edges.Contains(e)).ToHashSet();
                var touched = GrowEdges(mesh, outside, allowed);
                return selection.WithEdges(selection.Edges.Where(e => !touched.Contains(e)));
            }
            case SubKind.Faces:
            {
                var outside = AllFaces(mesh).Where(f => !selection.Faces.Contains(f)).ToHashSet();
                var touched = GrowFaces(mesh, outside);
                return selection.WithFaces(selection.Faces.Where(f => !touched.Contains(f)));
            }
            default:
                return selection;
        }
    }

    // ---- loop and ring ----

    private static EdgeKey? NextLoopEdge(PolyMesh mesh, EdgeKey edge, int vertex)
    {
        var topology = mesh.Topology;
        var neighbours = NeighbourVertices(mesh, vertex).Distinct().ToList();
        if (neighbours.Count != 4)
            return null;
        foreach (var n in neighbours)
            if (topology.FacesOfEdge(new EdgeKey(vertex, n)).Count != 2)
                return null;
        var incoming = topology.FacesOfEdge(edge);
        foreach (var n in neighbours)
        {
            var candidate = new EdgeKey(vertex, n);
            if (candidate.Equals(edge))
                continue;
            if (!topology.FacesOfEdge(candidate).Any(incoming.Contains))
                return candidate;
        }
        return null;
    }

    private static void WalkLoop(PolyMesh mesh, EdgeKey start, int vertex, HashSet<EdgeKey> result)
    {
        var edge = start;
        while (NextLoopEdge(mesh, edge, vertex) is { } next && result.Add(next))
        {
            vertex = next.A == vertex ? next.B : next.A;
            edge = next;
        }
    }

    /// <summary>
    /// Adds the edge loop through every selected edge: the loop goes on across vertices with four edges, straight through, and stops at
    /// poles, corners and boundaries.
    /// </summary>
    public static SubSelection Loop(SubSelection selection, PolyMesh mesh)
    {
        var result = new HashSet<EdgeKey>(selection.Edges);
        foreach (var e in selection.Edges)
        {
            WalkLoop(mesh, e, e.A, result);
            WalkLoop(mesh, e, e.B, result);
        }
        return selection.WithEdges(result);
    }

    private static EdgeKey? OppositeEdge(PolyFace face, EdgeKey edge)
    {
        if (face.Count != 4)
            return null;
        var v = face.Vertices;
        for (int i = 0; i < 4; ++i)
        {
            if (new EdgeKey(v[i], v[(i + 1) % 4]).Equals(edge))
                return new EdgeKey(v[(i + 2) % 4], v[(i + 3) % 4]);
        }
        return null;
    }

    /// <summary>Adds the edge ring through every selected edge: the parallel edges across a strip of quads, in both directions.</summary>
    public static SubSelection Ring(SubSelection selection, PolyMesh mesh)
    {
        var topology = mesh.Topology;
        var result = new HashSet<EdgeKey>(selection.Edges);
        foreach (var start in selection.Edges)
        {
            foreach (var firstFace in topology.FacesOfEdge(start))
            {
                var edge = start;
                int face = firstFace;
                while (OppositeEdge(mesh.Faces[face], edge) is { } opposite && result.Add(opposite))
                {
                    int next = -1;
                    foreach (var f in topology.FacesOfEdge(opposite))
                        if (f != face)
                            next = f;
                    if (next < 0)
                        break;
                    edge = opposite;
                    face = next;
                }
            }
        }
        return selection.WithEdges(result);
    }

    // ---- border, element ----

    /// <summary>The whole chain of boundary edges an edge belongs to (empty if the edge is not on a boundary).</summary>
    public static IReadOnlySet<EdgeKey> BorderOf(EdgeKey edge, PolyMesh mesh)
    {
        var topology = mesh.Topology;
        var result = new HashSet<EdgeKey>();
        if (topology.FacesOfEdge(edge).Count != 1)
            return result;
        var queue = new Queue<EdgeKey>();
        result.Add(edge);
        queue.Enqueue(edge);
        while (queue.Count > 0)
        {
            var e = queue.Dequeue();
            foreach (var v in new[] { e.A, e.B })
                foreach (var n in EdgesOfVertex(mesh, v))
                    if (topology.FacesOfEdge(n).Count == 1 && result.Add(n))
                        queue.Enqueue(n);
        }
        return result;
    }

    /// <summary>All polygons connected to a polygon.</summary>
    public static IReadOnlySet<int> ElementOf(int face, PolyMesh mesh)
    {
        int element = mesh.Topology.ElementOfFace(face);
        return Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.Topology.ElementOfFace(f) == element).ToHashSet();
    }

    /// <summary>The elements that contain any of the polygons, as polygons.</summary>
    public static IReadOnlySet<int> ExpandToElements(IEnumerable<int> faces, PolyMesh mesh)
    {
        var elements = faces.Where(f => f >= 0 && f < mesh.Faces.Count).Select(mesh.Topology.ElementOfFace).ToHashSet();
        return Enumerable.Range(0, mesh.Faces.Count).Where(f => elements.Contains(mesh.Topology.ElementOfFace(f))).ToHashSet();
    }

    /// <summary>The whole borders of the boundary edges given.</summary>
    public static IReadOnlySet<EdgeKey> ExpandToBorders(IEnumerable<EdgeKey> edges, PolyMesh mesh)
    {
        var result = new HashSet<EdgeKey>();
        foreach (var e in edges)
            if (!result.Contains(e))
                result.UnionWith(BorderOf(e, mesh));
        return result;
    }

    // ---- converting between levels ----

    /// <summary>
    /// Replaces the selection of the <paramref name="to"/> level by what the selection of <paramref name="from"/> stands for. Going to a
    /// level of smaller parts (polygon to edge to vertex) selects everything touched; going to bigger parts (vertex to edge to polygon)
    /// selects the parts whose corners are all selected.
    /// </summary>
    public static SubSelection Convert(SubLevel from, SubLevel to, SubSelection selection, PolyMesh mesh)
    {
        if (from == SubLevel.Object || to == SubLevel.Object)
            return selection;
        var topology = mesh.Topology;
        switch (to.KindOf())
        {
            case SubKind.Vertices:
                return selection.WithVertices(VerticesOf(from, selection, mesh));
            case SubKind.Edges:
            {
                IEnumerable<EdgeKey> edges;
                switch (from.KindOf())
                {
                    case SubKind.Vertices:
                        edges = EdgesFor(to, mesh).Where(e => selection.Vertices.Contains(e.A) && selection.Vertices.Contains(e.B));
                        break;
                    case SubKind.Edges:
                        edges = selection.Edges;
                        break;
                    default:
                        edges = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).SelectMany(f => EdgesOfFace(mesh.Faces[f])).Distinct();
                        break;
                }
                if (to == SubLevel.Border)
                    edges = edges.Where(e => topology.FacesOfEdge(e).Count == 1);
                return selection.WithEdges(edges);
            }
            default:
            {
                IEnumerable<int> faces;
                switch (from.KindOf())
                {
                    case SubKind.Vertices:
                        faces = Enumerable.Range(0, mesh.Faces.Count).Where(f => mesh.Faces[f].Vertices.All(selection.Vertices.Contains));
                        break;
                    case SubKind.Edges:
                        faces = Enumerable.Range(0, mesh.Faces.Count).Where(f => EdgesOfFace(mesh.Faces[f]).All(selection.Edges.Contains));
                        break;
                    default:
                        faces = selection.Faces;
                        break;
                }
                if (to == SubLevel.Element)
                    faces = ExpandToElements(faces, mesh);
                return selection.WithFaces(faces);
            }
        }
    }

    // ---- combining picks with the current selection ----

    /// <summary>Applies a pick to the selection of a level: replace, add, toggle or remove. Other kinds are kept.</summary>
    public static SubSelection Combine(SubLevel level, SubSelection current, SubSelection picked, SelectMode mode) => level.KindOf() switch
    {
        SubKind.Vertices => current.WithVertices(Combine(current.Vertices, picked.Vertices, mode)),
        SubKind.Edges => current.WithEdges(Combine(current.Edges, picked.Edges, mode)),
        SubKind.Faces => current.WithFaces(Combine(current.Faces, picked.Faces, mode)),
        _ => current,
    };

    private static HashSet<T> Combine<T>(IReadOnlySet<T> current, IReadOnlySet<T> picked, SelectMode mode)
    {
        var set = new HashSet<T>(current);
        switch (mode)
        {
            case SelectMode.Replace:
                return new HashSet<T>(picked);
            case SelectMode.Add:
                set.UnionWith(picked);
                return set;
            case SelectMode.Toggle:
                foreach (var p in picked)
                    if (!set.Remove(p))
                        set.Add(p);
                return set;
            default:
                set.ExceptWith(picked);
                return set;
        }
    }
}

using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>How the polygons of an extrusion move.</summary>
public enum ExtrudeMode
{
    /// <summary>Connected polygons move together along their average normal.</summary>
    Group,
    /// <summary>Connected polygons stay together but every vertex follows the normal of its own polygons.</summary>
    LocalNormal,
    /// <summary>Every polygon moves along its own normal, separately.</summary>
    ByPolygon,
}

/// <summary>Extrude, inset and bevel of polygons, and extrusion of an open border.</summary>
public static class ExtrudeOps
{
    private static Vector3 Mitre(IReadOnlyList<Vector3> directions)
    {
        if (directions.Count == 0)
            return Vector3.Zero;
        if (directions.Count == 2)
            return (directions[0] + directions[1]) / MathF.Max(0.2f, 1f + Vector3.Dot(directions[0], directions[1]));
        return Vector3.Normalize(directions.Aggregate(Vector3.Zero, (s, d) => s + d) + new Vector3(1e-9f));
    }

    private static List<List<int>> Groups(PolyMesh mesh, IReadOnlyList<int> faces, ExtrudeMode mode)
    {
        if (mode == ExtrudeMode.ByPolygon)
            return faces.Select(f => new List<int> { f }).ToList();
        var set = faces.ToHashSet();
        var seen = new HashSet<int>();
        var groups = new List<List<int>>();
        foreach (var start in faces)
        {
            if (!seen.Add(start))
                continue;
            var group = new List<int>();
            var stack = new Stack<int>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                int f = stack.Pop();
                group.Add(f);
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                    foreach (var other in mesh.Topology.FacesOfEdge(new EdgeKey(vs[i], vs[(i + 1) % vs.Count])))
                        if (set.Contains(other) && seen.Add(other))
                            stack.Push(other);
            }
            groups.Add(group);
        }
        return groups;
    }

    /// <summary>
    /// Extrudes polygons: they move by <paramref name="height"/> along their normal and a wall of new polygons joins them to the old
    /// outline. <paramref name="outline"/> then moves the new outline inward (negative: outward), which together makes a bevel.
    /// </summary>
    public static OpResult ExtrudeFaces(PolyMesh mesh, SubSelection selection, float height, float outline, ExtrudeMode mode)
    {
        var selected = selection.Faces.Where(f => f >= 0 && f < mesh.Faces.Count).OrderBy(f => f).ToList();
        if (selected.Count == 0)
            return OpResult.Fail(mesh, selection, "Select polygons to extrude.");

        var original = mesh.Positions;
        var positions = original.ToList();
        var faces = mesh.Faces.ToList();
        var walls = new List<(int A, int B, int CopyA, int CopyB, int Source)>();

        foreach (var group in Groups(mesh, selected, mode))
        {
            var set = group.ToHashSet();
            var boundary = new List<(int A, int B, int Face)>();
            foreach (var f in group)
            {
                var vs = mesh.Faces[f].Vertices;
                for (int i = 0; i < vs.Count; ++i)
                {
                    int a = vs[i], b = vs[(i + 1) % vs.Count];
                    if (mesh.Topology.FacesOfEdge(new EdgeKey(a, b)).Count(set.Contains) == 1)
                        boundary.Add((a, b, f));
                }
            }

            var groupNormalSum = group.Aggregate(Vector3.Zero, (s, f) => s + mesh.Topology.FaceNormalVector(f));
            var groupNormal = MeshEdit.SafeNormalize(groupNormalSum, Vector3.UnitY);
            var vertexNormal = new Dictionary<int, Vector3>();
            if (mode == ExtrudeMode.LocalNormal)
            {
                foreach (var f in group)
                    foreach (var v in mesh.Faces[f].Vertices)
                        vertexNormal[v] = vertexNormal.GetValueOrDefault(v) + mesh.Topology.FaceNormalVector(f);
                foreach (var v in vertexNormal.Keys.ToList())
                    vertexNormal[v] = MeshEdit.SafeNormalize(vertexNormal[v], groupNormal);
            }
            Vector3 NormalAt(int v) => mode == ExtrudeMode.LocalNormal ? vertexNormal[v] : groupNormal;

            // The inward direction at each outline vertex (a mitre of the two outline edges that meet there).
            var inwardEdges = new Dictionary<int, List<Vector3>>();
            foreach (var (a, b, _) in boundary)
            {
                var dir = MeshEdit.SafeNormalize(original[b] - original[a], Vector3.UnitX);
                var inward = MeshEdit.SafeNormalize(Vector3.Cross(groupNormal, dir), Vector3.UnitX);
                foreach (var v in new[] { a, b })
                {
                    if (!inwardEdges.TryGetValue(v, out var list))
                        inwardEdges[v] = list = new List<Vector3>();
                    list.Add(inward);
                }
            }

            var copy = new Dictionary<int, int>();
            foreach (var v in boundary.SelectMany(e => new[] { e.A, e.B }).Distinct())
            {
                copy[v] = positions.Count;
                positions.Add(original[v] + NormalAt(v) * height + Mitre(inwardEdges[v]) * outline);
            }
            foreach (var v in group.SelectMany(f => mesh.Faces[f].Vertices).Distinct().Where(v => !copy.ContainsKey(v)))
                positions[v] = original[v] + NormalAt(v) * height;

            foreach (var f in group)
            {
                var face = mesh.Faces[f];
                var affine = FaceUv.Affine(original, face);
                var vs = face.Vertices.Select(v => copy.TryGetValue(v, out var c) ? c : v).ToList();
                faces[f] = face.WithVertices(vs, vs.Select(v => affine(positions[v])).ToList());
            }
            foreach (var (a, b, face) in boundary)
                walls.Add((a, b, copy[a], copy[b], face));
        }

        foreach (var (a, b, copyA, copyB, source) in walls)
        {
            var corners = new[] { a, b, copyB, copyA };
            var uv = FaceUv.Planar(corners.Select(v => positions[v]).ToList());
            faces.Add(new PolyFace(corners, uv, mesh.Faces[source].MaterialId));
        }

        var compaction = MeshEdit.Compact(positions, faces);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithFaces(compaction.Faces(selected)));
    }

    /// <summary>Insets polygons: a ring of new polygons around each group (or each polygon) and the old polygons shrink into it.</summary>
    public static OpResult Inset(PolyMesh mesh, SubSelection selection, float amount, bool byPolygon) =>
        ExtrudeFaces(mesh, selection, 0f, amount, byPolygon ? ExtrudeMode.ByPolygon : ExtrudeMode.Group);

    /// <summary>
    /// Extrudes boundary edges of an open surface: each gets a new polygon that sticks out by <paramref name="height"/> along the surface
    /// normal and by <paramref name="width"/> away from the surface within its plane.
    /// </summary>
    public static OpResult ExtrudeBorder(PolyMesh mesh, SubSelection selection, float height, float width)
    {
        var topology = mesh.Topology;
        var edges = new List<(int A, int B, int Face)>();
        foreach (var e in selection.Edges)
        {
            var faces = topology.FacesOfEdge(e);
            if (faces.Count != 1)
                continue;
            var vs = mesh.Faces[faces[0]].Vertices;
            for (int i = 0; i < vs.Count; ++i)
                if (new EdgeKey(vs[i], vs[(i + 1) % vs.Count]).Equals(e))
                    edges.Add((vs[i], vs[(i + 1) % vs.Count], faces[0]));
        }
        if (edges.Count == 0)
            return OpResult.Fail(mesh, selection, "Select border edges (edges with a polygon on one side only) to extrude.");

        var original = mesh.Positions;
        var normals = new Dictionary<int, Vector3>();
        var outward = new Dictionary<int, List<Vector3>>();
        foreach (var (a, b, face) in edges)
        {
            var n = mesh.Topology.FaceNormal(face);
            var dir = MeshEdit.SafeNormalize(original[b] - original[a], Vector3.UnitX);
            var o = MeshEdit.SafeNormalize(Vector3.Cross(dir, n), Vector3.UnitX);
            foreach (var v in new[] { a, b })
            {
                normals[v] = normals.GetValueOrDefault(v) + n;
                if (!outward.TryGetValue(v, out var list))
                    outward[v] = list = new List<Vector3>();
                list.Add(o);
            }
        }

        var positions = original.ToList();
        var copy = new Dictionary<int, int>();
        foreach (var v in normals.Keys.OrderBy(v => v))
        {
            copy[v] = positions.Count;
            positions.Add(original[v] + MeshEdit.SafeNormalize(normals[v], Vector3.UnitY) * height + Mitre(outward[v]) * width);
        }

        var faces2 = mesh.Faces.ToList();
        var newEdges = new List<EdgeKey>();
        foreach (var (a, b, face) in edges)
        {
            var corners = new[] { b, a, copy[a], copy[b] };
            faces2.Add(new PolyFace(corners, FaceUv.Planar(corners.Select(v => positions[v]).ToList()), mesh.Faces[face].MaterialId));
            newEdges.Add(new EdgeKey(copy[a], copy[b]));
        }
        var compaction = MeshEdit.Compact(positions, faces2);
        return new OpResult(compaction.Mesh, SubSelection.Empty.WithEdges(compaction.Edges(newEdges)).WithVertices(compaction.Vertices(copy.Values)));
    }
}

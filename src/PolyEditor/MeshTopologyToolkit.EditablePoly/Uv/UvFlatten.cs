using System.Numerics;

namespace MeshTopologyToolkit.EditablePoly;

/// <summary>Flatten mapping: polygons are split into charts by the angle between neighbours, each chart is projected onto its own plane, then all are packed.</summary>
public static class UvFlatten
{
    public static (PolyMesh Mesh, IReadOnlyList<UvChart> Charts) Flatten(PolyMesh mesh, IEnumerable<int>? faces, float angleDegrees, IReadOnlySet<EdgeKey>? seams, float spacing, bool allowRotate = true)
    {
        var picked = faces == null ? Enumerable.Range(0, mesh.Faces.Count).ToHashSet() : faces.Where(f => f >= 0 && f < mesh.Faces.Count).ToHashSet();
        var topology = mesh.Topology;
        float cos = MathF.Cos(Math.Clamp(angleDegrees, 0f, 180f) * MathF.PI / 180f);
        var seen = new HashSet<int>();
        var result = mesh.Faces.ToArray();
        var charts = new List<UvChart>();
        foreach (var start in picked.OrderBy(f => f))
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
                var nf = Vector3.Normalize(topology.FaceNormalVector(f));
                for (int i = 0; i < vs.Count; ++i)
                {
                    var edge = new EdgeKey(vs[i], vs[(i + 1) % vs.Count]);
                    if (seams != null && seams.Contains(edge))
                        continue;
                    foreach (var other in topology.FacesOfEdge(edge))
                    {
                        if (other == f || !picked.Contains(other) || seen.Contains(other))
                            continue;
                        if (Vector3.Dot(nf, Vector3.Normalize(topology.FaceNormalVector(other))) >= cos - 1e-6f)
                        {
                            seen.Add(other);
                            stack.Push(other);
                        }
                    }
                }
            }
            charts.Add(new UvChart(group));
            Project(mesh, group, result);
        }
        var flat = new PolyMesh(mesh.Positions, result);
        return (UvPack.Pack(flat, charts, spacing, allowRotate), charts);
    }

    private static void Project(PolyMesh mesh, List<int> group, PolyFace[] result)
    {
        var normal = Vector3.Zero;
        foreach (var f in group)
            normal += mesh.Topology.FaceNormalVector(f);
        normal = MeshEdit.SafeNormalize(normal, Vector3.UnitY);

        // The longest edge of the chart, projected into the plane, becomes the U axis.
        Vector3 u = Vector3.Zero;
        float longest = 0f;
        foreach (var f in group)
        {
            var vs = mesh.Faces[f].Vertices;
            for (int i = 0; i < vs.Count; ++i)
            {
                var e = mesh.Positions[vs[(i + 1) % vs.Count]] - mesh.Positions[vs[i]];
                e -= normal * Vector3.Dot(e, normal);
                float l = e.LengthSquared();
                if (l > longest)
                {
                    longest = l;
                    u = e;
                }
            }
        }
        u = longest > 1e-18f ? Vector3.Normalize(u) : (MathF.Abs(normal.Y) < 0.9f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, normal)) : Vector3.UnitX);
        var v = Vector3.Cross(normal, u);
        var origin = mesh.Positions[mesh.Faces[group[0]].Vertices[0]];
        foreach (var f in group)
        {
            var face = mesh.Faces[f];
            result[f] = face.WithUv(face.Vertices.Select(c => { var d = mesh.Positions[c] - origin; return new Vector2(Vector3.Dot(d, u), Vector3.Dot(d, v)); }).ToList());
        }
    }
}

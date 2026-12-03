using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>Turns a <see cref="Doom3Model"/> into a mesh with one draw call per material.</summary>
internal static class Doom3MeshBuilder
{
    private sealed class Group
    {
        public Material Material = null!;
        public readonly List<Doom3Surface> Surfaces = new List<Doom3Surface>();
    }

    /// <summary>
    /// Builds the mesh of a model. Surfaces whose material is not drawn are skipped. Doom 3 wraps its triangles clockwise, so the order of two
    /// corners of every triangle is swapped. Returns null when nothing is left.
    /// </summary>
    public static (UnifiedIndexedMesh mesh, List<Material> materials, Vector3 min, Vector3 max)? Build(string name, Doom3Model model, Doom3MaterialResolver resolver, bool includeInvisible)
    {
        var groups = new Dictionary<Material, Group>();
        var order = new List<Group>();
        foreach (var surface in model.Surfaces)
        {
            if (!surface.HasGeometry) continue;
            var material = resolver.Resolve(surface.Material, includeInvisible);
            if (material == null) continue;
            if (!groups.TryGetValue(material, out var group))
            {
                group = new Group { Material = material };
                groups[material] = group;
                order.Add(group);
            }
            group.Surfaces.Add(surface);
        }
        if (order.Count == 0) return null;

        var mesh = new UnifiedIndexedMesh(name);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var materials = new List<Material>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var group in order)
        {
            var start = mesh.Indices.Count;
            foreach (var surface in group.Surfaces)
            {
                var baseVertex = positions.Count;
                for (int i = 0; i < surface.Positions.Count; ++i)
                {
                    var p = surface.Positions[i];
                    positions.Add(p);
                    normals.Add(i < surface.Normals.Count ? surface.Normals[i] : Vector3.UnitZ);
                    uvs.Add(i < surface.TexCoords.Count ? surface.TexCoords[i] : Vector2.Zero);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                for (int i = 0; i + 2 < surface.Indices.Count; i += 3)
                {
                    int a = surface.Indices[i], b = surface.Indices[i + 1], c = surface.Indices[i + 2];
                    if (a >= surface.Positions.Count || b >= surface.Positions.Count || c >= surface.Positions.Count || a < 0 || b < 0 || c < 0) continue;
                    mesh.Indices.Add(baseVertex + a);
                    mesh.Indices.Add(baseVertex + c);
                    mesh.Indices.Add(baseVertex + b);
                }
            }
            var count = mesh.Indices.Count - start;
            if (count == 0) continue;
            mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, count));
            materials.Add(group.Material);
        }
        if (mesh.DrawCalls.Count == 0) return null;
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        return (mesh, materials, min, max);
    }
}

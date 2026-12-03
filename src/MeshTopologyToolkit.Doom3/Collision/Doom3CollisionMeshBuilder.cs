using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>Turns the polygons of a collision model into a mesh for looking at them: one draw call per kind of contents, each with its own flat color.</summary>
internal static class Doom3CollisionMeshBuilder
{
    private static readonly (string name, Vector4 color)[] Kinds =
    {
        ("collision_solid", new Vector4(0.65f, 0.65f, 0.7f, 1f)),
        ("collision_playerclip", new Vector4(0.2f, 0.45f, 1f, 1f)),
        ("collision_monsterclip", new Vector4(1f, 0.25f, 0.25f, 1f)),
        ("collision_trigger", new Vector4(0.2f, 0.85f, 0.3f, 1f)),
        ("collision_liquid", new Vector4(0.1f, 0.85f, 0.9f, 1f)),
        ("collision_other", new Vector4(0.95f, 0.8f, 0.2f, 1f)),
    };

    private static int KindOf(Doom3ContentFlags contents)
    {
        if ((contents & Doom3ContentFlags.Trigger) != 0) return 3;
        if ((contents & (Doom3ContentFlags.Water | Doom3ContentFlags.Slime | Doom3ContentFlags.Lava)) != 0) return 4;
        if ((contents & Doom3ContentFlags.Solid) != 0) return 0;
        if ((contents & Doom3ContentFlags.PlayerClip) != 0) return 1;
        if ((contents & Doom3ContentFlags.MonsterClip) != 0) return 2;
        return 5;
    }

    /// <summary>The materials used by <see cref="Build"/>, created once and shared.</summary>
    public static Material[] CreateMaterials()
    {
        var materials = new Material[Kinds.Length];
        for (int i = 0; i < Kinds.Length; ++i)
            materials[i] = new Material(Kinds[i].name, Kinds[i].color) { DoubleSided = true };
        return materials;
    }

    /// <summary>Null when the model has no polygons. Triangles are turned to face the same way as the plane of their polygon.</summary>
    public static (UnifiedIndexedMesh mesh, List<Material> materials)? Build(string name, Doom3CollisionModel model, Material[] kindMaterials)
    {
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var indicesByKind = new List<int>[Kinds.Length];
        for (int i = 0; i < indicesByKind.Length; ++i)
            indicesByKind[i] = new List<int>();

        foreach (var polygon in model.Polygons)
        {
            if (polygon.Points.Count < 3) continue;
            var normal = new Vector3(polygon.Plane.X, polygon.Plane.Y, polygon.Plane.Z);
            var list = indicesByKind[KindOf(polygon.Contents)];
            var first = positions.Count;
            foreach (var point in polygon.Points)
            {
                positions.Add(point);
                normals.Add(normal);
                uvs.Add(Vector2.Zero);
            }
            for (int i = 1; i + 1 < polygon.Points.Count; ++i)
            {
                var a = polygon.Points[0];
                var b = polygon.Points[i];
                var c = polygon.Points[i + 1];
                var facing = Vector3.Dot(Vector3.Cross(b - a, c - a), normal);
                list.Add(first);
                list.Add(first + (facing >= 0 ? i : i + 1));
                list.Add(first + (facing >= 0 ? i + 1 : i));
            }
        }
        if (positions.Count == 0) return null;

        var mesh = new UnifiedIndexedMesh(name);
        var materials = new List<Material>();
        for (int kind = 0; kind < Kinds.Length; ++kind)
        {
            if (indicesByKind[kind].Count == 0) continue;
            var start = mesh.Indices.Count;
            foreach (var index in indicesByKind[kind]) mesh.Indices.Add(index);
            mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, indicesByKind[kind].Count));
            materials.Add(kindMaterials[kind]);
        }
        if (mesh.DrawCalls.Count == 0) return null;
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        return (mesh, materials);
    }
}

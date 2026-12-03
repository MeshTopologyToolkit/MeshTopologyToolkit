using System.Numerics;
using MeshTopologyToolkit.Ase;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Maps an <see cref="AseScene"/> to a <see cref="Doom3Model"/> the way Doom 3 reads ASE files: the bitmap path of a material gives the material
/// name, faces are grouped by material, V is flipped and the triangles are wound clockwise. ASE vertices are already in map space.
/// </summary>
internal static class Doom3AseModel
{
    public static Doom3Model Read(byte[] data, string name)
        => Read(AseReader.Read(System.Text.Encoding.GetEncoding(28591).GetString(data)), name);

    public static Doom3Model Read(AseScene scene, string name)
    {
        var model = new Doom3Model(name);
        foreach (var geom in scene.GeomObjects)
            AddGeometry(model, scene, geom);
        return model;
    }

    /// <summary>Converts the bitmap path of a material ("//base/textures/x/y.tga") to the material name ("textures/x/y").</summary>
    internal static string MaterialNameFromBitmap(string bitmap)
    {
        var path = bitmap.Replace('\\', '/');
        var baseIndex = path.LastIndexOf("/base/", StringComparison.OrdinalIgnoreCase);
        if (baseIndex >= 0) path = path.Substring(baseIndex + 6);
        else
        {
            var textures = path.LastIndexOf("textures/", StringComparison.OrdinalIgnoreCase);
            if (textures >= 0) path = path.Substring(textures);
        }
        path = path.TrimStart('/');
        var dot = path.LastIndexOf('.');
        if (dot > path.LastIndexOf('/')) path = path.Substring(0, dot);
        return path;
    }

    private static string NameOf(AseMaterial? material, string fallback)
    {
        if (material == null) return fallback;
        if (material.DiffuseBitmap != null) return MaterialNameFromBitmap(material.DiffuseBitmap);
        return material.Name.Length > 0 ? material.Name : fallback;
    }

    private static void AddGeometry(Doom3Model model, AseScene scene, AseGeomObject geom)
    {
        var mesh = geom.Mesh;
        if (mesh.Faces.Count == 0) return;

        const string defaultName = "textures/common/default";
        var material = geom.MaterialRef >= 0 && geom.MaterialRef < scene.Materials.Count ? scene.Materials[geom.MaterialRef] : null;
        var topName = NameOf(material, defaultName);
        var subNames = material == null ? new List<string>() : material.SubMaterials.Select(s => NameOf(s, topName)).ToList();

        var hasUv = mesh.TFaces.Count == mesh.Faces.Count;
        var surfaces = new Dictionary<string, (Doom3Surface surface, Dictionary<(int v, int t, Vector3 n), int> lookup)>();
        var created = new List<Doom3Surface>();
        for (int f = 0; f < mesh.Faces.Count; ++f)
        {
            var face = mesh.Faces[f];
            var materialName = subNames.Count > 0 ? subNames[((face.MaterialId % subNames.Count) + subNames.Count) % subNames.Count] : topName;
            if (!surfaces.TryGetValue(materialName, out var entry))
            {
                entry = (new Doom3Surface(materialName), new Dictionary<(int, int, Vector3), int>());
                surfaces[materialName] = entry;
                created.Add(entry.surface);
            }

            var corner = new int[3];
            for (int i = 0; i < 3; ++i)
            {
                var vertex = i == 0 ? face.A : i == 1 ? face.B : face.C;
                var position = mesh.Vertices[vertex];
                Vector3 normal;
                if (f * 3 + i < mesh.VertexNormals.Count) normal = mesh.VertexNormals[f * 3 + i];
                else
                {
                    var n = Vector3.Cross(mesh.Vertices[face.B] - mesh.Vertices[face.A], mesh.Vertices[face.C] - mesh.Vertices[face.A]);
                    normal = n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitZ;
                }
                var t = -1;
                var uv = Vector2.Zero;
                if (hasUv)
                {
                    var tface = mesh.TFaces[f];
                    t = i == 0 ? tface.A : i == 1 ? tface.B : tface.C;
                    var tv = mesh.TVertices[t];
                    uv = new Vector2(tv.X, 1f - tv.Y);
                }
                var key = (vertex, t, normal);
                if (!entry.lookup.TryGetValue(key, out var index))
                {
                    index = entry.surface.Positions.Count;
                    entry.lookup[key] = index;
                    entry.surface.Positions.Add(position);
                    entry.surface.Normals.Add(normal);
                    entry.surface.TexCoords.Add(uv);
                }
                corner[i] = index;
            }
            // 3ds Max faces are counter-clockwise; Doom 3 wants them clockwise.
            entry.surface.Indices.Add(corner[0]);
            entry.surface.Indices.Add(corner[2]);
            entry.surface.Indices.Add(corner[1]);
        }
        model.Surfaces.AddRange(created.Where(s => s.HasGeometry));
    }
}

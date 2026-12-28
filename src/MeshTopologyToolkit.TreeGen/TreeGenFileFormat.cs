using System.Numerics;

namespace MeshTopologyToolkit.TreeGen;

/// <summary>
/// Reads TreeGen Studio engine files (<c>.treegen</c>) as one mesh with a draw call per part and level of detail
/// (<see cref="MeshDrawCall.LodLevel"/>), a material per surface and the wind weights as the <see cref="WindAttribute"/> vertex attribute.
/// What has no place in a <see cref="FileContainer"/> (switch heights, wind settings, colliders, recipe) is read with
/// <see cref="TreeGenDocument.Read"/>. Writing is not supported.
/// </summary>
public class TreeGenFileFormat : IFileFormat
{
    /// <summary>Wind weights of each vertex as a <see cref="Vector4"/> in 0..1: base-to-tip weight, phase, flexibility, blade span.</summary>
    public static readonly MeshAttributeKey WindAttribute = new MeshAttributeKey("_WIND", 0);

    private static readonly SupportedExtension[] _extensions = { new SupportedExtension("TreeGen engine tree .TREEGEN", ".treegen") };

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public SpaceTransform FormatToGltfTransform => SpaceTransform.Identity;

    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        content = new FileContainer();
        if (!entry.Exists) return false;

        TreeGenDocument document;
        try
        {
            using var stream = entry.OpenRead();
            if (stream == null) return false;
            document = TreeGenDocument.Read(stream);
        }
        catch (InvalidDataException)
        {
            return false;
        }

        content = ToContainer(document, Path.GetFileNameWithoutExtension(entry.Name));
        return true;
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;

    /// <summary>Builds the generic content of a document.</summary>
    public static FileContainer ToContainer(TreeGenDocument document, string name)
    {
        var content = new FileContainer();
        var materials = document.Materials.Select(m => ToMaterial(m, content)).ToList();

        var mesh = new UnifiedIndexedMesh(name);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var colors = new ListMeshVertexAttribute<Vector4>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var wind = new ListMeshVertexAttribute<Vector4>();
        for (int level = 0; level < document.Levels.Count; level++)
        {
            foreach (var part in document.Levels[level].Parts)
            {
                int baseVertex = positions.Count;
                for (int i = 0; i < part.Positions.Length; i++)
                {
                    positions.Add(part.Positions[i]);
                    normals.Add(part.Normals[i]);
                    colors.Add(new Vector4(part.Colors[i], 1f));
                    uvs.Add(part.TexCoords[i]);
                    wind.Add(new Vector4(part.Wind[i * 4], part.Wind[i * 4 + 1], part.Wind[i * 4 + 2], part.Wind[i * 4 + 3]) / 255f);
                }
                int start = mesh.Indices.Count;
                foreach (var index in part.Indices) mesh.Indices.Add(baseVertex + index);
                int material = document.Materials.FindIndex(m => m.Name == part.Material);
                mesh.DrawCalls.Add(new MeshDrawCall(level, material, MeshTopology.TriangleList, start, part.Indices.Length));
            }
        }
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.Color, colors);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);
        mesh.AddAttribute(WindAttribute, wind);

        content.Add(mesh);
        var scene = new Scene { Name = name };
        scene.AddChild(new Node { Name = name, Mesh = new MeshReference(mesh, materials) });
        content.Add(scene);
        content.FileToGltfTransform = SpaceTransform.Identity;
        return content;
    }

    private static Material ToMaterial(TreeGenMaterial source, FileContainer content)
    {
        var material = new Material(source.Name, Vector4.One) { DoubleSided = source.Name == "leaf" };
        if (source.Name == "leaf")
        {
            material.AlphaMode = AlphaMode.Mask;
            material.AlphaCutoff = 0.43f;
        }
        Add(MaterialParam.BaseColor, source.Albedo, "albedo");
        Add(MaterialParam.Normal, source.Normal, "normal");
        // Roughness in G and metalness in B, occlusion in R: the layout of the glTF textures.
        var orm = Texture(source.Orm, $"{source.Name}_orm");
        material.SetTexture(MaterialParam.MetallicRoughness, orm);
        material.SetTexture(MaterialParam.Occlusion, orm);
        content.Add(orm);
        content.Add(material);
        return material;

        void Add(string slot, TreeGenImage image, string suffix)
        {
            var texture = Texture(image, $"{source.Name}_{suffix}");
            material.SetTexture(slot, texture);
            content.Add(texture);
        }
    }

    private static Texture Texture(TreeGenImage image, string name)
    {
        var pixels = new Color32[image.Width * image.Height];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Color32(image.Rgba[i * 4], image.Rgba[i * 4 + 1], image.Rgba[i * 4 + 2], image.Rgba[i * 4 + 3]);
        return new Texture(name + ".png", FastPng.Encode(image.Width, image.Height, pixels));
    }
}

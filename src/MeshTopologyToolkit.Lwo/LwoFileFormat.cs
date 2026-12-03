using System.Numerics;

namespace MeshTopologyToolkit.Lwo;

/// <summary>
/// Reads LightWave 2 object files (.lwo) as one mesh with a draw call and a material per surface. The geometry is in the left-handed, Y-up space of
/// the file; <see cref="FileContainer.FileToGltfTransform"/> converts it to glTF space (X mirrored, triangles re-wound, V flipped).
/// Writing is not supported.
/// </summary>
public class LwoFileFormat : IFileFormat
{
    private static readonly SupportedExtension[] _extensions = { new SupportedExtension("LightWave object .LWO", ".lwo") };

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform._XYZ, flipV: true, flipFaceIndices: true);

    public bool TryRead(IFileSystemEntry entry, out FileContainer content)
    {
        content = new FileContainer();
        if (!entry.Exists) return false;

        byte[] data;
        using (var stream = entry.OpenRead())
        {
            if (stream == null) return false;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            data = memory.ToArray();
        }

        LwoObject obj;
        try
        {
            obj = LwoReader.Read(data);
        }
        catch (InvalidDataException)
        {
            return false;
        }

        var surfaces = LwoMeshBuilder.Build(obj);
        if (surfaces.Count == 0) return false;

        var name = Path.GetFileNameWithoutExtension(entry.Name);
        var mesh = new UnifiedIndexedMesh(name);
        var positions = new ListMeshVertexAttribute<Vector3>();
        var normals = new ListMeshVertexAttribute<Vector3>();
        var uvs = new ListMeshVertexAttribute<Vector2>();
        var materials = new List<Material>();
        foreach (var surface in surfaces)
        {
            var baseVertex = positions.Count;
            for (int i = 0; i < surface.Positions.Count; ++i)
            {
                positions.Add(surface.Positions[i]);
                normals.Add(surface.Normals[i]);
                uvs.Add(surface.TexCoords[i]);
            }
            var start = mesh.Indices.Count;
            foreach (var index in surface.Indices) mesh.Indices.Add(baseVertex + index);

            var color = surface.Surface?.Color ?? new Vector3(0.78431f);
            var materialName = surface.Name.Length > 0 ? surface.Name : "default";
            mesh.DrawCalls.Add(new MeshDrawCall(materials.Count, MeshTopology.TriangleList, start, surface.Indices.Count));
            materials.Add(new Material(materialName, new Vector4(color, 1f)));
        }
        mesh.AddAttribute(MeshAttributeKey.Position, positions);
        mesh.AddAttribute(MeshAttributeKey.Normal, normals);
        mesh.AddAttribute(MeshAttributeKey.TexCoord, uvs);

        content.Meshes.Add(mesh);
        foreach (var material in materials) content.Materials.Add(material);
        var scene = new Scene { Name = name };
        scene.AddChild(new Node { Name = name, Mesh = new MeshReference(mesh, materials) });
        content.Scenes.Add(scene);
        content.FileToGltfTransform = FormatToGltfTransform;
        return true;
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;
}

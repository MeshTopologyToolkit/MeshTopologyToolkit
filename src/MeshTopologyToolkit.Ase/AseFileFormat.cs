using System.Text;

namespace MeshTopologyToolkit.Ase;

/// <summary>
/// Reads and writes Autodesk ASCII Scene Export (.ase) files. A file becomes one node per geometry object (with its node transform and parent),
/// one material per material or sub-material, and a mesh with one draw call per sub-material. Textures are found next to the file by the file
/// name of the material's bitmap. The geometry is in the Z-up space of 3ds Max; <see cref="FileContainer.FileToGltfTransform"/> converts it
/// to glTF space (and flips V, which points up in ASE).
/// </summary>
public class AseFileFormat : IFileFormat
{
    private static readonly SupportedExtension[] _extensions = { new SupportedExtension("Autodesk ASCII Scene .ASE", ".ase") };

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

    public SpaceTransform FormatToGltfTransform => new SpaceTransform(SpaceTransform.X_ZY, flipV: true);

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

        if (!AseReader.HasMagic(data)) return false;
        var scene = AseReader.Read(data);
        content = AseContentConverter.ToContainer(scene, entry, FormatToGltfTransform);
        return true;
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content)
    {
        var scene = AseContentConverter.FromContainer(content, System.IO.Path.GetFileName(entry.Name));
        using var stream = entry.OpenWrite();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        AseWriter.Write(writer, scene);
        return true;
    }
}

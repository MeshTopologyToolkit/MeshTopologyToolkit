namespace MeshTopologyToolkit.Blend;

/// <summary>
/// Reads Blender (.blend) files, version 2.80 and newer, plain, gzip or zstd compressed. Modifiers are not evaluated: the stored base mesh is imported.
/// Blender is Z-up and right-handed; <see cref="FileContainer.FileToGltfTransform"/> converts it to glTF space. Writing is not supported.
/// </summary>
public class BlendFileFormat : IFileFormat
{
    private static readonly SupportedExtension[] _extensions = { new SupportedExtension("Blender .BLEND", ".blend") };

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

        if (!BlendFile.LooksLikeBlend(data)) return false;
        try
        {
            var file = BlendFile.Parse(data);
            content = new BlendSceneReader(file, entry).Read(FormatToGltfTransform);
            return true;
        }
        catch (Exception e) when (e is InvalidDataException || e is IndexOutOfRangeException || e is ArgumentException ||
                                  e is NullReferenceException || e is OverflowException || e is InvalidOperationException)
        {
            // Truncated or damaged files can break the lazy readers anywhere; they are not blend files we can read.
            content = new FileContainer();
            return false;
        }
    }

    public bool TryWrite(IFileSystemEntry entry, FileContainer content) => false;
}

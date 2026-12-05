namespace MeshTopologyToolkit.Off
{
    /// <summary>
    /// Reads and writes the OFF (Object File Format) of Geomview, a description of the polygons of an object.
    /// Reading covers ASCII and binary files with every header prefix (<c>ST</c>, <c>C</c>, <c>N</c>, <c>4</c>, <c>n</c>): vertex normals, colours and
    /// texture coordinates, per-face colours, polygons of any size (triangulated), and faces of one or two vertices (points and lines).
    /// Writing produces ASCII OFF of the first scene, with node transforms applied, as one mesh.
    /// </summary>
    public class ObjectFileFormat : IFileFormat
    {
        static readonly SupportedExtension[] _extensions = new[] {
            new SupportedExtension("Object File Format .OFF", ".off"),
        };

        /// <summary>OFF has no axis convention; its coordinates are used as they are.</summary>
        public SpaceTransform FormatToGltfTransform => SpaceTransform.Identity;

        /// <inheritdoc/>
        public IReadOnlyList<SupportedExtension> SupportedExtensions => _extensions;

        /// <inheritdoc/>
        public bool TryRead(IFileSystemEntry entry, out FileContainer content)
        {
            content = new FileContainer();

            if (!entry.Exists)
                return false;

            byte[] data;
            using (var stream = entry.OpenRead())
            {
                if (stream == null)
                    return false;
                using (var memory = new MemoryStream())
                {
                    stream.CopyTo(memory);
                    data = memory.ToArray();
                }
            }

            if (!OffReader.TryRead(data, out var off))
                return false;

            var name = Path.GetFileNameWithoutExtension(entry.Name);
            content = OffMeshBuilder.Build(off, string.IsNullOrEmpty(name) ? "mesh" : name);
            return true;
        }

        /// <inheritdoc/>
        public bool TryWrite(IFileSystemEntry entry, FileContainer content)
        {
            using (var memory = new MemoryStream())
            {
                if (!OffWriter.TryWrite(memory, content))
                    return false;
                using (var stream = entry.OpenWrite())
                {
                    memory.Position = 0;
                    memory.CopyTo(stream);
                }
            }
            return true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>A single file stored in an <see cref="IArchive"/>.</summary>
    public interface IArchiveEntry
    {
        /// <summary>Path inside the archive using forward slashes, e.g. "maps/e1m1.bsp".</summary>
        string FullName { get; }

        /// <summary>File name without directories.</summary>
        string Name { get; }

        /// <summary>Uncompressed size in bytes.</summary>
        long Length { get; }

        /// <summary>Opens a new readable stream over the entry contents.</summary>
        Stream Open();
    }

    /// <summary>Read-only archive (PAK, PK3/ZIP, ...) with an interface similar to System.IO.Compression.ZipArchive.</summary>
    public interface IArchive : IDisposable
    {
        /// <summary>File path or display name of the archive.</summary>
        string Name { get; }

        IReadOnlyList<IArchiveEntry> Entries { get; }

        /// <summary>Case-insensitive lookup. Both '/' and '\' are accepted as separators.</summary>
        IArchiveEntry? GetEntry(string path);
    }

    internal static class ArchiveUtils
    {
        public static string NormalizePath(string path)
        {
            path = path.Replace('\\', '/');
            while (path.StartsWith("./", StringComparison.Ordinal))
                path = path.Substring(2);
            return path.TrimStart('/');
        }

        public static string GetName(string fullName)
        {
            var i = fullName.LastIndexOf('/');
            return i < 0 ? fullName : fullName.Substring(i + 1);
        }
    }
}

using System;
using System.IO;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>
    /// Resolves paths that may point inside an archive, e.g. <c>C:\Quake\id1\pak0.pak\maps\e1m1.bsp</c>.
    /// </summary>
    public static class ArchivePath
    {
        public static bool IsArchiveExtension(string path)
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".pak", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".pk3", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".pk4", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
        }

        public static IArchive OpenArchive(string archivePath)
        {
            var ext = Path.GetExtension(archivePath);
            if (ext.Equals(".pak", StringComparison.OrdinalIgnoreCase))
                return PakArchive.Open(archivePath);
            return ZipArchiveAdapter.Open(archivePath);
        }

        /// <summary>
        /// Splits <paramref name="path"/> at the first existing archive file. Returns false when no archive is part of the path.
        /// </summary>
        public static bool TrySplit(string path, out string archivePath, out string innerPath)
        {
            archivePath = "";
            innerPath = "";
            var normalized = path.Replace('/', Path.DirectorySeparatorChar);
            var index = 0;
            while (index < normalized.Length)
            {
                var sep = normalized.IndexOf(Path.DirectorySeparatorChar, index);
                var end = sep < 0 ? normalized.Length : sep;
                var candidate = normalized.Substring(0, end);
                if (IsArchiveExtension(candidate) && File.Exists(candidate))
                {
                    archivePath = candidate;
                    innerPath = end < normalized.Length ? normalized.Substring(end + 1).Replace(Path.DirectorySeparatorChar, '/') : "";
                    return true;
                }
                if (sep < 0) break;
                index = sep + 1;
            }
            return false;
        }

        /// <summary>
        /// Returns an entry for the path. If an archive is part of the path the entry points inside it and
        /// the opened archive is returned through <paramref name="archive"/> (the caller owns it).
        /// </summary>
        public static IFileSystemEntry Resolve(string path, out IArchive? archive)
        {
            if (TrySplit(path, out var archivePath, out var inner) && inner.Length > 0)
            {
                archive = OpenArchive(archivePath);
                return new ArchiveFileSystemEntry(archive, inner);
            }
            archive = null;
            return new FileSystemEntry(path);
        }
    }
}

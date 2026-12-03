using System;
using System.Collections.Generic;
using System.IO;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>
    /// Resolves paths that may point inside an archive, e.g. <c>C:\Quake\id1\pak0.pak\maps\e1m1.bsp</c>.
    /// </summary>
    public static class ArchivePath
    {
        private static readonly Dictionary<string, Func<string, IArchive?>> _registered = new Dictionary<string, Func<string, IArchive?>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Teaches the class another archive format, for example the WAD files of Doom. <paramref name="tryOpen"/> gets the path of a file with the extension and returns
        /// the archive, or null when the file is not one (a .wad file can also be a Half-Life texture file); such a file is then handled as a plain file.
        /// </summary>
        public static void RegisterArchiveFormat(string extension, Func<string, IArchive?> tryOpen)
        {
            if (extension == null) throw new ArgumentNullException(nameof(extension));
            if (tryOpen == null) throw new ArgumentNullException(nameof(tryOpen));
            lock (_registered)
                _registered[extension] = tryOpen;
        }

        private static Func<string, IArchive?>? FindRegistered(string path)
        {
            lock (_registered)
                return _registered.TryGetValue(Path.GetExtension(path), out var opener) ? opener : null;
        }

        public static bool IsArchiveExtension(string path)
        {
            var ext = Path.GetExtension(path);
            return ext.Equals(".pak", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".pk3", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".pk4", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".vpk", StringComparison.OrdinalIgnoreCase)
                || FindRegistered(path) != null;
        }

        /// <summary>True when the path is an existing file that can be opened with <see cref="OpenArchive"/>. For the registered formats the file is checked.</summary>
        public static bool IsArchiveFile(string path)
        {
            if (!IsArchiveExtension(path) || !File.Exists(path)) return false;
            var opener = FindRegistered(path);
            if (opener == null) return true;
            using var archive = opener(path);
            return archive != null;
        }

        public static IArchive OpenArchive(string archivePath)
        {
            var registered = FindRegistered(archivePath);
            if (registered != null)
                return registered(archivePath) ?? throw new InvalidDataException($"{archivePath} is not a supported archive.");

            var ext = Path.GetExtension(archivePath);
            if (ext.Equals(".pak", StringComparison.OrdinalIgnoreCase))
                return PakArchive.Open(archivePath);
            if (ext.Equals(".vpk", StringComparison.OrdinalIgnoreCase))
                return VpkArchive.Open(archivePath);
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

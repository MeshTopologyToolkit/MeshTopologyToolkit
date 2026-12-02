using System;
using System.Collections.Generic;
using System.IO;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>Read-only <see cref="IFileSystemEntry"/> that points at a path inside an <see cref="IArchive"/>.</summary>
    public class ArchiveFileSystemEntry : IFileSystemEntry
    {
        public ArchiveFileSystemEntry(IArchive archive, string path)
        {
            Archive = archive ?? throw new ArgumentNullException(nameof(archive));
            FullName = ArchiveUtils.NormalizePath(path);
        }

        public IArchive Archive { get; }

        /// <summary>Path inside the archive, forward slashes.</summary>
        public string FullName { get; }

        public bool Exists => Archive.GetEntry(FullName) != null;

        public string Name => ArchiveUtils.GetName(FullName);

        public IFileSystemEntry GetNeigbourEntry(string fileName)
        {
            return new ArchiveFileSystemEntry(Archive, ResolveRelative(FullName, fileName));
        }

        public Stream? OpenRead() => Archive.GetEntry(FullName)?.Open();

        public Stream OpenWrite() => throw new NotSupportedException("Archives are read-only.");

        public override string ToString() => Archive.Name + ":" + FullName;

        /// <summary>Resolves <paramref name="relative"/> against the directory of <paramref name="basePath"/>, handling "." and "..".</summary>
        internal static string ResolveRelative(string basePath, string relative)
        {
            relative = relative.Replace('\\', '/');
            var parts = new List<string>();
            if (!relative.StartsWith("/", StringComparison.Ordinal))
            {
                var dirEnd = basePath.LastIndexOf('/');
                if (dirEnd > 0)
                    parts.AddRange(basePath.Substring(0, dirEnd).Split('/'));
            }
            foreach (var part in relative.Split('/'))
            {
                if (part.Length == 0 || part == ".") continue;
                if (part == "..") { if (parts.Count > 0) parts.RemoveAt(parts.Count - 1); }
                else parts.Add(part);
            }
            return string.Join("/", parts);
        }
    }
}

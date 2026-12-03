using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>
    /// Ordered set of mounts (directories and archives) resolved like a Quake search path:
    /// later mounts override earlier ones.
    /// </summary>
    public sealed class SearchPathFileSystem : IDisposable
    {
        private abstract class Mount
        {
            public abstract IFileSystemEntry? Find(string path);
            public abstract IEnumerable<IFileSystemEntry> FindAll(string extension);
            public abstract IEnumerable<IFileSystemEntry> FindInDirectory(string directory, string extension);
        }

        private sealed class DirMount : Mount
        {
            private readonly string _dir;
            public DirMount(string dir) { _dir = dir; }
            public override IFileSystemEntry? Find(string path)
            {
                var full = Path.Combine(_dir, path.Replace('/', Path.DirectorySeparatorChar));
                return File.Exists(full) ? new FileSystemEntry(full) : null;
            }
            public override IEnumerable<IFileSystemEntry> FindAll(string extension)
                => Directory.Exists(_dir)
                    ? Directory.EnumerateFiles(_dir, "*" + extension).Select(f => (IFileSystemEntry)new FileSystemEntry(f))
                    : Enumerable.Empty<IFileSystemEntry>();
            public override IEnumerable<IFileSystemEntry> FindInDirectory(string directory, string extension)
            {
                var dir = Path.Combine(_dir, directory.Replace('/', Path.DirectorySeparatorChar));
                return Directory.Exists(dir)
                    ? Directory.EnumerateFiles(dir, "*" + extension).Select(f => (IFileSystemEntry)new FileSystemEntry(f))
                    : Enumerable.Empty<IFileSystemEntry>();
            }
        }

        private sealed class ArchiveMount : Mount
        {
            private readonly IArchive _archive;
            public ArchiveMount(IArchive archive) { _archive = archive; }
            public override IFileSystemEntry? Find(string path)
                => _archive.GetEntry(path) != null ? new ArchiveFileSystemEntry(_archive, path) : null;
            public override IEnumerable<IFileSystemEntry> FindAll(string extension)
                => _archive.Entries
                    .Where(e => e.FullName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .Select(e => (IFileSystemEntry)new ArchiveFileSystemEntry(_archive, e.FullName));
            public override IEnumerable<IFileSystemEntry> FindInDirectory(string directory, string extension)
            {
                var prefix = directory.Replace('\\', '/').Trim('/') + "/";
                return _archive.Entries
                    .Where(e => e.FullName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                                e.FullName.IndexOf('/', prefix.Length) < 0 &&
                                e.FullName.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
                    .Select(e => (IFileSystemEntry)new ArchiveFileSystemEntry(_archive, e.FullName));
            }
        }

        private sealed class NestedMount : Mount
        {
            private readonly SearchPathFileSystem _inner;
            public NestedMount(SearchPathFileSystem inner) { _inner = inner; }
            public override IFileSystemEntry? Find(string path) => _inner.Find(path);
            public override IEnumerable<IFileSystemEntry> FindAll(string extension) => _inner.FindAllByExtension(extension);
            public override IEnumerable<IFileSystemEntry> FindInDirectory(string directory, string extension) => _inner.FindInDirectory(directory, extension);
        }

        private readonly List<Mount> _mounts = new List<Mount>();
        private readonly List<IArchive> _owned = new List<IArchive>();

        /// <summary>Adds a mount that overrides everything mounted before it.</summary>
        public void MountDirectory(string directory) => _mounts.Add(new DirMount(directory));

        /// <summary>Adds an archive mount that overrides everything mounted before it.</summary>
        public void MountArchive(IArchive archive, bool takeOwnership = false)
        {
            _mounts.Add(new ArchiveMount(archive));
            if (takeOwnership) _owned.Add(archive);
        }

        /// <summary>
        /// Mounts another search path as one mount that overrides everything mounted before it. The other search path stays owned by its creator
        /// (it must outlive this one); disposing this object does not dispose it.
        /// </summary>
        public void MountSearchPath(SearchPathFileSystem other)
        {
            if (other == null) throw new ArgumentNullException(nameof(other));
            _mounts.Add(new NestedMount(other));
        }

        /// <summary>Finds a file, searching the latest mount first. Returns null when missing.</summary>
        public IFileSystemEntry? Find(string path)
        {
            path = ArchiveUtils.NormalizePath(path);
            for (int i = _mounts.Count - 1; i >= 0; --i)
            {
                var entry = _mounts[i].Find(path);
                if (entry != null) return entry;
            }
            return null;
        }

        /// <summary>Enumerates files with the given extension (for example ".wad") in all mounts, latest mount first.</summary>
        public IEnumerable<IFileSystemEntry> FindAllByExtension(string extension)
        {
            for (int i = _mounts.Count - 1; i >= 0; --i)
            {
                foreach (var entry in _mounts[i].FindAll(extension))
                    yield return entry;
            }
        }

        /// <summary>Enumerates files with the given extension directly inside a folder (for example "scripts") in all mounts, latest mount first.</summary>
        public IEnumerable<IFileSystemEntry> FindInDirectory(string directory, string extension)
        {
            for (int i = _mounts.Count - 1; i >= 0; --i)
            {
                foreach (var entry in _mounts[i].FindInDirectory(directory, extension))
                    yield return entry;
            }
        }

        /// <summary>
        /// Mounts a game directory the way Quake does: pak0.pak, pak1.pak, ... (numeric order),
        /// then *.pk3 (alphabetical), then loose files.
        /// </summary>
        public static SearchPathFileSystem ForGameDirectory(string directory)
        {
            var fs = new SearchPathFileSystem();
            fs.AddGameDirectory(directory);
            return fs;
        }

        public void AddGameDirectory(string directory)
        {
            if (!Directory.Exists(directory)) return;

            var pakRegex = new Regex(@"^pak(\d+)\.pak$", RegexOptions.IgnoreCase);
            var paks = Directory.EnumerateFiles(directory, "*.pak")
                .Select(f => (file: f, match: pakRegex.Match(Path.GetFileName(f))))
                .Where(x => x.match.Success)
                .OrderBy(x => int.Parse(x.match.Groups[1].Value));
            foreach (var pak in paks)
            {
                try { MountArchive(PakArchive.Open(pak.file), true); } catch (InvalidDataException) { }
            }

            foreach (var pk3 in Directory.EnumerateFiles(directory, "*.pk3").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try { MountArchive(ZipArchiveAdapter.Open(pk3), true); } catch (InvalidDataException) { }
            }

            foreach (var vpk in Directory.EnumerateFiles(directory, "*_dir.vpk").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try { MountArchive(VpkArchive.Open(vpk), true); } catch (InvalidDataException) { }
            }

            MountDirectory(directory);
        }

        /// <summary>Opens a VPK ("name_dir.vpk" or "name.vpk" for a single file archive) and mounts it. Returns false when the file is missing or not a VPK.</summary>
        public bool MountVpk(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                MountArchive(VpkArchive.Open(path), true);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        public void Dispose()
        {
            foreach (var a in _owned) a.Dispose();
            _owned.Clear();
            _mounts.Clear();
        }
    }
}

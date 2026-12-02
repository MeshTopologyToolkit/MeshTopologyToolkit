using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>Adapts a ZIP file (PK3, PK4, KPF, ZIP) to <see cref="IArchive"/>.</summary>
    public sealed class ZipArchiveAdapter : IArchive
    {
        private readonly ZipArchive _zip;
        private readonly object _lock = new object();
        private readonly List<IArchiveEntry> _entries = new List<IArchiveEntry>();
        private readonly Dictionary<string, IArchiveEntry> _byName = new Dictionary<string, IArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        public ZipArchiveAdapter(Stream stream, bool leaveOpen = false, string name = "zip")
        {
            Name = name;
            _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen);
            foreach (var e in _zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)))
            {
                var entry = new Entry(this, e);
                _entries.Add(entry);
                _byName[entry.FullName] = entry;
            }
        }

        public static ZipArchiveAdapter Open(string path)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            try
            {
                return new ZipArchiveAdapter(stream, false, path);
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }

        public string Name { get; }

        public IReadOnlyList<IArchiveEntry> Entries => _entries;

        public IArchiveEntry? GetEntry(string path)
        {
            _byName.TryGetValue(ArchiveUtils.NormalizePath(path), out var entry);
            return entry;
        }

        public void Dispose() => _zip.Dispose();

        public override string ToString() => Name;

        private sealed class Entry : IArchiveEntry
        {
            private readonly ZipArchiveAdapter _owner;
            private readonly ZipArchiveEntry _entry;

            public Entry(ZipArchiveAdapter owner, ZipArchiveEntry entry)
            {
                _owner = owner;
                _entry = entry;
                FullName = ArchiveUtils.NormalizePath(entry.FullName);
                Name = ArchiveUtils.GetName(FullName);
            }

            public string FullName { get; }
            public string Name { get; }
            public long Length => _entry.Length;

            // ZipArchive is not thread safe and entry streams are not seekable: buffer to memory.
            public Stream Open()
            {
                var ms = new MemoryStream((int)Math.Min(_entry.Length, int.MaxValue));
                lock (_owner._lock)
                {
                    using (var s = _entry.Open())
                        s.CopyTo(ms);
                }
                ms.Position = 0;
                return ms;
            }

            public override string ToString() => FullName;
        }
    }
}

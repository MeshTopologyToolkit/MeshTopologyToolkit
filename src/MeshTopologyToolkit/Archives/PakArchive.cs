using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>
    /// Reader for Quake / Quake II PAK archives ("PACK", 64-byte directory entries)
    /// and SiN "SPAK" archives (128-byte directory entries). Files are stored uncompressed.
    /// </summary>
    public sealed class PakArchive : IArchive
    {
        private readonly Stream _stream;
        private readonly bool _leaveOpen;
        private readonly object _lock = new object();
        private readonly List<IArchiveEntry> _entries = new List<IArchiveEntry>();
        private readonly Dictionary<string, IArchiveEntry> _byName = new Dictionary<string, IArchiveEntry>(StringComparer.OrdinalIgnoreCase);

        public PakArchive(Stream stream, bool leaveOpen = false, string name = "pak")
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
            _leaveOpen = leaveOpen;
            Name = name;

            var header = new byte[12];
            _stream.Position = 0;
            if (_stream.Read(header, 0, 12) != 12)
                throw new InvalidDataException("PAK file is too short.");

            var ident = Encoding.ASCII.GetString(header, 0, 4);
            int entrySize, nameSize;
            if (ident == "PACK") { entrySize = 64; nameSize = 56; }
            else if (ident == "SPAK") { entrySize = 128; nameSize = 120; }
            else throw new InvalidDataException($"Not a PAK file (ident '{ident}').");

            var dirOfs = BitConverter.ToInt32(header, 4);
            var dirLen = BitConverter.ToInt32(header, 8);
            if (dirOfs < 12 || dirLen < 0 || dirLen % entrySize != 0 || dirOfs + (long)dirLen > _stream.Length)
                throw new InvalidDataException("PAK directory is out of range.");

            var dir = new byte[dirLen];
            _stream.Position = dirOfs;
            ReadExactly(_stream, dir);

            for (int i = 0; i < dirLen / entrySize; ++i)
            {
                var o = i * entrySize;
                var len = 0;
                while (len < nameSize && dir[o + len] != 0) ++len;
                var fullName = ArchiveUtils.NormalizePath(Encoding.ASCII.GetString(dir, o, len));
                var pos = BitConverter.ToInt32(dir, o + nameSize);
                var size = BitConverter.ToInt32(dir, o + nameSize + 4);
                if (pos < 0 || size < 0 || pos + (long)size > _stream.Length)
                    continue; // corrupt entry; ignore
                var entry = new Entry(this, fullName, pos, size);
                _entries.Add(entry);
                _byName[fullName] = entry; // later entries override earlier ones
            }
        }

        public static PakArchive Open(string path)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            try
            {
                return new PakArchive(stream, false, path);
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

        public void Dispose()
        {
            if (!_leaveOpen)
                _stream.Dispose();
        }

        public override string ToString() => Name;

        private static void ReadExactly(Stream stream, byte[] buffer)
        {
            int read = 0;
            while (read < buffer.Length)
            {
                var n = stream.Read(buffer, read, buffer.Length - read);
                if (n <= 0) throw new EndOfStreamException();
                read += n;
            }
        }

        private sealed class Entry : IArchiveEntry
        {
            private readonly PakArchive _owner;
            private readonly long _offset;

            public Entry(PakArchive owner, string fullName, long offset, long length)
            {
                _owner = owner;
                FullName = fullName;
                Name = ArchiveUtils.GetName(fullName);
                _offset = offset;
                Length = length;
            }

            public string FullName { get; }
            public string Name { get; }
            public long Length { get; }

            public Stream Open() => new SubStream(_owner._stream, _owner._lock, _offset, Length);

            public override string ToString() => FullName;
        }
    }
}

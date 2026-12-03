using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeshTopologyToolkit.Archives
{
    /// <summary>
    /// Reader for Valve VPK archives (versions 1 and 2): a "_dir.vpk" directory plus numbered "_000.vpk" data files.
    /// Files are stored uncompressed.
    /// </summary>
    public sealed class VpkArchive : IArchive
    {
        private const uint Signature = 0x55AA1234;
        private const int DirectoryArchive = 0x7FFF;

        private readonly Stream _dirStream;
        private readonly string? _basePath;
        private readonly object _lock = new object();
        private readonly Dictionary<int, FileStream> _dataFiles = new Dictionary<int, FileStream>();
        private readonly List<IArchiveEntry> _entries = new List<IArchiveEntry>();
        private readonly Dictionary<string, IArchiveEntry> _byName = new Dictionary<string, IArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        private readonly long _dataSectionStart;

        /// <param name="stream">The directory file stream.</param>
        /// <param name="basePath">Path of the "_dir.vpk" file, used to find the numbered data files. May be null when every file is stored in the directory.</param>
        public VpkArchive(Stream stream, string? basePath = null, string name = "vpk")
        {
            _dirStream = stream ?? throw new ArgumentNullException(nameof(stream));
            _basePath = basePath;
            Name = name;

            var header = new byte[12];
            _dirStream.Position = 0;
            if (_dirStream.Read(header, 0, 12) != 12 || BitConverter.ToUInt32(header, 0) != Signature)
                throw new InvalidDataException("Not a VPK file.");
            var version = BitConverter.ToUInt32(header, 4);
            var treeSize = BitConverter.ToUInt32(header, 8);
            if (version != 1 && version != 2)
                throw new InvalidDataException($"Unsupported VPK version {version}.");
            var headerSize = version == 1 ? 12 : 28;
            _dataSectionStart = headerSize + (long)treeSize;
            if (_dataSectionStart > _dirStream.Length)
                throw new InvalidDataException("VPK tree is out of range.");

            var tree = new byte[treeSize];
            _dirStream.Position = headerSize;
            ReadExactly(_dirStream, tree);
            ParseTree(tree);
        }

        public static VpkArchive Open(string path)
        {
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            try
            {
                return new VpkArchive(stream, path, path);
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
            _dirStream.Dispose();
            lock (_lock)
            {
                foreach (var file in _dataFiles.Values) file.Dispose();
                _dataFiles.Clear();
            }
        }

        public override string ToString() => Name;

        private void ParseTree(byte[] tree)
        {
            var pos = 0;
            while (true)
            {
                var extension = ReadString(tree, ref pos);
                if (extension.Length == 0) break;
                while (true)
                {
                    var directory = ReadString(tree, ref pos);
                    if (directory.Length == 0) break;
                    while (true)
                    {
                        var file = ReadString(tree, ref pos);
                        if (file.Length == 0) break;
                        if (pos + 18 > tree.Length) throw new InvalidDataException("VPK tree is truncated.");

                        var preloadBytes = BitConverter.ToUInt16(tree, pos + 4);
                        var archiveIndex = BitConverter.ToUInt16(tree, pos + 6);
                        var offset = BitConverter.ToUInt32(tree, pos + 8);
                        var length = BitConverter.ToUInt32(tree, pos + 12);
                        pos += 18;
                        if (pos + preloadBytes > tree.Length) throw new InvalidDataException("VPK preload data is truncated.");
                        var preloadOffset = pos;
                        pos += preloadBytes;

                        var path = directory == " " ? "" : directory + "/";
                        var fullName = ArchiveUtils.NormalizePath(path + file + (extension == " " ? "" : "." + extension));
                        var entry = new Entry(this, fullName, tree, preloadOffset, preloadBytes, archiveIndex, offset, length);
                        _entries.Add(entry);
                        _byName[fullName] = entry;
                    }
                }
            }
        }

        private static string ReadString(byte[] data, ref int pos)
        {
            var start = pos;
            while (pos < data.Length && data[pos] != 0) ++pos;
            if (pos >= data.Length) throw new InvalidDataException("VPK tree is truncated.");
            var text = Encoding.UTF8.GetString(data, start, pos - start);
            ++pos; // terminator
            return text;
        }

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

        private Stream OpenData(int archiveIndex, long offset, long length)
        {
            if (length == 0) return new MemoryStream(new byte[0], false);
            if (archiveIndex == DirectoryArchive)
                return new SubStream(_dirStream, _lock, _dataSectionStart + offset, length);

            FileStream file;
            lock (_lock)
            {
                if (!_dataFiles.TryGetValue(archiveIndex, out file!))
                {
                    if (_basePath == null || !_basePath.EndsWith("_dir.vpk", StringComparison.OrdinalIgnoreCase))
                        throw new FileNotFoundException($"VPK data file {archiveIndex} cannot be located.");
                    // "name_dir.vpk" -> "name_000.vpk": keep the underscore.
                    var path = _basePath.Substring(0, _basePath.Length - "dir.vpk".Length) + archiveIndex.ToString("D3") + ".vpk";
                    file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    _dataFiles[archiveIndex] = file;
                }
            }
            return new SubStream(file, _lock, offset, length);
        }

        private sealed class Entry : IArchiveEntry
        {
            private readonly VpkArchive _owner;
            private readonly byte[] _preload;
            private readonly int _archiveIndex;
            private readonly uint _offset;
            private readonly uint _dataLength;

            public Entry(VpkArchive owner, string fullName, byte[] tree, int preloadOffset, int preloadLength, int archiveIndex, uint offset, uint length)
            {
                _owner = owner;
                FullName = fullName;
                Name = ArchiveUtils.GetName(fullName);
                _preload = new byte[preloadLength];
                Buffer.BlockCopy(tree, preloadOffset, _preload, 0, preloadLength);
                _archiveIndex = archiveIndex;
                _offset = offset;
                _dataLength = length;
                Length = preloadLength + (long)length;
            }

            public string FullName { get; }
            public string Name { get; }
            public long Length { get; }

            public Stream Open()
            {
                // Preload bytes come first; the common case (no preload) is a window over the data file.
                if (_preload.Length == 0)
                    return _owner.OpenData(_archiveIndex, _offset, _dataLength);

                var ms = new MemoryStream((int)Length);
                ms.Write(_preload, 0, _preload.Length);
                using (var data = _owner.OpenData(_archiveIndex, _offset, _dataLength))
                    data.CopyTo(ms);
                ms.Position = 0;
                return ms;
            }

            public override string ToString() => FullName;
        }
    }
}

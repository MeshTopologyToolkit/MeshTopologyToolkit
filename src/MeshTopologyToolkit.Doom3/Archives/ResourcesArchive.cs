using System.Text;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// A Doom 3 BFG Edition ".resources" container. The file starts with the magic 0xD000000D, the offset and the size of the table of contents
/// (big endian). The table holds the number of files, then for every file the length of its name (little endian), the name, and the offset
/// and size of its data (big endian).
/// </summary>
public sealed class ResourcesArchive : IArchive
{
    private const uint Magic = 0xD000000D;

    private readonly Stream _stream;
    private readonly bool _leaveOpen;
    private readonly object _sync = new object();
    private readonly List<IArchiveEntry> _entries = new List<IArchiveEntry>();
    private readonly Dictionary<string, IArchiveEntry> _byName = new Dictionary<string, IArchiveEntry>(StringComparer.OrdinalIgnoreCase);

    public ResourcesArchive(Stream stream, string name = "resources", bool leaveOpen = false)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _leaveOpen = leaveOpen;
        Name = name;
        ReadTable();
    }

    public string Name { get; }

    public IReadOnlyList<IArchiveEntry> Entries => _entries;

    public IArchiveEntry? GetEntry(string path)
    {
        _byName.TryGetValue(path.Replace('\\', '/').TrimStart('/'), out var entry);
        return entry;
    }

    public void Dispose()
    {
        if (!_leaveOpen) _stream.Dispose();
    }

    /// <summary>Opens a ".resources" file; null when the file is not one.</summary>
    public static IArchive? TryOpenFile(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        try
        {
            if (!HasHeader(stream)) { stream.Dispose(); return null; }
            return new ResourcesArchive(stream, path);
        }
        catch (Exception e) when (e is InvalidDataException || e is IOException || e is EndOfStreamException)
        {
            stream.Dispose();
            return null;
        }
    }

    /// <summary>Makes <see cref="ArchivePath"/> treat .resources files as archives.</summary>
    public static void Register() => ArchivePath.RegisterArchiveFormat(".resources", TryOpenFile);

    private static bool HasHeader(Stream stream)
    {
        var header = new byte[4];
        stream.Position = 0;
        return stream.Read(header, 0, 4) == 4 && ReadBigUInt32(header, 0) == Magic;
    }

    private static uint ReadBigUInt32(byte[] data, int offset)
        => (uint)(data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3]);

    private void ReadTable()
    {
        var header = new byte[12];
        _stream.Position = 0;
        ReadExactly(header, 12);
        if (ReadBigUInt32(header, 0) != Magic) throw new InvalidDataException("Not a Doom 3 BFG resource file.");
        var tableOffset = ReadBigUInt32(header, 4);
        var tableSize = ReadBigUInt32(header, 8);
        if (tableOffset >= _stream.Length || tableOffset + (long)tableSize > _stream.Length) throw new InvalidDataException("Invalid resource table.");

        _stream.Position = tableOffset;
        var table = new byte[tableSize];
        ReadExactly(table, table.Length);
        var pos = 0;
        var count = checked((int)ReadBig(table, ref pos));
        for (int i = 0; i < count; ++i)
        {
            if (pos + 4 > table.Length) throw new InvalidDataException("Truncated resource table.");
            var nameLength = BitConverter.ToInt32(table, pos);
            pos += 4;
            if (nameLength < 0 || pos + nameLength + 8 > table.Length) throw new InvalidDataException("Truncated resource table.");
            var name = Encoding.ASCII.GetString(table, pos, nameLength).Replace('\\', '/');
            pos += nameLength;
            var offset = ReadBig(table, ref pos);
            var size = ReadBig(table, ref pos);
            if (offset + (long)size > _stream.Length) continue;
            var entry = new Entry(this, name, offset, size);
            _entries.Add(entry);
            _byName[name] = entry;
        }
    }

    private static uint ReadBig(byte[] data, ref int pos)
    {
        if (pos + 4 > data.Length) throw new InvalidDataException("Truncated resource table.");
        var value = ReadBigUInt32(data, pos);
        pos += 4;
        return value;
    }

    private void ReadExactly(byte[] buffer, int count)
    {
        var read = 0;
        while (read < count)
        {
            var n = _stream.Read(buffer, read, count - read);
            if (n <= 0) throw new EndOfStreamException();
            read += n;
        }
    }

    private sealed class Entry : IArchiveEntry
    {
        private readonly ResourcesArchive _owner;
        private readonly long _offset;

        public Entry(ResourcesArchive owner, string fullName, long offset, long length)
        {
            _owner = owner;
            FullName = fullName;
            Name = fullName.Substring(fullName.LastIndexOf('/') + 1);
            _offset = offset;
            Length = length;
        }

        public string FullName { get; }

        public string Name { get; }

        public long Length { get; }

        public Stream Open() => new WindowStream(_owner._stream, _owner._sync, _offset, Length);
    }
}

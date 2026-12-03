using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom;

/// <summary>
/// A WAD seen as an archive: every map is an entry "maps/E1M1.wad" that holds the map as a stand-alone PWAD (see <see cref="DoomWad.ExtractMap"/>).
/// That lets everything that opens files from game archives (a file picker, <see cref="ArchivePath"/>) open a single map of a WAD.
/// </summary>
public sealed class DoomWadArchive : IArchive
{
    private readonly List<IArchiveEntry> _entries = new List<IArchiveEntry>();
    private readonly Dictionary<string, IArchiveEntry> _byName = new Dictionary<string, IArchiveEntry>(StringComparer.OrdinalIgnoreCase);

    public DoomWadArchive(DoomWad wad, string name)
    {
        Wad = wad ?? throw new ArgumentNullException(nameof(wad));
        Name = name;
        foreach (var map in wad.MapNames)
        {
            var entry = new Entry(this, "maps/" + map + ".wad", map);
            _entries.Add(entry);
            _byName[entry.FullName] = entry;
        }
    }

    public DoomWad Wad { get; }

    public string Name { get; }

    public IReadOnlyList<IArchiveEntry> Entries => _entries;

    public IArchiveEntry? GetEntry(string path)
    {
        _byName.TryGetValue(path.Replace('\\', '/').TrimStart('/'), out var entry);
        return entry;
    }

    public void Dispose()
    {
    }

    /// <summary>
    /// Opens a WAD file as an archive; null when the file is not a Doom or Hexen WAD (Half-Life and Quake WAD files hold textures, not maps).
    /// This is the function <see cref="Register"/> hands to <see cref="ArchivePath"/>.
    /// </summary>
    public static IArchive? TryOpenFile(string path)
    {
        byte[] data;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            var header = new byte[12];
            if (stream.Read(header, 0, 12) != 12 || !DoomWad.HasDoomHeader(header)) return null;
            stream.Position = 0;
            using var ms = new MemoryStream((int)stream.Length);
            stream.CopyTo(ms);
            data = ms.ToArray();
        }
        return DoomWad.TryLoad(data, Path.GetFileName(path), out var wad) ? new DoomWadArchive(wad, path) : null;
    }

    /// <summary>Makes <see cref="ArchivePath"/> treat .wad files as archives of maps (and leave other .wad files alone).</summary>
    public static void Register() => ArchivePath.RegisterArchiveFormat(".wad", TryOpenFile);

    private sealed class Entry : IArchiveEntry
    {
        private readonly DoomWadArchive _owner;
        private readonly string _map;

        public Entry(DoomWadArchive owner, string fullName, string map)
        {
            _owner = owner;
            FullName = fullName;
            Name = map + ".wad";
            _map = map;
            var lumps = owner.Wad.GetMapLumps(map)!;
            Length = 12 + 16 * (1 + lumps.Lumps.Count + lumps.GlLumps.Count) + lumps.Lumps.Sum(l => (long)l.Size) + lumps.GlLumps.Sum(l => (long)l.Size);
        }

        public string FullName { get; }

        public string Name { get; }

        public long Length { get; }

        public Stream Open() => new MemoryStream(_owner.Wad.ExtractMap(_map) ?? Array.Empty<byte>());
    }
}

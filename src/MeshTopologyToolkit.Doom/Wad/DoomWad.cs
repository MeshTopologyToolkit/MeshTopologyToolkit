using System.Text;

namespace MeshTopologyToolkit.Doom;

/// <summary>A directory entry of a WAD file.</summary>
public sealed class DoomWadLump
{
    internal DoomWadLump(int index, string name, int offset, int size)
    {
        Index = index;
        Name = name;
        Offset = offset;
        Size = size;
    }

    public int Index { get; }

    /// <summary>The lump name, upper case, at most 8 characters.</summary>
    public string Name { get; }

    public int Offset { get; }

    public int Size { get; }

    public override string ToString() => Name;
}

/// <summary>The lumps that make up one map: the marker lump followed by THINGS, LINEDEFS, ..., and the optional GL node lumps.</summary>
public sealed class DoomMapLumps
{
    internal DoomMapLumps(string name, DoomWadLump marker, IReadOnlyList<DoomWadLump> lumps, IReadOnlyList<DoomWadLump> glLumps)
    {
        Name = name;
        Marker = marker;
        Lumps = lumps;
        GlLumps = glLumps;
    }

    public string Name { get; }

    public DoomWadLump Marker { get; }

    /// <summary>The lumps after the marker (THINGS, LINEDEFS, SIDEDEFS, VERTEXES, SEGS, SSECTORS, NODES, SECTORS, REJECT, BLOCKMAP, BEHAVIOR, SCRIPTS).</summary>
    public IReadOnlyList<DoomWadLump> Lumps { get; }

    /// <summary>The lumps of the GL nodes (GL_MAPxx, GL_VERT, ...). Empty when the map has none. They are carried along when a map is extracted but not used to build the geometry.</summary>
    public IReadOnlyList<DoomWadLump> GlLumps { get; }

    /// <summary>Hexen maps have a BEHAVIOR lump and use the longer THINGS and LINEDEFS records.</summary>
    public bool IsHexen => Lumps.Any(l => l.Name == "BEHAVIOR");

    public DoomWadLump? Find(string lumpName) => Lumps.FirstOrDefault(l => l.Name == lumpName);
}

/// <summary>
/// A WAD file (IWAD or PWAD): a header, the lump data and a directory of 16 byte entries.
/// Besides reading lumps it finds the maps in the file and can write a single map as a stand-alone PWAD.
/// </summary>
public sealed class DoomWad
{
    private static readonly string[] MapLumpNames =
    {
        "THINGS", "LINEDEFS", "SIDEDEFS", "VERTEXES", "SEGS", "SSECTORS", "NODES", "SECTORS", "REJECT", "BLOCKMAP", "BEHAVIOR", "SCRIPTS",
    };

    private static readonly string[] GlLumpNames = { "GL_VERT", "GL_SEGS", "GL_SSECT", "GL_NODES", "GL_PVS" };

    private readonly byte[] _data;
    private readonly List<DoomWadLump> _lumps = new List<DoomWadLump>();
    private readonly Dictionary<string, DoomWadLump> _byName = new Dictionary<string, DoomWadLump>(StringComparer.OrdinalIgnoreCase);

    private DoomWad(byte[] data, string name, bool isIwad)
    {
        _data = data;
        Name = name;
        IsIwad = isIwad;
    }

    /// <summary>File name, for messages.</summary>
    public string Name { get; }

    /// <summary>True for an IWAD (the game data), false for a PWAD (a patch to it).</summary>
    public bool IsIwad { get; }

    public IReadOnlyList<DoomWadLump> Lumps => _lumps;

    /// <summary>True when the first four bytes are "IWAD" or "PWAD". Half-Life and Quake WADs ("WAD3", "WAD2") are not Doom WADs.</summary>
    public static bool HasDoomHeader(byte[] data)
        => data.Length >= 12 && data[1] == 'W' && data[2] == 'A' && data[3] == 'D' && (data[0] == 'I' || data[0] == 'P');

    public static bool TryLoad(byte[] data, string name, out DoomWad wad)
    {
        wad = null!;
        if (!HasDoomHeader(data)) return false;
        var count = BitConverter.ToInt32(data, 4);
        var dirOfs = BitConverter.ToInt32(data, 8);
        if (count < 0 || dirOfs < 12 || dirOfs + (long)count * 16 > data.Length) return false;

        var result = new DoomWad(data, name, data[0] == 'I');
        for (int i = 0; i < count; ++i)
        {
            var o = dirOfs + i * 16;
            var pos = BitConverter.ToInt32(data, o);
            var size = BitConverter.ToInt32(data, o + 4);
            var len = 0;
            while (len < 8 && data[o + 8 + len] != 0) ++len;
            var lumpName = Encoding.ASCII.GetString(data, o + 8, len).ToUpperInvariant();
            if (size < 0 || pos < 0 || pos + (long)size > data.Length)
            {
                // Marker lumps have size 0 and may carry any position; anything else that points outside the file is corrupt.
                if (size != 0) continue;
                pos = 0;
            }
            var lump = new DoomWadLump(result._lumps.Count, lumpName, pos, size);
            result._lumps.Add(lump);
            result._byName[lumpName] = lump; // the last lump of a name wins
        }
        wad = result;
        return true;
    }

    public static bool TryOpen(IFileSystemEntry entry, out DoomWad wad)
    {
        wad = null!;
        using var stream = entry.OpenRead();
        if (stream == null) return false;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return TryLoad(ms.ToArray(), entry.Name, out wad);
    }

    public byte[] ReadLump(DoomWadLump lump)
    {
        var bytes = new byte[lump.Size];
        Buffer.BlockCopy(_data, lump.Offset, bytes, 0, lump.Size);
        return bytes;
    }

    /// <summary>The bytes of the lump without copying them.</summary>
    public ReadOnlySpan<byte> GetLumpSpan(DoomWadLump lump) => new ReadOnlySpan<byte>(_data, lump.Offset, lump.Size);

    /// <summary>The last lump with the name (the engine rule), or null.</summary>
    public DoomWadLump? FindLump(string name) => _byName.TryGetValue(name, out var lump) ? lump : null;

    /// <summary>The lumps strictly between the lump <paramref name="start"/> and the next lump named <paramref name="end"/>, in file order.</summary>
    public IEnumerable<DoomWadLump> GetLumpsBetween(string start, string end)
    {
        var inside = false;
        foreach (var lump in _lumps)
        {
            if (!inside)
            {
                inside = lump.Name == start;
                continue;
            }
            if (lump.Name == end)
            {
                inside = false;
                continue;
            }
            yield return lump;
        }
    }

    /// <summary>The names of the maps in file order. A map is a marker lump that is followed by a THINGS lump.</summary>
    public IReadOnlyList<string> MapNames
    {
        get
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < _lumps.Count; ++i)
            {
                if (_lumps[i + 1].Name == "THINGS" && _lumps[i].Name != "THINGS" && seen.Add(_lumps[i].Name))
                    names.Add(_lumps[i].Name);
            }
            return names;
        }
    }

    /// <summary>The lumps of the map (the last one when a name is used twice), or null.</summary>
    public DoomMapLumps? GetMapLumps(string mapName)
    {
        mapName = mapName.ToUpperInvariant();
        for (int i = _lumps.Count - 2; i >= 0; --i)
        {
            if (_lumps[i].Name != mapName || _lumps[i + 1].Name != "THINGS") continue;

            var lumps = new List<DoomWadLump>();
            var next = i + 1;
            while (next < _lumps.Count && Array.IndexOf(MapLumpNames, _lumps[next].Name) >= 0)
                lumps.Add(_lumps[next++]);

            var gl = new List<DoomWadLump>();
            if (next < _lumps.Count && _lumps[next].Name == "GL_" + mapName)
            {
                gl.Add(_lumps[next++]);
                while (next < _lumps.Count && Array.IndexOf(GlLumpNames, _lumps[next].Name) >= 0)
                    gl.Add(_lumps[next++]);
            }
            return new DoomMapLumps(mapName, _lumps[i], lumps, gl);
        }
        return null;
    }

    /// <summary>A stand-alone PWAD that holds just the lumps of the map (and its GL nodes). Null when there is no such map.</summary>
    public byte[]? ExtractMap(string mapName)
    {
        using var ms = new MemoryStream();
        return WriteMap(mapName, ms) ? ms.ToArray() : null;
    }

    /// <summary>Writes the map as a PWAD to the stream, see <see cref="ExtractMap"/>.</summary>
    public bool WriteMap(string mapName, Stream destination)
    {
        var map = GetMapLumps(mapName);
        if (map == null) return false;

        var all = new List<DoomWadLump> { map.Marker };
        all.AddRange(map.Lumps);
        all.AddRange(map.GlLumps);

        using var writer = new BinaryWriter(destination, Encoding.ASCII, true);
        var offset = 12;
        foreach (var lump in all) offset += lump.Size;

        writer.Write(Encoding.ASCII.GetBytes("PWAD"));
        writer.Write(all.Count);
        writer.Write(offset); // the directory goes after the data
        foreach (var lump in all)
            writer.Write(_data, lump.Offset, lump.Size);

        var pos = 12;
        foreach (var lump in all)
        {
            writer.Write(lump.Size == 0 ? 0 : pos);
            writer.Write(lump.Size);
            var name = new byte[8];
            Encoding.ASCII.GetBytes(lump.Name, 0, Math.Min(8, lump.Name.Length), name, 0);
            writer.Write(name);
            pos += lump.Size;
        }
        writer.Flush();
        return true;
    }
}

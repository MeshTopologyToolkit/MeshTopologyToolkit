using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Resolves the textures a BSP refers to (by id) into RGBA pixels.</summary>
internal interface IBspTextureSource
{
    string GetName(int id);

    /// <summary>Size used to normalise texture coordinates (texel units to 0..1).</summary>
    bool TryGetSize(int id, out int width, out int height);

    /// <summary>Decodes the texture. <paramref name="alphaTested"/> is true when palette index 255 (or equivalent) is cut out.</summary>
    bool TryDecode(int id, out int width, out int height, out Color32[] pixels, out bool alphaTested);

    /// <summary>
    /// The pixels of the texture that are drawn at full brightness (Quake palette entries 224 to 254), black elsewhere. Only after a successful <see cref="TryDecode"/>;
    /// false when the texture has none (and always false where the format has no such thing).
    /// </summary>
    bool TryGetFullbright(int id, out int width, out int height, out Color32[] pixels);
}

/// <summary>Quake 1 / Half-Life: palettized miptex embedded in the BSP or stored in WAD files.</summary>
internal sealed class QuakeTextureSource : IBspTextureSource
{
    private readonly BspData _bsp;
    private readonly SearchPathFileSystem _search;
    private readonly List<WadFile> _wads = new List<WadFile>();
    private readonly Dictionary<int, (int width, int height, Color32[] pixels)> _fullbright = new Dictionary<int, (int, int, Color32[])>();
    private byte[]? _palette;
    private bool _wadsLoaded;

    public QuakeTextureSource(BspData bsp, SearchPathFileSystem search)
    {
        _bsp = bsp;
        _search = search;
        _palette = ReadPalette(search);
    }

    /// <summary>Reads the 768 byte Quake palette (gfx/palette.lmp) from the search path; null when it is missing.</summary>
    internal static byte[]? ReadPalette(SearchPathFileSystem search)
    {
        var entry = search.Find("gfx/palette.lmp");
        using var stream = entry?.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var data = ms.ToArray();
        if (data.Length < 768) return null;
        var palette = new byte[768];
        Buffer.BlockCopy(data, 0, palette, 0, 768);
        return palette;
    }

    public string GetName(int id)
    {
        if (!TryGetOffset(id, out var ofs)) return "missing";
        return MiptexDecoder.ReadName(_bsp.TextureLump, ofs);
    }

    private bool TryGetOffset(int id, out int ofs)
    {
        ofs = -1;
        if (id < 0 || id >= _bsp.MipTexOffsets.Length) return false;
        ofs = _bsp.MipTexOffsets[id];
        return ofs >= 0 && ofs + MiptexDecoder.MipTexHeaderSize <= _bsp.TextureLump.Length;
    }

    public bool TryGetSize(int id, out int width, out int height)
    {
        width = height = 64;
        if (!TryGetOffset(id, out var ofs)) return false;
        var w = (int)BitConverter.ToUInt32(_bsp.TextureLump, ofs + 16);
        var h = (int)BitConverter.ToUInt32(_bsp.TextureLump, ofs + 20);
        if (w <= 0 || h <= 0) return false;
        width = w;
        height = h;
        return true;
    }

    public bool TryDecode(int id, out int width, out int height, out Color32[] pixels, out bool alphaTested)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        alphaTested = false;
        if (!TryGetOffset(id, out var ofs)) return false;

        var name = MiptexDecoder.ReadName(_bsp.TextureLump, ofs);
        byte[] source;
        int sourceOfs;
        if (!MiptexDecoder.IsExternal(_bsp.TextureLump, ofs))
        {
            if (!MiptexDecoder.TryDecode(_bsp.TextureLump, ofs, _palette, _bsp.IsHalfLife, out width, out height, out pixels, out _))
                return false;
            source = _bsp.TextureLump;
            sourceOfs = ofs;
        }
        else
        {
            LoadWads();
            var found = false;
            source = Array.Empty<byte>();
            sourceOfs = 0;
            foreach (var wad in _wads)
            {
                if (wad.TryGetMipTex(name, out var buffer, out var wadOfs) &&
                    MiptexDecoder.TryDecode(buffer, wadOfs, _palette, true, out width, out height, out pixels, out _))
                {
                    found = true;
                    source = buffer;
                    sourceOfs = wadOfs;
                    break;
                }
            }
            if (!found) return false;
        }
        alphaTested = name.StartsWith("{", StringComparison.Ordinal);

        // Quake draws palette entries 224 to 254 at full brightness; Half-Life has no such thing.
        _fullbright.Remove(id);
        if (!_bsp.IsHalfLife && _palette != null && MiptexDecoder.ExtractFullbright(source, sourceOfs, _palette, width, height) is { } fullbright)
            _fullbright[id] = (width, height, fullbright);
        return true;
    }

    public bool TryGetFullbright(int id, out int width, out int height, out Color32[] pixels)
    {
        if (_fullbright.TryGetValue(id, out var found))
        {
            (width, height, pixels) = found;
            return true;
        }
        width = height = 0;
        pixels = Array.Empty<Color32>();
        return false;
    }

    private void LoadWads()
    {
        if (_wadsLoaded) return;
        _wadsLoaded = true;

        var names = new List<string>();
        var entities = EntityLumpParser.Parse(_bsp.Entities);
        if (entities.Count > 0 && entities[0].TryGetValue("wad", out var wadList))
        {
            foreach (var part in wadList.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var file = part.Replace('\\', '/');
                file = file.Substring(file.LastIndexOf('/') + 1).Trim();
                if (file.Length > 0) names.Add(file);
            }
        }

        var loaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var entry = _search.Find(name);
            if (entry == null) continue;
            var wad = WadFile.TryLoad(entry);
            if (wad != null && loaded.Add(name)) _wads.Add(wad);
        }

        // Fall back to every wad in the game directories so textures listed with a different path still resolve.
        foreach (var entry in _search.FindAllByExtension(".wad"))
        {
            if (!loaded.Add(entry.Name)) continue;
            var wad = WadFile.TryLoad(entry);
            if (wad != null) _wads.Add(wad);
        }
    }
}

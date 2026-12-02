using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>
/// Quake II: textures/&lt;name&gt;.wal palettized with pics/colormap.pcx. Loose png/tga/jpg replacements
/// (as used by source ports and mods) are used when no WAL exists.
/// </summary>
internal sealed class Quake2TextureSource : IBspTextureSource
{
    private static readonly string[] ReplacementExtensions = { ".png", ".tga", ".jpg" };

    private sealed class Loaded
    {
        public int Width, Height;
        public int UvWidth, UvHeight;
        public Color32[] Pixels = Array.Empty<Color32>();
    }

    private readonly BspData _bsp;
    private readonly SearchPathFileSystem _search;
    private readonly Dictionary<int, Loaded?> _cache = new Dictionary<int, Loaded?>();
    private byte[]? _palette;
    private bool _paletteLoaded;

    public Quake2TextureSource(BspData bsp, SearchPathFileSystem search)
    {
        _bsp = bsp;
        _search = search;
    }

    public string GetName(int id) => id >= 0 && id < _bsp.TextureNames.Count ? _bsp.TextureNames[id] : "missing";

    public bool TryGetSize(int id, out int width, out int height)
    {
        var loaded = Get(id);
        width = loaded?.UvWidth ?? 64;
        height = loaded?.UvHeight ?? 64;
        return loaded != null;
    }

    public bool TryGetFullbright(int id, out int width, out int height, out Color32[] pixels)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        return false;
    }

    public bool TryDecode(int id, out int width, out int height, out Color32[] pixels, out bool alphaTested)
    {
        alphaTested = false;
        var loaded = Get(id);
        width = loaded?.Width ?? 0;
        height = loaded?.Height ?? 0;
        pixels = loaded?.Pixels ?? Array.Empty<Color32>();
        return loaded != null;
    }

    private Loaded? Get(int id)
    {
        if (_cache.TryGetValue(id, out var cached))
            return cached;
        var loaded = Load(GetName(id));
        _cache[id] = loaded;
        return loaded;
    }

    private Loaded? Load(string name)
    {
        // WAL first: it is the authoritative source for the texture size used by the map's texture coordinates.
        Loaded? result = null;
        var walEntry = _search.Find($"textures/{name}.wal");
        if (walEntry != null)
        {
            var wal = ReadAll(walEntry);
            var palette = GetPalette();
            if (wal != null && palette != null && WalDecoder.TryDecode(wal, palette, out var w, out var h, out var pixels))
                result = new Loaded { Width = w, Height = h, UvWidth = w, UvHeight = h, Pixels = pixels };
        }
        if (result != null)
            return result;

        foreach (var extension in ReplacementExtensions)
        {
            var entry = _search.Find($"textures/{name}{extension}");
            if (entry == null) continue;
            try
            {
                if (new StbImageFormat().TryRead(entry, out var image) && image.Count > 0)
                {
                    var mip = image[0];
                    return new Loaded
                    {
                        Width = mip.Width, Height = mip.Height, UvWidth = mip.Width, UvHeight = mip.Height,
                        Pixels = mip.GetPixels().ToArray(),
                    };
                }
            }
            catch (Exception)
            {
                // Not a readable image: try the next extension.
            }
        }
        return null;
    }

    private byte[]? GetPalette()
    {
        if (_paletteLoaded) return _palette;
        _paletteLoaded = true;
        var entry = _search.Find("pics/colormap.pcx");
        var data = entry == null ? null : ReadAll(entry);
        if (data != null && PcxPalette.TryRead(data, out var palette))
            _palette = palette;
        return _palette;
    }

    private static byte[]? ReadAll(IFileSystemEntry entry)
    {
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}

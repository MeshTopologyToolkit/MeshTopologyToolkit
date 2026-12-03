namespace MeshTopologyToolkit.Doom;

/// <summary>The composite texture definition of a TEXTURE1/TEXTURE2 entry: a size and the patches that are drawn into it.</summary>
internal sealed class DoomTextureDef
{
    public string Name = "";
    public int Width;
    public int Height;
    public readonly List<(int x, int y, DoomWad wad, DoomWadLump? lump)> Patches = new List<(int, int, DoomWad, DoomWadLump?)>();
}

/// <summary>
/// The data of the game that maps refer to by name: palette, flats, wall textures (composed from patches).
/// It is a stack of WADs, the IWAD first and its PWADs after it; a lump in a later WAD replaces an earlier one of the same name.
/// </summary>
public sealed class DoomResources
{
    private static readonly string[] FlatStarts = { "F_START", "FF_START", "F1_START", "F2_START", "F3_START" };
    private static readonly string[] FlatEnds = { "F_END", "FF_END", "F1_END", "F2_END", "F3_END" };

    private readonly List<DoomWad> _wads;
    private readonly Dictionary<string, (DoomWad wad, DoomWadLump lump)> _flats = new Dictionary<string, (DoomWad, DoomWadLump)>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DoomTextureDef> _textures = new Dictionary<string, DoomTextureDef>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DoomWad wad, DoomWadLump lump)> _lumps = new Dictionary<string, (DoomWad, DoomWadLump)>(StringComparer.OrdinalIgnoreCase);
    private readonly byte[] _palette;

    public DoomResources(IEnumerable<DoomWad> wads)
    {
        _wads = wads.ToList();
        byte[]? palette = null;
        string[] pnames = Array.Empty<string>();

        foreach (var wad in _wads)
        {
            var inFlats = false;
            foreach (var lump in wad.Lumps)
            {
                if (Array.IndexOf(FlatStarts, lump.Name) >= 0) { inFlats = true; continue; }
                if (Array.IndexOf(FlatEnds, lump.Name) >= 0) { inFlats = false; continue; }
                if (inFlats && lump.Size > 0) _flats[lump.Name] = (wad, lump);
                else if (!inFlats) _lumps[lump.Name] = (wad, lump);
            }

            var playpal = wad.FindLump("PLAYPAL");
            if (playpal != null && playpal.Size >= 768)
                palette = wad.GetLumpSpan(playpal).Slice(0, 768).ToArray();

            var pn = wad.FindLump("PNAMES");
            if (pn != null) pnames = ReadPatchNames(wad.GetLumpSpan(pn));

            foreach (var textureLump in new[] { "TEXTURE1", "TEXTURE2" })
            {
                var lump = wad.FindLump(textureLump);
                if (lump != null) ReadTextureLump(wad, wad.GetLumpSpan(lump), pnames);
            }
        }

        if (palette == null)
        {
            palette = new byte[768];
            for (int i = 0; i < 256; ++i)
                palette[i * 3] = palette[i * 3 + 1] = palette[i * 3 + 2] = (byte)i;
            HasPalette = false;
        }
        else
        {
            HasPalette = true;
        }
        _palette = palette;
    }

    /// <summary>False when no PLAYPAL lump was found and a gray palette is used instead.</summary>
    public bool HasPalette { get; }

    public IReadOnlyList<DoomWad> Wads => _wads;

    /// <summary>The raw 768 byte palette.</summary>
    public byte[] Palette => _palette;

    /// <summary>True for the flats that stand for the sky (F_SKY1 in Doom, F_SKY in Hexen): the engine draws the sky texture there.</summary>
    public static bool IsSkyFlat(string name) => name.StartsWith("F_SKY", StringComparison.OrdinalIgnoreCase);

    /// <summary>The bytes of a lump that is not a flat (MAPINFO, ...), taken from the last WAD that has it, or null.</summary>
    public byte[]? ReadLump(string name)
        => _lumps.TryGetValue(name, out var found) ? found.wad.ReadLump(found.lump) : null;

    public bool HasTexture(string name) => _textures.ContainsKey(name);

    public bool HasFlat(string name) => _flats.ContainsKey(name);

    internal bool TryGetTextureSize(string name, out int width, out int height)
    {
        if (_textures.TryGetValue(name, out var def))
        {
            width = def.Width;
            height = def.Height;
            return true;
        }
        width = height = 0;
        return false;
    }

    /// <summary>Renders a 64x64 flat; false when it does not exist.</summary>
    public bool TryRenderFlat(string name, out int width, out int height, out Color32[] pixels)
    {
        width = height = 64;
        pixels = Array.Empty<Color32>();
        if (!_flats.TryGetValue(name, out var found)) return false;
        var data = found.wad.GetLumpSpan(found.lump);
        // Flats are 64x64 (4096 bytes); a few ports use 128x128 or 64x128, so go by the size.
        var side = data.Length >= 16384 ? 128 : 64;
        width = side;
        height = data.Length / side;
        if (height <= 0) return false;
        pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length && i < data.Length; ++i)
            pixels[i] = new Color32(_palette[data[i] * 3], _palette[data[i] * 3 + 1], _palette[data[i] * 3 + 2], 255);
        return true;
    }

    /// <summary>Composes a wall texture. Pixels that no patch covers have alpha 0.</summary>
    public bool TryRenderTexture(string name, out int width, out int height, out Color32[] pixels)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        if (!_textures.TryGetValue(name, out var def)) return false;
        width = def.Width;
        height = def.Height;
        pixels = new Color32[width * height];
        foreach (var patch in def.Patches)
        {
            if (patch.lump == null) continue;
            DrawPatch(patch.wad.GetLumpSpan(patch.lump), patch.x, patch.y, pixels, width, height);
        }
        return true;
    }

    private void DrawPatch(ReadOnlySpan<byte> data, int originX, int originY, Color32[] target, int width, int height)
    {
        if (data.Length < 8) return;
        int patchWidth = BitConverter.ToInt16(data.Slice(0, 2));
        if (patchWidth <= 0 || data.Length < 8 + patchWidth * 4) return;

        for (int column = 0; column < patchWidth; ++column)
        {
            var x = originX + column;
            if (x < 0 || x >= width) continue;
            var p = BitConverter.ToInt32(data.Slice(8 + column * 4, 4));
            if (p < 0) continue;
            while (p + 1 < data.Length)
            {
                int top = data[p];
                if (top == 0xFF) break;
                int length = data[p + 1];
                var start = p + 3;
                if (start + length > data.Length) break;
                for (int i = 0; i < length; ++i)
                {
                    var y = originY + top + i;
                    if (y < 0 || y >= height) continue;
                    var index = data[start + i];
                    target[y * width + x] = new Color32(_palette[index * 3], _palette[index * 3 + 1], _palette[index * 3 + 2], 255);
                }
                p = start + length + 1;
            }
        }
    }

    private static string[] ReadPatchNames(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4) return Array.Empty<string>();
        var count = BitConverter.ToInt32(data.Slice(0, 4));
        if (count < 0 || 4 + (long)count * 8 > data.Length) return Array.Empty<string>();
        var names = new string[count];
        for (int i = 0; i < count; ++i)
            names[i] = ReadName(data, 4 + i * 8);
        return names;
    }

    internal static string ReadName(ReadOnlySpan<byte> data, int offset)
    {
        var len = 0;
        while (len < 8 && data[offset + len] != 0) ++len;
        return System.Text.Encoding.ASCII.GetString(data.Slice(offset, len)).ToUpperInvariant();
    }

    private void ReadTextureLump(DoomWad wad, ReadOnlySpan<byte> data, string[] pnames)
    {
        if (data.Length < 4) return;
        var count = BitConverter.ToInt32(data.Slice(0, 4));
        if (count < 0 || 4 + (long)count * 4 > data.Length) return;
        for (int i = 0; i < count; ++i)
        {
            var o = BitConverter.ToInt32(data.Slice(4 + i * 4, 4));
            if (o < 0 || o + 22 > data.Length) continue;
            var def = new DoomTextureDef
            {
                Name = ReadName(data, o),
                Width = BitConverter.ToInt16(data.Slice(o + 12, 2)),
                Height = BitConverter.ToInt16(data.Slice(o + 14, 2)),
            };
            if (def.Width <= 0 || def.Height <= 0) continue;
            var patchCount = BitConverter.ToInt16(data.Slice(o + 20, 2));
            for (int p = 0; p < patchCount; ++p)
            {
                var po = o + 22 + p * 10;
                if (po + 10 > data.Length) break;
                var x = BitConverter.ToInt16(data.Slice(po, 2));
                var y = BitConverter.ToInt16(data.Slice(po + 2, 2));
                var index = BitConverter.ToInt16(data.Slice(po + 4, 2));
                DoomWad? patchWad = null;
                DoomWadLump? patchLump = null;
                if (index >= 0 && index < pnames.Length && _lumps.TryGetValue(pnames[index], out var found))
                    (patchWad, patchLump) = found;
                if (patchWad != null)
                    def.Patches.Add((x, y, patchWad, patchLump));
            }
            _textures[def.Name] = def;
        }
    }
}

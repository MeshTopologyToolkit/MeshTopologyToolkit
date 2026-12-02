using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Reader for WAD2 (Quake) and WAD3 (Half-Life) texture archives.</summary>
internal sealed class WadFile
{
    private readonly byte[] _data;
    private readonly Dictionary<string, int> _offsets = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    private WadFile(byte[] data)
    {
        _data = data;
    }

    public static WadFile? TryLoad(IFileSystemEntry entry)
    {
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var data = ms.ToArray();
        if (data.Length < 12) return null;
        var ident = Encoding.ASCII.GetString(data, 0, 4);
        if (ident != "WAD3" && ident != "WAD2") return null;
        var count = BitConverter.ToInt32(data, 4);
        var dirOfs = BitConverter.ToInt32(data, 8);
        if (count < 0 || dirOfs < 0 || dirOfs + (long)count * 32 > data.Length) return null;

        var wad = new WadFile(data);
        for (int i = 0; i < count; ++i)
        {
            var o = dirOfs + i * 32;
            var filePos = BitConverter.ToInt32(data, o);
            var type = data[o + 12];
            var nameLen = 0;
            while (nameLen < 16 && data[o + 16 + nameLen] != 0) ++nameLen;
            var name = Encoding.ASCII.GetString(data, o + 16, nameLen);
            // 0x43 = WAD3 miptex, 0x44 = WAD2 miptex
            if ((type == 0x43 || type == 0x44) && filePos >= 0 && filePos < data.Length)
                wad._offsets[name] = filePos;
        }
        return wad;
    }

    /// <summary>The raw wad bytes and the offset of the named miptex, or false when the texture is not in this wad.</summary>
    public bool TryGetMipTex(string name, out byte[] buffer, out int offset)
    {
        buffer = _data;
        return _offsets.TryGetValue(name, out offset);
    }
}

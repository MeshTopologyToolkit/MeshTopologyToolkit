namespace MeshTopologyToolkit.Bsp;

/// <summary>Quake II 256 colour palette stored at the end of a PCX file.</summary>
internal static class PcxPalette
{
    /// <summary>The palette is the last 768 bytes, preceded by a 0x0C marker byte.</summary>
    public static bool TryRead(byte[] pcx, out byte[] palette)
    {
        palette = Array.Empty<byte>();
        if (pcx.Length < 128 + 769 || pcx[pcx.Length - 769] != 0x0C) return false;
        palette = new byte[768];
        Buffer.BlockCopy(pcx, pcx.Length - 768, palette, 0, 768);
        return true;
    }
}

/// <summary>Quake II WAL texture: 100 byte header followed by 8-bit mip levels.</summary>
internal static class WalDecoder
{
    private const int HeaderSize = 100;

    public static bool TryDecode(byte[] wal, byte[] palette, out int width, out int height, out Color32[] pixels)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        if (wal.Length < HeaderSize || palette.Length < 768) return false;

        // name[32], width, height, offsets[4], animname[32], flags, contents, value
        width = (int)BitConverter.ToUInt32(wal, 32);
        height = (int)BitConverter.ToUInt32(wal, 36);
        var offset = BitConverter.ToInt32(wal, 40);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || offset < HeaderSize) return false;
        if ((long)offset + (long)width * height > wal.Length) return false;

        pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; ++i)
        {
            var index = wal[offset + i];
            pixels[i] = new Color32(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], 255);
        }
        return true;
    }
}

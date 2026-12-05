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

/// <summary>Decoder for the 8 bit, single plane, run length encoded PCX images of Quake II (skins, pics/colormap.pcx).</summary>
internal static class PcxImage
{
    private const int HeaderSize = 128;

    /// <summary>
    /// Decodes the image with the palette stored at the end of the file, or <paramref name="fallbackPalette"/> (768 bytes) when the file has none,
    /// or grey levels when neither exists.
    /// </summary>
    public static bool TryDecode(byte[] pcx, byte[]? fallbackPalette, out int width, out int height, out Color32[] pixels)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        if (pcx.Length < HeaderSize || pcx[0] != 0x0A || pcx[2] != 1 || pcx[3] != 8 || pcx[65] != 1) return false;

        int xMin = BitConverter.ToUInt16(pcx, 4), yMin = BitConverter.ToUInt16(pcx, 6);
        int xMax = BitConverter.ToUInt16(pcx, 8), yMax = BitConverter.ToUInt16(pcx, 10);
        int bytesPerLine = BitConverter.ToUInt16(pcx, 66);
        var w = xMax - xMin + 1;
        var h = yMax - yMin + 1;
        if (w <= 0 || h <= 0 || w > 4096 || h > 4096 || bytesPerLine < w) return false;

        var indices = new byte[bytesPerLine * h];
        var pos = HeaderSize;
        var written = 0;
        while (written < indices.Length)
        {
            if (pos >= pcx.Length) return false;
            int b = pcx[pos++];
            int count = 1;
            if ((b & 0xC0) == 0xC0)
            {
                count = b & 0x3F;
                if (pos >= pcx.Length) return false;
                b = pcx[pos++];
            }
            // A run may not cross the end of the image; the encoder never writes one.
            if (written + count > indices.Length) count = indices.Length - written;
            for (int i = 0; i < count; ++i) indices[written++] = (byte)b;
        }

        byte[]? palette = PcxPalette.TryRead(pcx, out var own) && pos <= pcx.Length - 769 ? own : fallbackPalette;
        pixels = new Color32[w * h];
        for (int y = 0; y < h; ++y)
        {
            for (int x = 0; x < w; ++x)
            {
                var index = indices[y * bytesPerLine + x];
                pixels[y * w + x] = palette != null && palette.Length >= 768
                    ? new Color32(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], 255)
                    : new Color32(index, index, index, 255);
            }
        }
        width = w;
        height = h;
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

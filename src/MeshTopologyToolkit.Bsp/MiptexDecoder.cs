using System.Text;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Decodes palettized Quake / Half-Life miptex data and encodes RGBA images into in-memory PNG files.</summary>
internal static class MiptexDecoder
{
    public const int MipTexHeaderSize = 40;

    /// <summary>Reads the 16 character name of a miptex header.</summary>
    public static string ReadName(byte[] buffer, int offset)
    {
        var len = 0;
        while (len < 16 && buffer[offset + len] != 0) ++len;
        return Encoding.ASCII.GetString(buffer, offset, len);
    }

    /// <summary>Returns true when the miptex has no pixel data of its own (Half-Life textures stored in a WAD).</summary>
    public static bool IsExternal(byte[] buffer, int offset)
        => BitConverter.ToInt32(buffer, offset + 24) == 0;

    /// <summary>First palette entry that Quake draws at full brightness (224 to 254; 255 is the cut-out colour of "{" textures).</summary>
    public const int FullbrightFirst = 224;

    /// <summary>
    /// The fullbright part of a Quake miptex: the palette colour where the first mip level uses entries 224 to 254, black elsewhere.
    /// Returns null when the texture has no such pixel, or cannot be read.
    /// </summary>
    public static Color32[]? ExtractFullbright(byte[] buffer, int offset, byte[] palette, int width, int height)
    {
        if (offset < 0 || offset + MipTexHeaderSize > buffer.Length || palette.Length < 768) return null;
        var pixelOfs = BitConverter.ToInt32(buffer, offset + 24);
        if (pixelOfs <= 0 || (long)offset + pixelOfs + (long)width * height > buffer.Length) return null;

        var pixels = new Color32[width * height];
        var any = false;
        for (int i = 0; i < pixels.Length; ++i)
        {
            var index = buffer[offset + pixelOfs + i];
            if (index >= FullbrightFirst && index < 255)
            {
                pixels[i] = new Color32(palette[index * 3], palette[index * 3 + 1], palette[index * 3 + 2], 255);
                any = true;
            }
            else
            {
                pixels[i] = new Color32(0, 0, 0, 255);
            }
        }
        return any ? pixels : null;
    }

    /// <summary>
    /// Decodes the first mip level.
    /// </summary>
    /// <param name="buffer">Buffer that holds the miptex.</param>
    /// <param name="offset">Offset of the miptex header in <paramref name="buffer"/>.</param>
    /// <param name="quakePalette">768 byte palette used when the texture has no palette of its own (Quake 1). May be null.</param>
    /// <param name="halfLife">True for Half-Life textures that embed a palette after the mip chain.</param>
    public static bool TryDecode(byte[] buffer, int offset, byte[]? quakePalette, bool halfLife,
        out int width, out int height, out Color32[] pixels, out bool hasTransparency)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        hasTransparency = false;
        if (offset < 0 || offset + MipTexHeaderSize > buffer.Length) return false;

        var name = ReadName(buffer, offset);
        width = (int)BitConverter.ToUInt32(buffer, offset + 16);
        height = (int)BitConverter.ToUInt32(buffer, offset + 20);
        var pixelOfs = BitConverter.ToInt32(buffer, offset + 24);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || pixelOfs <= 0) return false;
        if ((long)offset + pixelOfs + (long)width * height > buffer.Length) return false;

        byte[]? palette = quakePalette;
        if (halfLife)
        {
            var mip3 = BitConverter.ToInt32(buffer, offset + 36);
            var paletteCount = (long)offset + mip3 + (width / 8) * (height / 8);
            if (mip3 > 0 && paletteCount + 2 + 768 <= buffer.Length)
            {
                palette = new byte[768];
                Buffer.BlockCopy(buffer, (int)paletteCount + 2, palette, 0, 768);
            }
        }

        var transparent = name.StartsWith("{", StringComparison.Ordinal);
        pixels = new Color32[width * height];
        for (int i = 0; i < pixels.Length; ++i)
        {
            var index = buffer[offset + pixelOfs + i];
            byte r, g, b;
            if (palette != null)
            {
                r = palette[index * 3];
                g = palette[index * 3 + 1];
                b = palette[index * 3 + 2];
            }
            else
            {
                r = g = b = index;
            }
            byte a = 255;
            if (transparent && index == 255)
            {
                a = 0;
                hasTransparency = true;
            }
            pixels[i] = new Color32(r, g, b, a);
        }
        return true;
    }

    /// <summary>A small grey checkerboard used when a texture cannot be found.</summary>
    public static Color32[] CreateMissingTexture(int size)
    {
        var pixels = new Color32[size * size];
        for (int y = 0; y < size; ++y)
        {
            for (int x = 0; x < size; ++x)
            {
                var on = ((x / (size / 2)) + (y / (size / 2))) % 2 == 0;
                pixels[y * size + x] = on ? new Color32(255, 0, 255) : new Color32(40, 40, 40);
            }
        }
        return pixels;
    }

    private static readonly StbImageFormat PngFormat = new StbImageFormat();

    /// <summary>Encodes an image as PNG (the one format every glTF consumer and the viewer understand).</summary>
    public static byte[] EncodePng(int width, int height, Color32[] pixels)
    {
        var files = new Dictionary<string, byte[]>();
        var entry = new InMemoryFileSystemEntry("image.png", files);
        var image = new ImageContainer(new LDRImageMipMap(width, height, 1, pixels));
        if (!PngFormat.TryWrite(entry, image))
            throw new InvalidOperationException("Failed to encode PNG image.");
        return files["image.png"];
    }
}

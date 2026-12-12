using System.Numerics;
using BCnEncoder.Decoder;
using BCnEncoder.Encoder;
using BCnEncoder.Shared;
using CommunityToolkit.HighPerformance;

namespace MeshTopologyToolkit.Dds;

/// <summary>Block compressed (BCn) pixel formats.</summary>
public enum BlockFormat
{
    /// <summary>No block compression: uncompressed 32 bit RGBA.</summary>
    None,
    /// <summary>BC1 (DXT1) with fully opaque colors.</summary>
    Bc1,
    /// <summary>BC1 (DXT1) with 1 bit punch-through alpha.</summary>
    Bc1WithAlpha,
    /// <summary>BC2 (DXT3), explicit 4 bit alpha.</summary>
    Bc2,
    /// <summary>BC3 (DXT5), interpolated alpha.</summary>
    Bc3,
    /// <summary>BC4 (ATI1), a single channel.</summary>
    Bc4,
    /// <summary>BC5 (ATI2), two channels, the usual choice for tangent space normal maps.</summary>
    Bc5,
    /// <summary>BC6H, unsigned half float RGB (HDR).</summary>
    Bc6H,
    /// <summary>BC7, high quality RGBA.</summary>
    Bc7,
}

/// <summary>
/// Encodes and decodes raw BCn blocks with BCnEncoder.NET and converts between its color types and the toolkit's.
/// Shared by <see cref="DdsImageFormat"/>, <see cref="KtxImageFormat"/> and the game texture decoders.
/// </summary>
public static class BlockCompression
{
    /// <summary>Whether the format stores floating point (HDR) colors.</summary>
    public static bool IsHdr(BlockFormat format) => format == BlockFormat.Bc6H;

    /// <summary>Size of one 4x4 block in bytes.</summary>
    public static int BlockSize(BlockFormat format)
    {
        switch (format)
        {
            case BlockFormat.Bc1:
            case BlockFormat.Bc1WithAlpha:
            case BlockFormat.Bc4:
                return 8;
            case BlockFormat.None:
                throw new ArgumentException("An uncompressed format has no blocks.", nameof(format));
            default:
                return 16;
        }
    }

    /// <summary>Size in bytes of one compressed mip level (or one depth slice of it).</summary>
    public static int LevelSize(BlockFormat format, int width, int height)
        => ((width + 3) / 4) * ((height + 3) / 4) * BlockSize(format);

    /// <summary>Decodes one compressed level of LDR data. Pixels are row-major, top row first.</summary>
    public static Color32[] Decode(byte[] data, int offset, int width, int height, BlockFormat format)
    {
        if (IsHdr(format))
            throw new ArgumentException("Use DecodeHdr for BC6H.", nameof(format));

        var decoded = new BcDecoder().DecodeRaw(Slice(data, offset, LevelSize(format, width, height)), width, height, ToLibrary(format));
        return ToColor32(decoded);
    }

    /// <summary>Decodes one compressed BC6H level. The alpha component is 1.</summary>
    public static Vector4[] DecodeHdr(byte[] data, int offset, int width, int height, BlockFormat format)
    {
        var decoded = new BcDecoder().DecodeRawHdr(Slice(data, offset, LevelSize(format, width, height)), width, height, ToLibrary(format));
        return ToVector4(decoded);
    }

    /// <summary>True if any pixel is fully transparent, which for BC1 means the block used its punch-through alpha mode.</summary>
    public static bool HasTransparency(IReadOnlyList<Color32> pixels)
    {
        for (int i = 0; i < pixels.Count; i++)
            if (pixels[i].A == 0)
                return true;
        return false;
    }

    /// <summary>Expands an R5G6B5 value (red in the high bits) to an opaque color.</summary>
    public static Color32 FromRgb565(int v)
    {
        int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
        return new Color32((byte)((r << 3) | (r >> 2)), (byte)((g << 2) | (g >> 4)), (byte)((b << 3) | (b >> 2)), 255);
    }

    // ---- encoding ----

    /// <summary>Compresses one mip level. Mip generation is off: the caller supplies every level.</summary>
    internal static byte[] Encode(IImageMipMap mip, BlockFormat format, CompressionQuality quality)
    {
        var encoder = new BcEncoder(ToLibrary(format));
        encoder.OutputOptions.GenerateMipMaps = false;
        encoder.OutputOptions.Quality = quality;

        if (IsHdr(format))
        {
            var hdr = mip.GetHdrPixels();
            var pixels = new ColorRgbFloat[hdr.Count];
            for (int i = 0; i < pixels.Length; i++)
                pixels[i] = new ColorRgbFloat(hdr[i].X, hdr[i].Y, hdr[i].Z);
            return encoder.EncodeToRawBytesHdr(new ReadOnlyMemory2D<ColorRgbFloat>(pixels, mip.Height, mip.Width), 0, out _, out _);
        }

        var ldr = mip.GetPixels();
        var rgba = new ColorRgba32[ldr.Count];
        for (int i = 0; i < rgba.Length; i++)
            rgba[i] = new ColorRgba32(ldr[i].R, ldr[i].G, ldr[i].B, ldr[i].A);
        return encoder.EncodeToRawBytes(new ReadOnlyMemory2D<ColorRgba32>(rgba, mip.Height, mip.Width), 0, out _, out _);
    }

    // ---- conversions ----

    internal static CompressionFormat ToLibrary(BlockFormat format)
    {
        switch (format)
        {
            case BlockFormat.None: return CompressionFormat.Rgba;
            case BlockFormat.Bc1: return CompressionFormat.Bc1;
            case BlockFormat.Bc1WithAlpha: return CompressionFormat.Bc1WithAlpha;
            case BlockFormat.Bc2: return CompressionFormat.Bc2;
            case BlockFormat.Bc3: return CompressionFormat.Bc3;
            case BlockFormat.Bc4: return CompressionFormat.Bc4;
            case BlockFormat.Bc5: return CompressionFormat.Bc5;
            case BlockFormat.Bc6H: return CompressionFormat.Bc6U;
            case BlockFormat.Bc7: return CompressionFormat.Bc7;
            default: throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    internal static Color32[] ToColor32(ColorRgba32[] source)
    {
        var result = new Color32[source.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = new Color32(source[i].r, source[i].g, source[i].b, source[i].a);
        return result;
    }

    internal static Vector4[] ToVector4(ColorRgbFloat[] source)
    {
        var result = new Vector4[source.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = new Vector4(source[i].r, source[i].g, source[i].b, 1f);
        return result;
    }

    /// <summary>Builds the toolkit mip chain from the library's decoded levels (flat, row-major arrays) and the level sizes stored in the file.</summary>
    internal static IImageMipMap[] ToMipMaps(ColorRgba32[][] levels, IReadOnlyList<(int Width, int Height)> sizes, bool premultiplied = false)
    {
        var mips = new IImageMipMap[Math.Min(levels.Length, sizes.Count)];
        for (int i = 0; i < mips.Length; i++)
        {
            var pixels = ToColor32(levels[i]);
            if (premultiplied)
                Unpremultiply(pixels);
            mips[i] = new LDRImageMipMap(sizes[i].Width, sizes[i].Height, 1, pixels);
        }
        return mips;
    }

    internal static IImageMipMap[] ToMipMaps(ColorRgbFloat[][] levels, IReadOnlyList<(int Width, int Height)> sizes)
    {
        var mips = new IImageMipMap[Math.Min(levels.Length, sizes.Count)];
        for (int i = 0; i < mips.Length; i++)
            mips[i] = new HDRImageMipMap(sizes[i].Width, sizes[i].Height, 1, ToVector4(levels[i]));
        return mips;
    }

    /// <summary>Converts premultiplied alpha (DXT2/DXT4) to straight alpha in place.</summary>
    internal static void Unpremultiply(Color32[] pixels)
    {
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            if (c.A == 0 || c.A == 255)
                continue;
            pixels[i] = new Color32((byte)Math.Min(255, c.R * 255 / c.A), (byte)Math.Min(255, c.G * 255 / c.A), (byte)Math.Min(255, c.B * 255 / c.A), c.A);
        }
    }

    private static byte[] Slice(byte[] data, int offset, int size)
    {
        if (offset == 0 && data.Length == size)
            return data;
        var bytes = new byte[size];
        Buffer.BlockCopy(data, offset, bytes, 0, size);
        return bytes;
    }
}

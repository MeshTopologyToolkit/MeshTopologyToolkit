using MeshTopologyToolkit.Dds;
using System.Numerics;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>An image decoded to tightly packed RGBA8 rows (top row first), ready for upload.</summary>
public sealed class DecodedImage
{
    public DecodedImage(int width, int height, byte[] rgba)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Rgba { get; }
}

/// <summary>Decodes a core <see cref="Texture"/> (PNG/JPEG/BMP/TGA/GIF by content, DDS and KTX by extension) to RGBA8. Never throws.</summary>
public static class TextureDecoder
{
    public static DecodedImage? Decode(Texture texture, Action<string>? log = null)
    {
        var entry = texture.FileSystemEntry;
        return entry == null ? null : DecodeEntry(entry, log);
    }

    /// <summary>Decodes an image file (PNG, JPEG, BMP, TGA, GIF, DDS, KTX) to RGBA8. Never throws; null when the file cannot be read.</summary>
    public static DecodedImage? DecodeFile(string path, Action<string>? log = null) =>
        File.Exists(path) ? DecodeEntry(new FileSystemEntry(path), log) : null;

    private static DecodedImage? DecodeEntry(IFileSystemEntry entry, Action<string>? log)
    {

        // DDS and KTX are not formats stb knows, so skip the failing attempt (and its exception) for files named .dds or .ktx.
        bool gpuFormat = entry.Name.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || entry.Name.EndsWith(".ktx", StringComparison.OrdinalIgnoreCase);
        if (gpuFormat && TryDecodeGpuFormat(entry, log) is { } gpuImage)
            return gpuImage;

        try
        {
            // StbImageSharp recognises the format from the bytes, so embedded images without a file extension still decode.
            if (new StbImageFormat().TryRead(entry, out var image) && image.Count > 0)
                return ToRgba8(image[0]);
        }
        catch (Exception e)
        {
            log?.Invoke($"Texture {entry.Name}: stb decode failed ({e.Message}); trying other formats.");
        }

        return gpuFormat ? null : TryDecodeGpuFormat(entry, log);
    }

    private static DecodedImage? TryDecodeGpuFormat(IFileSystemEntry entry, Action<string>? log)
    {
        try
        {
            if (new ImageFormatCollection(new DdsImageFormat(), new KtxImageFormat()).TryRead(entry, out var image) && image.Count > 0)
                return ToRgba8(image[0]);
        }
        catch (Exception e)
        {
            log?.Invoke($"Texture {entry.Name}: decode failed ({e.Message}).");
        }

        return null;
    }

    public static DecodedImage ToRgba8(IImageMipMap mip)
    {
        int count = mip.Width * mip.Height;
        var bytes = new byte[count * 4];
        if (!mip.IsHDR)
        {
            var pixels = mip.GetPixels();
            for (int i = 0; i < count; i++)
            {
                var p = pixels[i];
                bytes[i * 4] = p.R;
                bytes[i * 4 + 1] = p.G;
                bytes[i * 4 + 2] = p.B;
                bytes[i * 4 + 3] = p.A;
            }
        }
        else
        {
            var pixels = mip.GetHdrPixels();
            for (int i = 0; i < count; i++)
            {
                var p = pixels[i];
                bytes[i * 4] = ToByte(p.X);
                bytes[i * 4 + 1] = ToByte(p.Y);
                bytes[i * 4 + 2] = ToByte(p.Z);
                bytes[i * 4 + 3] = ToByte(p.W);
            }
        }
        return new DecodedImage(mip.Width, mip.Height, bytes);
    }

    private static byte ToByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);
}

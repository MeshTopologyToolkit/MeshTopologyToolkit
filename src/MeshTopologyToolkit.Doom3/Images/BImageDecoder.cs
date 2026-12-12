using MeshTopologyToolkit.Dds;

namespace MeshTopologyToolkit.Doom3;

/// <summary>A decoded RGBA image.</summary>
internal sealed class Doom3Image
{
    public Doom3Image(int width, int height, Color32[] pixels)
    {
        Width = width;
        Height = height;
        Pixels = pixels;
    }

    public int Width { get; }

    public int Height { get; }

    public Color32[] Pixels { get; }

    public bool HasAlpha
    {
        get
        {
            foreach (var p in Pixels)
            {
                if (p.A != 255) return true;
            }
            return false;
        }
    }
}

/// <summary>
/// Decoder for the ".bimage" files of Doom 3 BFG Edition: the textures converted for the game. Only the first (largest) mip level of 2D images is read.
/// Diffuse maps are stored as YCoCg DXT5 and normal maps as DXT5 with X in the alpha channel and Y in green; both are converted back to RGB.
/// </summary>
internal static class BImageDecoder
{
    private const int MagicBfg = 0x0A4D4942;
    private const int MagicBc6 = 0x0B4D4942;

    private const int Texture2D = 1;

    private const int FormatRgba8 = 1;
    private const int FormatXrgb8 = 2;
    private const int FormatAlpha = 3;
    private const int FormatL8A8 = 4;
    private const int FormatLum8 = 5;
    private const int FormatInt8 = 6;
    private const int FormatDxt1 = 7;
    private const int FormatDxt5 = 8;
    private const int FormatRgb565 = 12;

    private const int ColorYCoCgDxt5 = 2;
    private const int ColorNormalDxt5 = 1;
    private const int ColorGreenAlpha = 3;

    public static bool TryDecode(byte[] data, out Doom3Image image)
    {
        image = null!;
        try
        {
            var r = new BigReader(data);
            r.ReadBigInt64();
            var magic = r.ReadBigInt();
            if (magic != MagicBfg && magic != MagicBc6) return false;
            var textureType = r.ReadBigInt();
            var format = r.ReadBigInt();
            var colorFormat = r.ReadBigInt();
            r.ReadBigInt(); // width
            r.ReadBigInt(); // height
            var numLevels = r.ReadBigInt();
            if (textureType != Texture2D || numLevels < 1) return false;

            r.ReadBigInt(); // level
            r.ReadBigInt(); // destZ
            var width = r.ReadBigInt();
            var height = r.ReadBigInt();
            var size = r.ReadBigInt();
            if (width <= 0 || height <= 0 || width > 16384 || height > 16384 || size <= 0 || r.Position + size > data.Length) return false;

            var offset = r.Position;
            var pixels = new Color32[width * height];
            switch (format)
            {
                case FormatDxt1:
                    Array.Copy(BlockCompression.Decode(data, offset, width, height, BlockFormat.Bc1WithAlpha), pixels, pixels.Length);
                    break;
                case FormatDxt5:
                    Array.Copy(BlockCompression.Decode(data, offset, width, height, BlockFormat.Bc3), pixels, pixels.Length);
                    break;
                case FormatRgba8:
                    if (size < pixels.Length * 4) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = new Color32(data[offset + i * 4], data[offset + i * 4 + 1], data[offset + i * 4 + 2], data[offset + i * 4 + 3]);
                    break;
                case FormatXrgb8:
                    if (size < pixels.Length * 4) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = new Color32(data[offset + i * 4], data[offset + i * 4 + 1], data[offset + i * 4 + 2], 255);
                    break;
                case FormatAlpha:
                    if (size < pixels.Length) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = new Color32(255, 255, 255, data[offset + i]);
                    break;
                case FormatLum8:
                case FormatInt8:
                    if (size < pixels.Length) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = new Color32(data[offset + i], data[offset + i], data[offset + i], 255);
                    break;
                case FormatL8A8:
                    if (size < pixels.Length * 2) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = new Color32(data[offset + i * 2], data[offset + i * 2], data[offset + i * 2], data[offset + i * 2 + 1]);
                    break;
                case FormatRgb565:
                    if (size < pixels.Length * 2) return false;
                    for (int i = 0; i < pixels.Length; ++i)
                        pixels[i] = BlockCompression.FromRgb565(data[offset + i * 2] << 8 | data[offset + i * 2 + 1]);
                    break;
                default:
                    return false;
            }

            if (format == FormatDxt5 && colorFormat == ColorYCoCgDxt5)
            {
                for (int i = 0; i < pixels.Length; ++i)
                {
                    var p = pixels[i];
                    int co = p.R - 128, cg = p.G - 128, y = p.A;
                    pixels[i] = new Color32(Clamp(y + co - cg), Clamp(y + cg), Clamp(y - co - cg), 255);
                }
            }
            else if (colorFormat == ColorNormalDxt5)
            {
                for (int i = 0; i < pixels.Length; ++i)
                    pixels[i] = NormalPixel(pixels[i].A, pixels[i].G);
            }
            else if (colorFormat == ColorGreenAlpha)
            {
                for (int i = 0; i < pixels.Length; ++i)
                    pixels[i] = new Color32(255, 255, 255, pixels[i].G);
            }

            image = new Doom3Image(width, height, pixels);
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>A normal map pixel (tangent space, +Y up) from the X and Y bytes; Z is rebuilt.</summary>
    internal static Color32 NormalPixel(byte xByte, byte yByte)
    {
        var x = xByte / 127.5f - 1f;
        var y = yByte / 127.5f - 1f;
        var z = MathF.Sqrt(MathF.Max(0f, 1f - x * x - y * y));
        return new Color32(xByte, yByte, (byte)Math.Round((z * 0.5f + 0.5f) * 255f), 255);
    }

    private static byte Clamp(int v) => (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
}

using MeshTopologyToolkit.Dds;

namespace MeshTopologyToolkit.Bsp;

/// <summary>Decodes the largest mip of the first frame of a Valve Texture Format (VTF 7.0 - 7.5) file into RGBA pixels.</summary>
internal static class VtfDecoder
{
    private const int FlagEnvMap = 0x4000;

    private enum Format
    {
        Rgba8888 = 0, Abgr8888 = 1, Rgb888 = 2, Bgr888 = 3, Rgb565 = 4, I8 = 5, Ia88 = 6, P8 = 7, A8 = 8,
        Rgb888Bluescreen = 9, Bgr888Bluescreen = 10, Argb8888 = 11, Bgra8888 = 12, Dxt1 = 13, Dxt3 = 14, Dxt5 = 15,
        Bgrx8888 = 16, Bgr565 = 17, Bgrx5551 = 18, Bgra4444 = 19, Dxt1OneBitAlpha = 20, Bgra5551 = 21,
    }

    /// <summary>The result of <see cref="TryDecode"/>.</summary>
    public static bool TryDecode(byte[] data, out int width, out int height, out Color32[] pixels, out bool hasAlpha)
    {
        width = height = 0;
        pixels = Array.Empty<Color32>();
        hasAlpha = false;
        if (data.Length < 64 || data[0] != 'V' || data[1] != 'T' || data[2] != 'F' || data[3] != 0) return false;

        var major = BitConverter.ToUInt32(data, 4);
        var minor = BitConverter.ToUInt32(data, 8);
        if (major != 7 || minor > 5) return false;
        var headerSize = (int)BitConverter.ToUInt32(data, 12);
        width = BitConverter.ToUInt16(data, 16);
        height = BitConverter.ToUInt16(data, 18);
        var flags = BitConverter.ToUInt32(data, 20);
        var frames = Math.Max(1, (int)BitConverter.ToUInt16(data, 24));
        var format = (Format)BitConverter.ToInt32(data, 52);
        int mipCount = Math.Max(1, (int)data[56]);
        var lowFormat = BitConverter.ToInt32(data, 57);
        int lowW = data[61], lowH = data[62];
        if (width <= 0 || height <= 0 || headerSize < 64 || headerSize > data.Length) return false;

        long imageStart;
        if (minor >= 3)
        {
            // Resource dictionary: tag(3) flags(1) offset(4); tag 0x30 is the high resolution image.
            if (data.Length < 80) return false;
            var count = (int)BitConverter.ToUInt32(data, 68);
            imageStart = -1;
            for (int i = 0; i < count && 80 + i * 8 + 8 <= data.Length; ++i)
            {
                var o = 80 + i * 8;
                if (data[o] == 0x30 && data[o + 1] == 0 && data[o + 2] == 0)
                {
                    imageStart = BitConverter.ToUInt32(data, o + 4);
                    break;
                }
            }
            if (imageStart < 0) return false;
        }
        else
        {
            imageStart = headerSize;
            if (lowW > 0 && lowH > 0 && lowFormat >= 0)
                imageStart += ImageSize((Format)lowFormat, lowW, lowH);
        }

        var faces = (flags & FlagEnvMap) != 0 ? 6 : 1;

        // Mips are stored smallest first, then frames, then faces.
        long offset = imageStart;
        for (int mip = mipCount - 1; mip >= 1; --mip)
            offset += ImageSize(format, Math.Max(1, width >> mip), Math.Max(1, height >> mip)) * frames * faces;

        var size = ImageSize(format, width, height);
        if (size <= 0 || offset < 0 || offset + size > data.Length) return false;

        pixels = new Color32[width * height];
        if (!Decode(format, data, (int)offset, width, height, pixels, out hasAlpha)) return false;
        return true;
    }

    private static long ImageSize(Format format, int w, int h)
    {
        switch (format)
        {
            case Format.Dxt1:
            case Format.Dxt1OneBitAlpha:
                return (long)((w + 3) / 4) * ((h + 3) / 4) * 8;
            case Format.Dxt3:
            case Format.Dxt5:
                return (long)((w + 3) / 4) * ((h + 3) / 4) * 16;
            case Format.Rgba8888: case Format.Abgr8888: case Format.Argb8888: case Format.Bgra8888: case Format.Bgrx8888:
                return (long)w * h * 4;
            case Format.Rgb888: case Format.Bgr888: case Format.Rgb888Bluescreen: case Format.Bgr888Bluescreen:
                return (long)w * h * 3;
            case Format.Rgb565: case Format.Bgr565: case Format.Bgrx5551: case Format.Bgra4444: case Format.Bgra5551: case Format.Ia88:
                return (long)w * h * 2;
            case Format.I8: case Format.P8: case Format.A8:
                return (long)w * h;
            default:
                return -1;
        }
    }

    private static bool Decode(Format format, byte[] d, int o, int w, int h, Color32[] px, out bool hasAlpha)
    {
        hasAlpha = false;
        var count = w * h;
        switch (format)
        {
            case Format.Dxt1:
            case Format.Dxt1OneBitAlpha:
                DecodeBc(d, o, w, h, px, 8, out hasAlpha);
                return true;
            case Format.Dxt3:
                DecodeBc(d, o, w, h, px, 16, out _, dxt5: false);
                hasAlpha = true;
                return true;
            case Format.Dxt5:
                DecodeBc(d, o, w, h, px, 16, out _, dxt5: true);
                hasAlpha = true;
                return true;
            case Format.Rgba8888:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 4], d[o + i * 4 + 1], d[o + i * 4 + 2], d[o + i * 4 + 3]);
                hasAlpha = true;
                return true;
            case Format.Abgr8888:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 4 + 3], d[o + i * 4 + 2], d[o + i * 4 + 1], d[o + i * 4]);
                hasAlpha = true;
                return true;
            case Format.Argb8888:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 4 + 1], d[o + i * 4 + 2], d[o + i * 4 + 3], d[o + i * 4]);
                hasAlpha = true;
                return true;
            case Format.Bgra8888:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 4 + 2], d[o + i * 4 + 1], d[o + i * 4], d[o + i * 4 + 3]);
                hasAlpha = true;
                return true;
            case Format.Bgrx8888:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 4 + 2], d[o + i * 4 + 1], d[o + i * 4], 255);
                return true;
            case Format.Rgb888:
            case Format.Rgb888Bluescreen:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 3], d[o + i * 3 + 1], d[o + i * 3 + 2], 255);
                return true;
            case Format.Bgr888:
            case Format.Bgr888Bluescreen:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 3 + 2], d[o + i * 3 + 1], d[o + i * 3], 255);
                return true;
            case Format.Rgb565:
                for (int i = 0; i < count; ++i)
                {
                    int v = d[o + i * 2] | (d[o + i * 2 + 1] << 8);
                    px[i] = FromRgb565(v);
                }
                return true;
            case Format.Bgr565:
                for (int i = 0; i < count; ++i)
                {
                    int v = d[o + i * 2] | (d[o + i * 2 + 1] << 8);
                    var c = FromRgb565(v);
                    px[i] = new Color32(c.B, c.G, c.R, 255);
                }
                return true;
            case Format.Bgrx5551:
            case Format.Bgra5551:
                for (int i = 0; i < count; ++i)
                {
                    int v = d[o + i * 2] | (d[o + i * 2 + 1] << 8);
                    var b = Expand5((v >> 0) & 31); var g = Expand5((v >> 5) & 31); var r = Expand5((v >> 10) & 31);
                    byte a = format == Format.Bgra5551 && (v & 0x8000) == 0 ? (byte)0 : (byte)255;
                    px[i] = new Color32(r, g, b, a);
                }
                hasAlpha = format == Format.Bgra5551;
                return true;
            case Format.Bgra4444:
                for (int i = 0; i < count; ++i)
                {
                    int v = d[o + i * 2] | (d[o + i * 2 + 1] << 8);
                    px[i] = new Color32((byte)(((v >> 8) & 15) * 17), (byte)(((v >> 4) & 15) * 17), (byte)((v & 15) * 17), (byte)(((v >> 12) & 15) * 17));
                }
                hasAlpha = true;
                return true;
            case Format.I8:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i], d[o + i], d[o + i], 255);
                return true;
            case Format.Ia88:
                for (int i = 0; i < count; ++i) px[i] = new Color32(d[o + i * 2], d[o + i * 2], d[o + i * 2], d[o + i * 2 + 1]);
                hasAlpha = true;
                return true;
            case Format.A8:
                for (int i = 0; i < count; ++i) px[i] = new Color32(255, 255, 255, d[o + i]);
                hasAlpha = true;
                return true;
            default:
                return false;
        }
    }

    private static byte Expand5(int v) => (byte)((v << 3) | (v >> 2));

    private static Color32 FromRgb565(int v) => BlockCompression.FromRgb565(v);

    private static void DecodeBc(byte[] d, int offset, int w, int h, Color32[] px, int blockSize, out bool hasAlpha, bool dxt5 = false)
    {
        var format = blockSize == 8 ? BlockFormat.Bc1WithAlpha : dxt5 ? BlockFormat.Bc3 : BlockFormat.Bc2;
        var decoded = BlockCompression.Decode(d, offset, w, h, format);
        Array.Copy(decoded, px, decoded.Length);
        // Only BC1 reports alpha from its content; BC2/BC3 callers set it themselves.
        hasAlpha = blockSize == 8 && BlockCompression.HasTransparency(decoded);
    }
}

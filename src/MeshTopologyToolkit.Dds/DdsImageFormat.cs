using System.Buffers.Binary;
using BCnEncoder.Decoder;
using BCnEncoder.Shared.ImageFiles;
using CompressionQuality = BCnEncoder.Encoder.CompressionQuality;

namespace MeshTopologyToolkit.Dds;

/// <summary>
/// Reads and writes Direct Draw Surface (.dds) images.
/// Block compressed files (BC1-BC7 including BC4/BC5 and HDR BC6H) are decoded by BCnEncoder.NET. Uncompressed images described by
/// channel masks (8, 16, 24 and 32 bit, including luminance and alpha only), volume textures and files whose mip chain is cut short
/// are read by a built-in reader that also handles the legacy premultiplied DXT2/DXT4. Every mip level and the depth of a volume
/// texture are read; of a cube map or texture array only the first face is read.
/// Writing produces uncompressed 32 bit RGBA, with a legacy or a DX10 header, or - when a <see cref="BlockFormat"/> is given - BCn
/// compressed data. The supplied mip levels are written as they are; no mip maps are generated.
/// </summary>
public class DdsImageFormat : IImageFormat
{
    private const uint DdsMagic = 0x20534444;
    private const uint FourCcDx10 = 0x30315844;
    private const uint DdpfAlphaPixels = 0x00000001;
    private const uint DdpfAlpha = 0x00000002;
    private const uint DdpfFourCc = 0x00000004;
    private const uint DdpfRgb = 0x00000040;
    private const uint DdpfLuminance = 0x00020000;
    private const uint DdsdCaps = 0x00000001;
    private const uint DdsdHeight = 0x00000002;
    private const uint DdsdWidth = 0x00000004;
    private const uint DdsdPitch = 0x00000008;
    private const uint DdsdDepth = 0x00800000;
    private const uint DdsdMipMapCount = 0x00020000;
    private const uint DdsCapsTexture = 0x00001000;
    private const uint DdsCapsComplex = 0x00000008;
    private const uint DdsCapsMipMap = 0x00400000;

    private const uint DxgiRgba8Unorm = 28;
    private const uint DxgiRgba8UnormSrgb = 29;
    private const uint DxgiBc1Unorm = 71;
    private const uint DxgiBc1UnormSrgb = 72;
    private const uint DxgiBc2Unorm = 74;
    private const uint DxgiBc2UnormSrgb = 75;
    private const uint DxgiBc3Unorm = 77;
    private const uint DxgiBc3UnormSrgb = 78;
    private const uint DxgiBc4Unorm = 80;
    private const uint DxgiBc5Unorm = 83;
    private const uint DxgiBgra8Unorm = 87;
    private const uint DxgiBgrx8Unorm = 88;
    private const uint DxgiBgra8UnormSrgb = 91;
    private const uint DxgiBgrx8UnormSrgb = 93;
    private const uint DxgiBc7Unorm = 98;
    private const uint DxgiBc7UnormSrgb = 99;

    private const int HeaderSize = 124;

    private static readonly IReadOnlyList<SupportedExtension> _supportedExtensions = new[] { new SupportedExtension("Direct Draw Surface", ".dds") };
    private readonly bool _preferDx10;
    private readonly BlockFormat _compression;
    private readonly CompressionQuality _quality;

    /// <param name="preferDx10">Write the DX10 extended header instead of the legacy pixel format description. Formats that have no legacy description (BC6H, BC7) always use it.</param>
    /// <param name="compression">Compress written images with this block format. <see cref="BlockFormat.None"/> writes uncompressed 32 bit RGBA.</param>
    /// <param name="quality">Encoder quality used with a block format.</param>
    public DdsImageFormat(bool preferDx10 = false, BlockFormat compression = BlockFormat.None, CompressionQuality quality = CompressionQuality.Balanced)
    {
        _preferDx10 = preferDx10;
        _compression = compression;
        _quality = quality;
    }

    public IReadOnlyList<SupportedExtension> SupportedExtensions => _supportedExtensions;

    public bool TryRead(IFileSystemEntry entry, out ImageContainer image)
    {
        using var stream = entry.OpenRead();
        if (stream == null)
            throw new Exception($"Failed to open stream for entry: {entry?.Name}");

        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return TryRead(memory.ToArray(), out image);
    }

    /// <summary>Decodes a DDS file held in memory. Returns false for a file that is damaged or uses an unsupported pixel format.</summary>
    public static bool TryRead(byte[] data, out ImageContainer image)
    {
        image = new ImageContainer();
        if (!TryParseHeader(data, out var info))
            return false;

        if (!info.PreferBuiltIn && TryReadWithLibrary(data, info, out image))
            return true;

        // The built-in reader copes with what the library rejects: volumes, mask formats, a truncated mip chain.
        if (info.Format == null || !TryReadBuiltIn(data, info, out image))
        {
            image = new ImageContainer();
            return false;
        }

        return true;
    }

    public bool TryWrite(IFileSystemEntry entry, ImageContainer content)
    {
        if (content == null || content.Count == 0)
            return false;

        var baseMip = content[0];
        int width = baseMip.Width;
        int height = baseMip.Height;
        int depth = baseMip.Depth;
        if (width <= 0 || height <= 0 || depth <= 0)
            return false;

        ValidateMipMaps(content, width, height, depth);

        if (_compression != BlockFormat.None)
        {
            if (depth > 1)
                return false;

            // Encode before the entry is opened so a failure does not leave a truncated file behind.
            var file = BuildCompressedFile(content, width, height);
            using var compressedStream = entry.OpenWrite();
            file.Write(compressedStream);
            return true;
        }

        using var stream = entry.OpenWrite();
        using var writer = new BinaryWriter(stream);
        WriteHeader(writer, width, height, depth, content.Count, _preferDx10);
        for (int mipIndex = 0; mipIndex < content.Count; mipIndex++)
            WritePixels(writer, content[mipIndex].GetPixels());
        return true;
    }

    // ---- reading with BCnEncoder.NET ----

    private static bool TryReadWithLibrary(byte[] data, HeaderInfo info, out ImageContainer image)
    {
        image = new ImageContainer();
        try
        {
            var file = DdsFile.Load(new MemoryStream(data));
            var decoder = new BcDecoder();
            decoder.InputOptions.DdsBc1ExpectAlpha = true; // keep BC1 punch-through alpha, as DXT1 files in games rely on it
            if (file.Faces.Count == 0 || !decoder.IsSupportedFormat(file))
                return false;

            // The library does not notice a file that ends early; leave those (truncated mip chains included) to the built-in reader.
            long required = info.DataOffset;
            foreach (var face in file.Faces)
                foreach (var mipMap in face.MipMaps)
                    required += mipMap.SizeInBytes;
            if (required > data.Length)
                return false;

            var mipSizes = file.Faces[0].MipMaps.Select(m => ((int)m.Width, (int)m.Height)).ToList();
            var mips = decoder.IsHdrFormat(file)
                ? BlockCompression.ToMipMaps(decoder.DecodeAllMipMapsHdr(file), mipSizes)
                : BlockCompression.ToMipMaps(decoder.DecodeAllMipMaps(file), mipSizes, info.Premultiplied);
            if (mips.Length == 0)
                return false;

            image = new ImageContainer(mips);
            return true;
        }
        catch (Exception)
        {
            // Not something the library reads; let the built-in reader have a go.
            return false;
        }
    }

    // ---- reading with the built-in reader ----

    private static bool TryReadBuiltIn(byte[] data, HeaderInfo info, out ImageContainer image)
    {
        image = new ImageContainer();
        var format = info.Format!;
        var mipMaps = new IImageMipMap[info.MipCount];
        var position = info.DataOffset;
        int width = info.Width, height = info.Height, depth = info.Depth;
        for (int mip = 0; mip < info.MipCount; mip++)
        {
            var size = format.LevelSize(width, height, depth);
            if (size < 0 || position + size > data.Length)
            {
                // A truncated mip chain still gives the levels that are there.
                if (mip == 0)
                    return false;
                Array.Resize(ref mipMaps, mip);
                break;
            }

            var pixels = new Color32[width * height * depth];
            format.Decode(data, position, width, height, depth, pixels);
            mipMaps[mip] = new LDRImageMipMap(width, height, depth, pixels);
            position += size;
            width = Math.Max(1, width >> 1);
            height = Math.Max(1, height >> 1);
            depth = Math.Max(1, depth >> 1);
        }

        image = new ImageContainer(mipMaps);
        return true;
    }

    private sealed class PixelFormat
    {
        public Func<int, int, int, int> LevelSize = (w, h, d) => -1;
        public Action<byte[], int, int, int, int, Color32[]> Decode = (data, offset, w, h, d, pixels) => { };
    }

    private sealed class HeaderInfo
    {
        public int Width, Height, Depth, MipCount, DataOffset;

        /// <summary>The built-in decoder for the pixel format, or null when only the library can read it.</summary>
        public PixelFormat? Format;

        /// <summary>DXT2/DXT4: the colors were stored premultiplied by alpha.</summary>
        public bool Premultiplied;

        /// <summary>Volume textures and channel mask formats are not the library's strength.</summary>
        public bool PreferBuiltIn;
    }

    private static bool TryParseHeader(byte[] data, out HeaderInfo info)
    {
        info = null!;
        if (data.Length < 4 + HeaderSize || BinaryPrimitives.ReadUInt32LittleEndian(data) != DdsMagic)
            return false;

        uint U(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4 + offset));
        if (U(0) != HeaderSize || U(72) != 32)
            return false;

        var flags = U(4);
        var height = U(8);
        var width = U(12);
        if (width == 0 || height == 0 || width > 65536 || height > 65536)
            return false;

        var depth = (flags & DdsdDepth) != 0 && U(20) > 0 ? U(20) : 1;
        var mipCount = (flags & DdsdMipMapCount) != 0 && U(24) > 0 ? U(24) : 1;
        if (depth > 65536 || mipCount > 32)
            return false;

        var pfFlags = U(76);
        var fourCc = U(80);
        var bits = U(84);
        var offset = 4 + HeaderSize;
        PixelFormat? format;
        var premultiplied = false;
        var preferBuiltIn = depth > 1;
        if ((pfFlags & DdpfFourCc) != 0)
        {
            if (fourCc == FourCcDx10)
            {
                if (data.Length < offset + 20)
                    return false;
                var dxgi = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset));
                offset += 20;
                format = FromDxgi(dxgi, out var maskFormat);
                preferBuiltIn |= maskFormat;
            }
            else
            {
                format = fourCc switch
                {
                    0x31545844 => BlockFormatReader(BlockFormat.Bc1WithAlpha, false), // DXT1
                    0x32545844 => BlockFormatReader(BlockFormat.Bc2, true), // DXT2 (premultiplied)
                    0x33545844 => BlockFormatReader(BlockFormat.Bc2, false), // DXT3
                    0x34545844 => BlockFormatReader(BlockFormat.Bc3, true), // DXT4 (premultiplied)
                    0x35545844 => BlockFormatReader(BlockFormat.Bc3, false), // DXT5
                    0x31495441 or 0x55344342 => BlockFormatReader(BlockFormat.Bc4, false), // ATI1, BC4U
                    0x32495441 or 0x55354342 => BlockFormatReader(BlockFormat.Bc5, false), // ATI2, BC5U
                    _ => null,
                };
                premultiplied = fourCc == 0x32545844 || fourCc == 0x34545844;
            }
        }
        else if ((pfFlags & (DdpfRgb | DdpfLuminance | DdpfAlpha)) != 0 && (bits == 8 || bits == 16 || bits == 24 || bits == 32))
        {
            format = MaskFormat((int)bits / 8, pfFlags, U(88), U(92), U(96), U(100));
            preferBuiltIn = true;
        }
        else
        {
            format = null;
            preferBuiltIn = true;
        }

        info = new HeaderInfo
        {
            Width = (int)width,
            Height = (int)height,
            Depth = (int)depth,
            MipCount = (int)mipCount,
            DataOffset = offset,
            Format = format,
            Premultiplied = premultiplied,
            PreferBuiltIn = preferBuiltIn,
        };
        return true;
    }

    /// <param name="maskFormat">The format is an uncompressed one that the built-in reader handles better than the library.</param>
    private static PixelFormat? FromDxgi(uint dxgi, out bool maskFormat)
    {
        maskFormat = true;
        switch (dxgi)
        {
            case DxgiRgba8Unorm:
            case DxgiRgba8UnormSrgb:
                return MaskFormat(4, DdpfRgb | DdpfAlphaPixels, 0x000000FF, 0x0000FF00, 0x00FF0000, 0xFF000000);
            case DxgiBgra8Unorm:
            case DxgiBgra8UnormSrgb:
                return MaskFormat(4, DdpfRgb | DdpfAlphaPixels, 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000);
            case DxgiBgrx8Unorm:
            case DxgiBgrx8UnormSrgb:
                return MaskFormat(4, DdpfRgb, 0x00FF0000, 0x0000FF00, 0x000000FF, 0);
        }

        maskFormat = false;
        switch (dxgi)
        {
            case DxgiBc1Unorm:
            case DxgiBc1UnormSrgb:
                return BlockFormatReader(BlockFormat.Bc1WithAlpha, false);
            case DxgiBc2Unorm:
            case DxgiBc2UnormSrgb:
                return BlockFormatReader(BlockFormat.Bc2, false);
            case DxgiBc3Unorm:
            case DxgiBc3UnormSrgb:
                return BlockFormatReader(BlockFormat.Bc3, false);
            case DxgiBc4Unorm:
                return BlockFormatReader(BlockFormat.Bc4, false);
            case DxgiBc5Unorm:
                return BlockFormatReader(BlockFormat.Bc5, false);
            case DxgiBc7Unorm:
            case DxgiBc7UnormSrgb:
                return BlockFormatReader(BlockFormat.Bc7, false);
            default:
                return null;
        }
    }

    private static PixelFormat BlockFormatReader(BlockFormat blockFormat, bool premultiplied)
    {
        return new PixelFormat
        {
            LevelSize = (w, h, d) => BlockCompression.LevelSize(blockFormat, w, h) * d,
            Decode = (data, offset, w, h, d, pixels) =>
            {
                var slice = BlockCompression.LevelSize(blockFormat, w, h);
                for (int z = 0; z < d; z++)
                {
                    var layer = BlockCompression.Decode(data, offset + z * slice, w, h, blockFormat);
                    Array.Copy(layer, 0, pixels, z * w * h, layer.Length);
                }

                if (premultiplied)
                    BlockCompression.Unpremultiply(pixels);
            },
        };
    }

    private static PixelFormat? MaskFormat(int bytesPerPixel, uint flags, uint r, uint g, uint b, uint a)
    {
        var luminance = (flags & DdpfLuminance) != 0;
        var alphaOnly = (flags & DdpfAlpha) != 0 && (flags & (DdpfRgb | DdpfLuminance)) == 0;
        if (alphaOnly && a == 0)
            a = bytesPerPixel >= 4 ? 0xFFFFFFFFu : (1u << (bytesPerPixel * 8)) - 1;
        if (!alphaOnly && r == 0 && g == 0 && b == 0)
            return null;

        return new PixelFormat
        {
            LevelSize = (w, h, d) => w * h * d * bytesPerPixel,
            Decode = (data, offset, w, h, d, pixels) =>
            {
                for (int i = 0; i < pixels.Length; i++)
                {
                    uint value = 0;
                    for (int k = 0; k < bytesPerPixel; k++)
                        value |= (uint)data[offset + i * bytesPerPixel + k] << (8 * k);

                    if (alphaOnly)
                        pixels[i] = new Color32(255, 255, 255, Extract(value, a, 255));
                    else if (luminance)
                        pixels[i] = new Color32(Extract(value, r, 0), Extract(value, r, 0), Extract(value, r, 0), Extract(value, a, 255));
                    else
                        pixels[i] = new Color32(Extract(value, r, 0), Extract(value, g, 0), Extract(value, b, 0), Extract(value, a, 255));
                }
            },
        };
    }

    private static byte Extract(uint pixel, uint mask, byte defaultValue)
    {
        if (mask == 0)
            return defaultValue;

        int shift = 0;
        uint shiftedMask = mask;
        while ((shiftedMask & 1) == 0)
        {
            shiftedMask >>= 1;
            shift++;
        }

        uint value = (pixel & mask) >> shift;
        return (byte)((value * 255u + shiftedMask / 2u) / shiftedMask);
    }

    // ---- writing ----

    private DdsFile BuildCompressedFile(ImageContainer content, int width, int height)
    {
        var (header, dx10) = DdsHeader.InitializeCompressed(width, height, ToDxgiFormat(_compression), _preferDx10);
        var file = header.ddsPixelFormat.IsDxt10Format ? new DdsFile(header, dx10) : new DdsFile(header);

        var mipCount = content.Count;
        var levels = new byte[mipCount][];
        for (int i = 0; i < mipCount; i++)
            levels[i] = BlockCompression.Encode(content[i], _compression, _quality);

        file.header.dwMipMapCount = (uint)mipCount;
        if (mipCount > 1)
        {
            file.header.dwFlags |= HeaderFlags.DdsdMipmapcount;
            file.header.dwCaps |= HeaderCaps.DdscapsComplex | HeaderCaps.DdscapsMipmap;
        }

        var face = new DdsFace((uint)width, (uint)height, (uint)levels[0].Length, mipCount);
        for (int i = 0; i < mipCount; i++)
            face.MipMaps[i] = new DdsMipMap(levels[i], (uint)content[i].Width, (uint)content[i].Height);
        file.Faces.Add(face);
        return file;
    }

    private static DxgiFormat ToDxgiFormat(BlockFormat format)
    {
        switch (format)
        {
            case BlockFormat.Bc1:
            case BlockFormat.Bc1WithAlpha: return DxgiFormat.DxgiFormatBc1Unorm;
            case BlockFormat.Bc2: return DxgiFormat.DxgiFormatBc2Unorm;
            case BlockFormat.Bc3: return DxgiFormat.DxgiFormatBc3Unorm;
            case BlockFormat.Bc4: return DxgiFormat.DxgiFormatBc4Unorm;
            case BlockFormat.Bc5: return DxgiFormat.DxgiFormatBc5Unorm;
            case BlockFormat.Bc6H: return DxgiFormat.DxgiFormatBc6HUf16;
            case BlockFormat.Bc7: return DxgiFormat.DxgiFormatBc7Unorm;
            default: throw new ArgumentOutOfRangeException(nameof(format));
        }
    }

    private static void WriteHeader(BinaryWriter writer, int width, int height, int depth, int mipCount, bool preferDx10)
    {
        uint flags = DdsdCaps | DdsdHeight | DdsdWidth | DdsdPitch;
        uint caps = DdsCapsTexture;
        if (depth > 1)
            flags |= DdsdDepth;
        if (mipCount > 1)
        {
            flags |= DdsdMipMapCount;
            caps |= DdsCapsComplex | DdsCapsMipMap;
        }

        writer.Write(DdsMagic);
        writer.Write((uint)HeaderSize);
        writer.Write(flags);
        writer.Write((uint)height);
        writer.Write((uint)width);
        writer.Write((uint)(width * 4));
        writer.Write((uint)(depth > 1 ? depth : 0));
        writer.Write((uint)(mipCount > 1 ? mipCount : 0));
        for (int i = 0; i < 11; i++)
            writer.Write(0u);

        // Pixel format: size, flags, fourCC, bit count, R, G, B, A masks.
        if (preferDx10)
        {
            writer.Write(32u);
            writer.Write(DdpfFourCc);
            writer.Write(FourCcDx10);
            for (int i = 0; i < 5; i++)
                writer.Write(0u);
        }
        else
        {
            writer.Write(32u);
            writer.Write(DdpfRgb | DdpfAlphaPixels);
            writer.Write(0u);
            writer.Write(32u);
            writer.Write(0x000000FFu);
            writer.Write(0x0000FF00u);
            writer.Write(0x00FF0000u);
            writer.Write(0xFF000000u);
        }

        writer.Write(caps);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write(0u);

        if (preferDx10)
        {
            writer.Write(DxgiRgba8Unorm);
            writer.Write(3u); // texture 2D
            writer.Write(0u);
            writer.Write(1u);
            writer.Write(0u);
        }
    }

    private static void ValidateMipMaps(ImageContainer content, int width, int height, int depth)
    {
        for (int mipIndex = 0; mipIndex < content.Count; mipIndex++)
        {
            var mip = content[mipIndex];
            if (mip.Width != width || mip.Height != height || mip.Depth != depth)
                throw new InvalidOperationException($"Mip {mipIndex} dimensions do not match the expected DDS mip chain.");
            if (mip.GetPixels().Count != width * height * depth)
                throw new InvalidOperationException($"Mip {mipIndex} pixel count does not match its dimensions.");

            width = Math.Max(1, width >> 1);
            height = Math.Max(1, height >> 1);
            depth = Math.Max(1, depth >> 1);
        }
    }

    private static void WritePixels(BinaryWriter writer, IReadOnlyList<Color32> pixels)
    {
        for (int i = 0; i < pixels.Count; i++)
        {
            var pixel = pixels[i];
            writer.Write(pixel.R);
            writer.Write(pixel.G);
            writer.Write(pixel.B);
            writer.Write(pixel.A);
        }
    }
}

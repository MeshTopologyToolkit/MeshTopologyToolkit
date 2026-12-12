using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using BCnEncoder.Shared.ImageFiles;
using CompressionQuality = BCnEncoder.Encoder.CompressionQuality;

namespace MeshTopologyToolkit.Dds;

/// <summary>
/// Reads and writes Khronos Texture version 1 (.ktx) images with BCnEncoder.NET: uncompressed 8 bit formats and BC1-BC7 including HDR BC6H.
/// KTX2 files are not supported. Every mip level is read; of a cube map only the first face is read, and volume textures and arrays are rejected.
/// Writing produces uncompressed 32 bit RGBA, or - when a <see cref="BlockFormat"/> is given - BCn compressed data. The supplied mip levels
/// are written as they are; no mip maps are generated.
/// </summary>
public class KtxImageFormat : IImageFormat
{
    private static readonly IReadOnlyList<SupportedExtension> _supportedExtensions = new[] { new SupportedExtension("Khronos Texture", ".ktx") };
    private readonly BlockFormat _compression;
    private readonly CompressionQuality _quality;

    /// <param name="compression">Compress written images with this block format. <see cref="BlockFormat.None"/> writes uncompressed 32 bit RGBA.</param>
    /// <param name="quality">Encoder quality used with a block format.</param>
    public KtxImageFormat(BlockFormat compression = BlockFormat.None, CompressionQuality quality = CompressionQuality.Balanced)
    {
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

    /// <summary>Decodes a KTX file held in memory. Returns false for a file that is damaged or uses an unsupported format.</summary>
    public static bool TryRead(byte[] data, out ImageContainer image)
    {
        image = new ImageContainer();
        try
        {
            var file = KtxFile.Load(new MemoryStream(data));
            var decoder = new BcDecoder();
            if (file.MipMaps.Count == 0 || !decoder.IsSupportedFormat(file))
                return false;

            var sizes = file.MipMaps.Select(m => ((int)m.Width, (int)m.Height)).ToList();
            var mips = decoder.IsHdrFormat(file)
                ? BlockCompression.ToMipMaps(decoder.DecodeAllMipMapsHdr(file), sizes)
                : BlockCompression.ToMipMaps(decoder.DecodeAllMipMaps(file), sizes);
            if (mips.Length == 0)
                return false;

            image = new ImageContainer(mips);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public bool TryWrite(IFileSystemEntry entry, ImageContainer content)
    {
        if (content == null || content.Count == 0)
            return false;

        var baseMip = content[0];
        int width = baseMip.Width;
        int height = baseMip.Height;
        if (width <= 0 || height <= 0 || baseMip.Depth != 1)
            return false;

        for (int i = 0; i < content.Count; i++)
        {
            var mip = content[i];
            if (mip.Width != width || mip.Height != height || mip.Depth != 1)
                throw new InvalidOperationException($"Mip {i} dimensions do not match the expected KTX mip chain.");
            if (mip.GetPixels().Count != width * height)
                throw new InvalidOperationException($"Mip {i} pixel count does not match its dimensions.");

            width = Math.Max(1, width >> 1);
            height = Math.Max(1, height >> 1);
        }

        // Encode before the entry is opened so a failure does not leave a truncated file behind.
        var file = BuildFile(content);
        using var stream = entry.OpenWrite();
        file.Write(stream);
        return true;
    }

    private KtxFile BuildFile(ImageContainer content)
    {
        var width = content[0].Width;
        var height = content[0].Height;

        KtxHeader header;
        if (_compression == BlockFormat.None)
        {
            header = KtxHeader.InitializeUncompressed(width, height, GlType.GlUnsignedByte, GlFormat.GlRgba, 1, GlInternalFormat.GlRgba8, GlFormat.GlRgba);
        }
        else
        {
            ToGlFormats(_compression, out var internalFormat, out var baseFormat);
            header = KtxHeader.InitializeCompressed(width, height, internalFormat, baseFormat);
        }

        header.NumberOfMipmapLevels = (uint)content.Count;
        var file = new KtxFile(header);
        for (int i = 0; i < content.Count; i++)
        {
            var mip = content[i];
            var data = _compression == BlockFormat.None ? ToRgbaBytes(mip) : BlockCompression.Encode(mip, _compression, _quality);
            var level = new KtxMipmap((uint)data.Length, (uint)mip.Width, (uint)mip.Height, 1);
            level.Faces[0] = new KtxMipFace(data, (uint)mip.Width, (uint)mip.Height);
            file.MipMaps.Add(level);
        }

        return file;
    }

    private static byte[] ToRgbaBytes(IImageMipMap mip)
    {
        var pixels = mip.GetPixels();
        var bytes = new byte[pixels.Count * 4];
        for (int i = 0; i < pixels.Count; i++)
        {
            bytes[i * 4] = pixels[i].R;
            bytes[i * 4 + 1] = pixels[i].G;
            bytes[i * 4 + 2] = pixels[i].B;
            bytes[i * 4 + 3] = pixels[i].A;
        }
        return bytes;
    }

    private static void ToGlFormats(BlockFormat format, out GlInternalFormat internalFormat, out GlFormat baseFormat)
    {
        switch (format)
        {
            case BlockFormat.Bc1:
                internalFormat = GlInternalFormat.GlCompressedRgbS3TcDxt1Ext;
                baseFormat = GlFormat.GlRgb;
                break;
            case BlockFormat.Bc1WithAlpha:
                internalFormat = GlInternalFormat.GlCompressedRgbaS3TcDxt1Ext;
                baseFormat = GlFormat.GlRgba;
                break;
            case BlockFormat.Bc2:
                internalFormat = GlInternalFormat.GlCompressedRgbaS3TcDxt3Ext;
                baseFormat = GlFormat.GlRgba;
                break;
            case BlockFormat.Bc3:
                internalFormat = GlInternalFormat.GlCompressedRgbaS3TcDxt5Ext;
                baseFormat = GlFormat.GlRgba;
                break;
            case BlockFormat.Bc4:
                internalFormat = GlInternalFormat.GlCompressedRedRgtc1Ext;
                baseFormat = GlFormat.GlRed;
                break;
            case BlockFormat.Bc5:
                internalFormat = GlInternalFormat.GlCompressedRedGreenRgtc2Ext;
                baseFormat = GlFormat.GlRg;
                break;
            case BlockFormat.Bc6H:
                internalFormat = GlInternalFormat.GlCompressedRgbBptcUnsignedFloatArb;
                baseFormat = GlFormat.GlRgb;
                break;
            case BlockFormat.Bc7:
                internalFormat = GlInternalFormat.GlCompressedRgbaBptcUnormArb;
                baseFormat = GlFormat.GlRgba;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format));
        }
    }
}

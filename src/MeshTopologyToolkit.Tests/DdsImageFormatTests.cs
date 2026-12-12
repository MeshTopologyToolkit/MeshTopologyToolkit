using System.Numerics;
using MeshTopologyToolkit.Dds;

namespace MeshTopologyToolkit.Tests;

public class DdsImageFormatTests
{
    [Fact]
    public void TryWrite_AndTryRead_RoundTripsLegacyDds()
    {
        var format = new DdsImageFormat(false);
        var source = new ImageContainer(new LDRImageMipMap(2, 1, 1, new[]
        {
            new Color32(1, 2, 3, 4),
            new Color32(10, 20, 30, 40),
        }));

        using var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, "legacy.dds"), source));

        Assert.True(format.TryRead(new StreamFileSystemEntry(() => new MemoryStream(stream.ToArray()), "legacy.dds"), out var image));

        Assert.Single(image);
        Assert.Equal(2, image[0].Width);
        Assert.Equal(1, image[0].Height);
        Assert.Equal(1, image[0].Depth);
        Assert.Equal(new Color32(1, 2, 3, 4), image[0].GetPixels()[0]);
        Assert.Equal(new Color32(10, 20, 30, 40), image[0].GetPixels()[1]);
    }

    [Fact]
    public void TryWrite_AndTryRead_RoundTripsDx10Dds()
    {
        var format = new DdsImageFormat(true);
        var source = new ImageContainer(new LDRImageMipMap(2, 1, 1, new[]
        {
            new Color32(11, 12, 13, 14),
            new Color32(21, 22, 23, 24),
        }));

        using var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, "dx10.dds"), source));

        Assert.True(format.TryRead(new StreamFileSystemEntry(() => new MemoryStream(stream.ToArray()), "dx10.dds"), out var image));

        Assert.Single(image);
        Assert.Equal(2, image[0].Width);
        Assert.Equal(1, image[0].Height);
        Assert.Equal(new Color32(11, 12, 13, 14), image[0].GetPixels()[0]);
        Assert.Equal(new Color32(21, 22, 23, 24), image[0].GetPixels()[1]);
    }

    /// <summary>A DDS file: magic, a 124 byte header with the given pixel format, then the data.</summary>
    private static byte[] DdsFile(int width, int height, int mips, uint pfFlags, uint fourCc, uint bits, uint r, uint g, uint b, uint a, byte[] data, byte[]? dx10 = null)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(0x20534444u);
        w.Write(124u);
        w.Write(0x1007u | (mips > 1 ? 0x20000u : 0));
        w.Write((uint)height);
        w.Write((uint)width);
        w.Write(0u);
        w.Write(0u);
        w.Write((uint)mips);
        for (int i = 0; i < 11; i++) w.Write(0u);
        w.Write(32u); w.Write(pfFlags); w.Write(fourCc); w.Write(bits); w.Write(r); w.Write(g); w.Write(b); w.Write(a);
        w.Write(0x1000u); w.Write(0u); w.Write(0u); w.Write(0u); w.Write(0u);
        if (dx10 != null) w.Write(dx10);
        w.Write(data);
        return ms.ToArray();
    }

    private static uint FourCc(string s) => s[0] | (uint)s[1] << 8 | (uint)s[2] << 16 | (uint)s[3] << 24;

    [Fact]
    public void ReadsDxt1WithEveryMipLevel()
    {
        // One 4x4 block, red (0xF800) and blue (0x001F), all pixels use index 0 = red; the 2x2 and 1x1 levels are blocks too.
        byte[] block = { 0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0 };
        var data = block.Concat(block).Concat(block).ToArray();
        var file = DdsFile(4, 4, 3, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, data);

        Assert.True(DdsImageFormat.TryRead(file, out var image));
        Assert.Equal(3, image.Count);
        Assert.Equal((4, 4), (image[0].Width, image[0].Height));
        Assert.Equal((2, 2), (image[1].Width, image[1].Height));
        Assert.Equal((1, 1), (image[2].Width, image[2].Height));
        Assert.All(image[0].GetPixels(), p => Assert.Equal(new Color32(255, 0, 0, 255), p));
        Assert.Equal(new Color32(255, 0, 0, 255), image[2].GetPixels()[0]);
    }

    [Fact]
    public void ReadsDxt5Alpha()
    {
        // Alpha endpoints 255 and 0 with all indices 0 (255), then a color block of pure green.
        byte[] block = { 255, 0, 0, 0, 0, 0, 0, 0, 0xE0, 0x07, 0xE0, 0x07, 0, 0, 0, 0 };
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("DXT5"), 0, 0, 0, 0, 0, block), out var image));
        Assert.Equal(new Color32(0, 255, 0, 255), image[0].GetPixels()[5]);
    }

    [Fact]
    public void ReadsBc1ThroughTheDx10Header()
    {
        byte[] block = { 0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0 };
        byte[] dx10 = BitConverter.GetBytes(71u).Concat(BitConverter.GetBytes(3u)).Concat(BitConverter.GetBytes(0u)).Concat(BitConverter.GetBytes(1u)).Concat(BitConverter.GetBytes(0u)).ToArray();
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, 0x30315844, 0, 0, 0, 0, 0, block, dx10), out var image));
        Assert.Equal(new Color32(255, 0, 0, 255), image[0].GetPixels()[0]);
    }

    [Fact]
    public void ReadsSixteenBitAndLuminanceImages()
    {
        // R5G6B5: white and pure red.
        var rgb565 = BitConverter.GetBytes((ushort)0xFFFF).Concat(BitConverter.GetBytes((ushort)0xF800)).ToArray();
        Assert.True(DdsImageFormat.TryRead(DdsFile(2, 1, 1, 0x40, 0, 16, 0xF800, 0x07E0, 0x001F, 0, rgb565), out var image));
        Assert.Equal(new Color32(255, 255, 255, 255), image[0].GetPixels()[0]);
        Assert.Equal(new Color32(255, 0, 0, 255), image[0].GetPixels()[1]);

        Assert.True(DdsImageFormat.TryRead(DdsFile(2, 1, 1, 0x20000, 0, 8, 0xFF, 0, 0, 0, new byte[] { 0, 128 }), out var gray));
        Assert.Equal(new Color32(128, 128, 128, 255), gray[0].GetPixels()[1]);
    }

    [Fact]
    public void RejectsDamagedAndUnsupportedFiles()
    {
        Assert.False(DdsImageFormat.TryRead(new byte[10], out _));
        Assert.False(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("YUY2"), 0, 0, 0, 0, 0, new byte[16]), out _));
        // Truncated data: the base level is missing.
        Assert.False(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, new byte[4]), out _));
        // A truncated mip chain keeps the levels that are present.
        byte[] block = new byte[8];
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 3, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, block), out var image));
        Assert.Single(image);
    }

    // ---- block compression through BCnEncoder.NET ----

    /// <summary>A point on a single color line, which is what a BCn block palette can represent. The step differs along x and y, so a flip or transpose is detected.</summary>
    private static Color32 Ramp(float t, byte alpha) => new Color32((byte)(255 - 255 * t), (byte)(40 + 160 * t), (byte)(255 * t), alpha);

    private static ImageContainer Gradient(int size, bool withMips)
    {
        var mips = new List<IImageMipMap>();
        for (int s = size; ; s = Math.Max(1, s / 2))
        {
            var pixels = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    pixels[y * s + x] = Ramp((2f * x + y) / (3f * Math.Max(1, s - 1)), (byte)(255 - x * 100 / Math.Max(1, s - 1)));
            mips.Add(new LDRImageMipMap(s, s, 1, pixels));
            if (!withMips || s == 1)
                break;
        }
        return new ImageContainer(mips.ToArray());
    }

    private static byte[] Write(IImageFormat format, ImageContainer image, string name)
    {
        using var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, name), image));
        return stream.ToArray();
    }

    // Tolerances come from measured encoder error: the 4x4 level is one block spanning the whole ramp (BC1/2/3 palette step ~85, so up to ~29 off);
    // BC7 also trades RGB precision for the alpha ramp. A flipped or transposed decode would be off by 100 or more.
    [Theory]
    [InlineData(BlockFormat.Bc1, false, 40)]
    [InlineData(BlockFormat.Bc2, false, 40)]
    [InlineData(BlockFormat.Bc3, false, 40)]
    [InlineData(BlockFormat.Bc7, false, 16)]
    [InlineData(BlockFormat.Bc7, true, 16)]
    public void CompressedRoundTripKeepsMipsAndColors(BlockFormat compression, bool dx10, int tolerance)
    {
        var source = Gradient(16, true);
        var bytes = Write(new DdsImageFormat(dx10, compression), source, "c.dds");

        Assert.True(DdsImageFormat.TryRead(bytes, out var image));
        Assert.Equal(source.Count, image.Count);
        for (int i = 0; i < source.Count; i++)
        {
            Assert.Equal((source[i].Width, source[i].Height), (image[i].Width, image[i].Height));
            var expected = source[i].GetPixels();
            var actual = image[i].GetPixels();
            for (int p = 0; p < expected.Count; p++)
            {
                Assert.InRange(Math.Abs(expected[p].R - actual[p].R), 0, tolerance);
                Assert.InRange(Math.Abs(expected[p].G - actual[p].G), 0, tolerance);
                Assert.InRange(Math.Abs(expected[p].B - actual[p].B), 0, tolerance);
            }
        }
    }

    [Fact]
    public void Bc1WithAlphaKeepsPunchThroughTransparency()
    {
        // BC1 has 1 bit alpha: the left half is opaque, the right half fully transparent.
        var pixels = new Color32[8 * 8];
        for (int y = 0; y < 8; y++)
            for (int x = 0; x < 8; x++)
                pixels[y * 8 + x] = x < 4 ? new Color32(200, 100, 50, 255) : new Color32(0, 0, 0, 0);
        var bytes = Write(new DdsImageFormat(false, BlockFormat.Bc1WithAlpha), new ImageContainer(new LDRImageMipMap(8, 8, 1, pixels)), "a.dds");

        Assert.True(DdsImageFormat.TryRead(bytes, out var image));
        var actual = image[0].GetPixels();
        Assert.Equal(255, actual[0].A);
        Assert.Equal(0, actual[7].A);
        Assert.Equal(255, actual[7 * 8].A);
        Assert.Equal(0, actual[7 * 8 + 7].A);
    }

    [Fact]
    public void ReadsDxt1ThreeColorBlocksAsPunchThrough()
    {
        // c0 <= c1 selects the 3 color mode where index 3 is transparent; every pixel uses index 3.
        byte[] block = { 0x00, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF };
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, block), out var image));
        Assert.All(image[0].GetPixels(), p => Assert.Equal(0, p.A));
    }

    [Fact]
    public void Bc5RoundTripKeepsTheTwoChannels()
    {
        var source = Gradient(8, false);
        var bytes = Write(new DdsImageFormat(false, BlockFormat.Bc5), source, "n.dds");

        Assert.True(DdsImageFormat.TryRead(bytes, out var image));
        var expected = source[0].GetPixels();
        var actual = image[0].GetPixels();
        for (int p = 0; p < expected.Count; p++)
        {
            Assert.InRange(Math.Abs(expected[p].R - actual[p].R), 0, 12);
            Assert.InRange(Math.Abs(expected[p].G - actual[p].G), 0, 12);
        }
    }

    [Fact]
    public void Bc6hRoundTripIsHdr()
    {
        var pixels = new Vector4[16];
        for (int i = 0; i < pixels.Length; i++)
            pixels[i] = new Vector4(2f + i * 0.1f, 1f + i * 0.2f, 0.5f + i * 0.05f, 1f);
        var source = new ImageContainer(new HDRImageMipMap(4, 4, 1, pixels));
        var bytes = Write(new DdsImageFormat(true, BlockFormat.Bc6H), source, "h.dds");

        Assert.True(DdsImageFormat.TryRead(bytes, out var image));
        Assert.True(image[0].IsHDR);
        var actual = image[0].GetHdrPixels();
        Assert.Equal(16, actual.Count);
        Assert.InRange(actual[0].X, 1.8f, 2.3f);
        Assert.InRange(actual[15].X, 3.2f, 3.8f);
        Assert.True(actual[15].Y > actual[0].Y + 1f);
    }

    [Fact]
    public void ReadsAti2AsTwoChannelBc5()
    {
        // Two alpha-style endpoint blocks (red 255/0, green 0/255) with all indices 0: red = 255, green = 0.
        byte[] block = { 255, 0, 0, 0, 0, 0, 0, 0, 0, 255, 0, 0, 0, 0, 0, 0 };
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("ATI2"), 0, 0, 0, 0, 0, block), out var image));
        Assert.Equal(255, image[0].GetPixels()[0].R);
        Assert.Equal(0, image[0].GetPixels()[0].G);
    }

    [Fact]
    public void Dxt2ColorsAreUnpremultiplied()
    {
        // Explicit alpha 8/15 (136) everywhere and a flat grey color block: DXT2 is premultiplied so it must come out brighter than DXT3.
        var block = new byte[16];
        for (int i = 0; i < 8; i++) block[i] = 0x88;
        block[8] = 0x10; block[9] = 0x84; block[10] = 0x10; block[11] = 0x84;
        var dxt2 = DdsFile(4, 4, 1, 4, FourCc("DXT2"), 0, 0, 0, 0, 0, block);
        var dxt3 = DdsFile(4, 4, 1, 4, FourCc("DXT3"), 0, 0, 0, 0, 0, block);

        Assert.True(DdsImageFormat.TryRead(dxt2, out var premultiplied));
        Assert.True(DdsImageFormat.TryRead(dxt3, out var straight));
        Assert.True(premultiplied[0].GetPixels()[0].R > straight[0].GetPixels()[0].R);
        Assert.Equal(straight[0].GetPixels()[0].A, premultiplied[0].GetPixels()[0].A);
    }

    [Fact]
    public void ReadsCompressedVolumeTextures()
    {
        byte[] red = { 0x00, 0xF8, 0x1F, 0x00, 0, 0, 0, 0 };
        // DXT1 volume of two 4x4 slices: set DDSD_DEPTH (bit 23 of the flags) and a depth of 2.
        var file = DdsFile(4, 4, 1, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, red.Concat(red).ToArray());
        file[4 + 4 + 2] |= 0x80;
        file[4 + 20] = 2;
        Assert.True(DdsImageFormat.TryRead(file, out var image));
        Assert.Equal(2, image[0].Depth);
        Assert.Equal(32, image[0].GetPixels().Count);
    }

    [Fact]
    public void UncompressedWritingIsUnchangedByTheCompressionOptions()
    {
        var source = Gradient(4, false);
        var plain = Write(new DdsImageFormat(false), source, "a.dds");
        var explicitNone = Write(new DdsImageFormat(false, BlockFormat.None), source, "b.dds");
        Assert.Equal(plain, explicitNone);
        Assert.Equal(4 + 124 + 4 * 4 * 4, plain.Length);
    }

    [Fact]
    public void CompressedWritingRejectsVolumes()
    {
        var volume = new ImageContainer(new LDRImageMipMap(4, 4, 2, new Color32[32]));
        using var stream = new MemoryStream();
        Assert.False(new DdsImageFormat(false, BlockFormat.Bc7).TryWrite(new StreamFileSystemEntry(() => stream, "v.dds"), volume));
    }
}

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
        Assert.False(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("ATI2"), 0, 0, 0, 0, 0, new byte[16]), out _));
        // Truncated data: the base level is missing.
        Assert.False(DdsImageFormat.TryRead(DdsFile(4, 4, 1, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, new byte[4]), out _));
        // A truncated mip chain keeps the levels that are present.
        byte[] block = new byte[8];
        Assert.True(DdsImageFormat.TryRead(DdsFile(4, 4, 3, 4, FourCc("DXT1"), 0, 0, 0, 0, 0, block), out var image));
        Assert.Single(image);
    }
}

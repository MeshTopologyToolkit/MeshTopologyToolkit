using MeshTopologyToolkit.Dds;

namespace MeshTopologyToolkit.Tests;

public class KtxImageFormatTests
{
    private static ImageContainer Gradient(int size, int levels)
    {
        var mips = new List<IImageMipMap>();
        for (int level = 0, s = size; level < levels; level++, s = Math.Max(1, s / 2))
        {
            var pixels = new Color32[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    {
                    // A single color line (BCn palettes represent those well) whose step differs along x and y, so a flip or transpose is detected.
                    var t = (2f * x + y) / (3f * Math.Max(1, s - 1));
                    pixels[y * s + x] = new Color32((byte)(255 - 255 * t), (byte)(40 + 160 * t), (byte)(255 * t), 255);
                }
            mips.Add(new LDRImageMipMap(s, s, 1, pixels));
        }
        return new ImageContainer(mips.ToArray());
    }

    private static byte[] Write(KtxImageFormat format, ImageContainer image)
    {
        using var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, "t.ktx"), image));
        return stream.ToArray();
    }

    [Fact]
    public void UncompressedRoundTripIsExact()
    {
        var source = Gradient(4, 3);
        var bytes = Write(new KtxImageFormat(), source);

        Assert.True(KtxImageFormat.TryRead(bytes, out var image));
        Assert.Equal(3, image.Count);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(source[i].Width, image[i].Width);
            Assert.Equal(source[i].GetPixels(), image[i].GetPixels());
        }
    }

    // The 4x4 level is one block spanning the whole color ramp, so BC1/BC3 are up to ~29 off; a flipped or transposed decode would be off by 100 or more.
    [Theory]
    [InlineData(BlockFormat.Bc1, 32)]
    [InlineData(BlockFormat.Bc3, 32)]
    [InlineData(BlockFormat.Bc7, 12)]
    public void CompressedRoundTripKeepsMipsAndColors(BlockFormat compression, int tolerance)
    {
        var source = Gradient(8, 4);
        var bytes = Write(new KtxImageFormat(compression), source);

        Assert.True(KtxImageFormat.TryRead(bytes, out var image));
        Assert.Equal(4, image.Count);
        var expected = source[0].GetPixels();
        var actual = image[0].GetPixels();
        for (int p = 0; p < expected.Count; p++)
        {
            Assert.InRange(Math.Abs(expected[p].R - actual[p].R), 0, tolerance);
            Assert.InRange(Math.Abs(expected[p].G - actual[p].G), 0, tolerance);
        }
    }

    [Fact]
    public void WorksThroughTheFileEntryInterface()
    {
        var format = new KtxImageFormat(BlockFormat.Bc7);
        using var stream = new MemoryStream();
        Assert.True(format.TryWrite(new StreamFileSystemEntry(() => stream, "e.ktx"), Gradient(4, 1)));
        Assert.True(format.TryRead(new StreamFileSystemEntry(() => new MemoryStream(stream.ToArray()), "e.ktx"), out var image));
        Assert.Single(image);
        Assert.Equal(".ktx", Assert.Single(format.SupportedExtensions).Extension);
    }

    [Fact]
    public void RejectsGarbageAndTruncatedFiles()
    {
        Assert.False(KtxImageFormat.TryRead(new byte[10], out _));
        Assert.False(KtxImageFormat.TryRead(new byte[200], out _));
        var bytes = Write(new KtxImageFormat(BlockFormat.Bc7), Gradient(8, 1));
        Assert.False(KtxImageFormat.TryRead(bytes.Take(bytes.Length - 20).ToArray(), out _));
    }
}

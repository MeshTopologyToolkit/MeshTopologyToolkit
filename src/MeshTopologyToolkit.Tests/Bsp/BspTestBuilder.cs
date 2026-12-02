using System.Text;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>
/// Writes a tiny but valid Quake-family BSP: one 64x64 floor quad facing +Z, a 16x16 texture and a 5x5 lightmap.
/// The quad corners go (0,0,0) -> (0,64,0) -> (64,64,0) -> (64,0,0), which is clockwise seen from above like real Quake faces,
/// and the last edge is stored reversed so that negative surfedges are exercised.
/// </summary>
public sealed class BspTestBuilder
{
    public enum Kind { Quake29, Bsp2, HalfLife30 }

    public Kind Variant { get; set; } = Kind.Quake29;
    public string TextureName { get; set; } = "wall";
    public string Entities { get; set; } = "{\n\"classname\" \"worldspawn\"\n}\n";
    public byte LightValue { get; set; } = 64;
    /// <summary>Palette index of the left-most texel column (everything else uses index 5).</summary>
    public byte FirstColumnIndex { get; set; } = 5;
    public int ModelCount { get; set; } = 1;

    public static byte[] QuakePalette()
    {
        var palette = new byte[768];
        for (int i = 0; i < 256; ++i)
        {
            palette[i * 3] = (byte)i;
            palette[i * 3 + 1] = (byte)(255 - i);
            palette[i * 3 + 2] = 7;
        }
        return palette;
    }

    public byte[] Build()
    {
        bool wide = Variant == Kind.Bsp2;
        bool hl = Variant == Kind.HalfLife30;

        // Lumps.
        var lumps = new byte[15][];
        lumps[0] = Encoding.ASCII.GetBytes(Entities + "\0");
        lumps[1] = Concat(F(0, 0, 1), F(0), I(2)); // plane: normal +Z, dist 0, type 2
        lumps[2] = BuildTextures(hl);
        lumps[3] = Concat(V(0, 0, 0), V(0, 64, 0), V(64, 64, 0), V(64, 0, 0));
        lumps[4] = Array.Empty<byte>();
        lumps[5] = Array.Empty<byte>();
        lumps[6] = Concat(F(1, 0, 0), F(0), F(0, 1, 0), F(0), I(0), I(0)); // texinfo: s = x, t = y
        lumps[7] = BuildFace(wide);
        lumps[8] = hl ? Enumerable.Repeat(LightValue, 25 * 3).ToArray() : Enumerable.Repeat(LightValue, 25).ToArray();
        lumps[9] = Array.Empty<byte>();
        lumps[10] = Array.Empty<byte>();
        lumps[11] = Array.Empty<byte>();
        lumps[12] = wide
            ? Concat(I(0), I(0), I(0), I(1), I(1), I(2), I(2), I(3), I(0), I(3)) // edge 0 is a dummy; edge 4 runs v0 -> v3
            : Concat(S(0), S(0), S(0), S(1), S(1), S(2), S(2), S(3), S(0), S(3));
        lumps[13] = Concat(I(1), I(2), I(3), I(-4));
        var models = new List<byte[]>();
        for (int i = 0; i < ModelCount; ++i)
            models.Add(Concat(F(0, 0, 0), F(64, 64, 0), F(0, 0, 0), I(0), I(0), I(0), I(0), I(0), I(0), I(1))); // one face
        lumps[14] = Concat(models.ToArray());

        // Header: version + 15 lumps.
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Variant switch { Kind.HalfLife30 => 30, Kind.Bsp2 => 0x32505342, _ => 29 });
        var offset = 4 + 15 * 8;
        foreach (var lump in lumps)
        {
            w.Write(offset);
            w.Write(lump.Length);
            offset += (lump.Length + 3) & ~3;
        }
        foreach (var lump in lumps)
        {
            w.Write(lump);
            for (int pad = lump.Length; (pad & 3) != 0; ++pad)
                w.Write((byte)0);
        }
        return ms.ToArray();
    }

    private byte[] BuildFace(bool wide)
    {
        // planenum, side, firstedge, numedges, texinfo, styles[4], lightofs
        if (wide)
            return Concat(I(0), I(0), I(0), I(4), I(0), new byte[] { 0, 255, 255, 255 }, I(0));
        return Concat(Sh(0), Sh(0), I(0), Sh(4), Sh(0), new byte[] { 0, 255, 255, 255 }, I(0));
    }

    private byte[] BuildTextures(bool hl)
    {
        const int w = 16, h = 16;
        var name = new byte[16];
        Encoding.ASCII.GetBytes(TextureName, 0, TextureName.Length, name, 0);
        var pixels = new byte[w * h];
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
                pixels[y * w + x] = x == 0 ? FirstColumnIndex : (byte)5;

        var mip1 = new byte[(w / 2) * (h / 2)];
        var mip2 = new byte[(w / 4) * (h / 4)];
        var mip3 = new byte[(w / 8) * (h / 8)];
        var header = 40;
        var miptex = Concat(name, I(w), I(h), I(header), I(header + pixels.Length), I(header + pixels.Length + mip1.Length),
            I(header + pixels.Length + mip1.Length + mip2.Length), pixels, mip1, mip2, mip3);
        if (hl)
        {
            var palette = QuakePalette();
            miptex = Concat(miptex, Sh(256), palette, Sh(0));
        }
        return Concat(I(1), I(8), miptex);
    }

    private static byte[] I(int v) => BitConverter.GetBytes(v);
    private static byte[] S(int v) => BitConverter.GetBytes((ushort)v);
    private static byte[] Sh(int v) => BitConverter.GetBytes((short)v);
    private static byte[] F(params float[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] V(float x, float y, float z) => F(x, y, z);
    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

using System.Text;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>
/// Writes a tiny Quake II BSP (IBSP 38, or QBSP with 32-bit faces/edges): one 64x64 floor quad facing +Z,
/// the same geometry as <see cref="BspTestBuilder"/>, textured with "textures/&lt;TextureName&gt;.wal".
/// </summary>
public sealed class Quake2TestBuilder
{
    public bool Extended { get; set; }
    public string TextureName { get; set; } = "e1u1/wall";
    public int SurfaceFlags { get; set; }
    public string Entities { get; set; } = "{\n\"classname\" \"worldspawn\"\n}\n";
    public byte LightValue { get; set; } = 64;
    /// <summary>Adds a BSPX DECOUPLED_LM lump: a 9x9 lightmap sampled every 8 units (instead of the classic 5x5 at 16 units).</summary>
    public bool Decoupled { get; set; }
    /// <summary>Ident bytes of the file, to build unsupported variants.</summary>
    public string Ident { get; set; } = "";
    public int Version { get; set; } = 38;

    public const int WalSize = 16;

    /// <summary>A 16x16 WAL whose first column uses <paramref name="firstColumn"/> and everything else palette index 5.</summary>
    public static byte[] BuildWal(string name, byte firstColumn)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        var nameBytes = new byte[32];
        Encoding.ASCII.GetBytes(name, 0, name.Length, nameBytes, 0);
        w.Write(nameBytes);
        w.Write((uint)WalSize);
        w.Write((uint)WalSize);
        w.Write(100); // mip 0 right after the header
        w.Write(0); w.Write(0); w.Write(0);
        w.Write(new byte[32]); // animname
        w.Write(0); w.Write(0); w.Write(0); // flags, contents, value
        for (int y = 0; y < WalSize; ++y)
            for (int x = 0; x < WalSize; ++x)
                w.Write(x == 0 ? firstColumn : (byte)5);
        return ms.ToArray();
    }

    /// <summary>A PCX stub: 128 byte header, one filler byte, then 0x0C and the 768 byte palette (what colormap.pcx ends with).</summary>
    public static byte[] BuildColormapPcx()
    {
        var pcx = new byte[128 + 1 + 1 + 768];
        pcx[0] = 0x0A;
        pcx[128] = 0;
        pcx[129] = 0x0C;
        BspTestBuilder.QuakePalette().CopyTo(pcx, 130);
        return pcx;
    }

    public byte[] Build()
    {
        var lumps = new byte[19][];
        for (int i = 0; i < lumps.Length; ++i) lumps[i] = Array.Empty<byte>();
        lumps[0] = Encoding.ASCII.GetBytes(Entities + "\0");
        lumps[1] = Concat(F(0, 0, 1), F(0), I(2));
        lumps[2] = Concat(V(0, 0, 0), V(0, 64, 0), V(64, 64, 0), V(64, 0, 0));
        // texinfo: vecs[2][4], flags, value, texture[32], nexttexinfo
        var texName = new byte[32];
        Encoding.ASCII.GetBytes(TextureName, 0, TextureName.Length, texName, 0);
        lumps[5] = Concat(F(1, 0, 0), F(0), F(0, 1, 0), F(0), I(SurfaceFlags), I(0), texName, I(-1));
        lumps[6] = BuildFace();
        // Classic lightmap: 5x5 RGB luxels (coloured so the channel order is testable); decoupled: 9x9.
        var luxels = Decoupled ? 81 : 25;
        var lighting = new byte[luxels * 3];
        for (int i = 0; i < luxels; ++i)
        {
            lighting[i * 3] = LightValue;
            lighting[i * 3 + 1] = (byte)(LightValue / 2);
            lighting[i * 3 + 2] = (byte)(LightValue / 4);
        }
        lumps[7] = lighting;
        lumps[11] = Extended
            ? Concat(I(0), I(0), I(0), I(1), I(1), I(2), I(2), I(3), I(0), I(3))
            : Concat(S(0), S(0), S(0), S(1), S(1), S(2), S(2), S(3), S(0), S(3));
        lumps[12] = Concat(I(1), I(2), I(3), I(-4));
        lumps[13] = Concat(F(0, 0, 0), F(64, 64, 0), F(0, 0, 0), I(0), I(0), I(1)); // mins, maxs, origin, headnode, firstface, numfaces

        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes(Ident.Length == 4 ? Ident : Extended ? "QBSP" : "IBSP"));
        w.Write(Version);
        var offset = 8 + 19 * 8;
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

        if (Decoupled)
        {
            // BSPX directory right after the last lump: "BSPX", count, then {name[24], offset, length}.
            var dirOffset = (int)ms.Position;
            var record = Concat(Sh(9), Sh(9), I(0), F(1f / 8, 0, 0, 0), F(0, 1f / 8, 0, 0)); // width, height, offset, S, T
            w.Write(Encoding.ASCII.GetBytes("BSPX"));
            w.Write(1);
            var name = new byte[24];
            Encoding.ASCII.GetBytes("DECOUPLED_LM", 0, 12, name, 0);
            w.Write(name);
            w.Write(dirOffset + 8 + 32);
            w.Write(record.Length);
            w.Write(record);
        }
        return ms.ToArray();
    }

    private byte[] BuildFace()
    {
        // planenum, side, firstedge, numedges, texinfo, styles[4], lightofs (-1 when the decoupled lump provides the lightmap)
        var lightOfs = Decoupled ? -1 : 0;
        if (Extended)
            return Concat(I(0), I(0), I(0), I(4), I(0), new byte[] { 0, 255, 255, 255 }, I(lightOfs));
        return Concat(Sh(0), Sh(0), I(0), Sh(4), Sh(0), new byte[] { 0, 255, 255, 255 }, I(lightOfs));
    }

    private static byte[] I(int v) => BitConverter.GetBytes(v);
    private static byte[] S(int v) => BitConverter.GetBytes((ushort)v);
    private static byte[] Sh(int v) => BitConverter.GetBytes((short)v);
    private static byte[] F(params float[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] V(float x, float y, float z) => F(x, y, z);
    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

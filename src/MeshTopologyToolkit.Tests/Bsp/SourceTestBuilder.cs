using System.Text;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>
/// Writes a small Source engine BSP (VBSP 20): one 64x64 floor quad at the origin facing +Z, stored clockwise seen from the front like the real maps,
/// with a 5x5 texel lightmap. The quad can carry a power 2 displacement (centre vertex raised by 8), flags and a static prop.
/// </summary>
public sealed class SourceTestBuilder
{
    public string Material { get; set; } = "test/wall";
    public int TexInfoFlags { get; set; }
    public bool Displacement { get; set; }
    public bool StaticProp { get; set; }
    public int Version { get; set; } = 20;
    public bool CompressedLump { get; set; }
    public string Entities { get; set; } = "{\n\"classname\" \"worldspawn\"\n\"skyname\" \"sky_test01\"\n}\n";

    public byte[] Build()
    {
        var lumps = new byte[64][];
        for (int i = 0; i < lumps.Length; ++i) lumps[i] = Array.Empty<byte>();

        lumps[0] = Encoding.ASCII.GetBytes(Entities + "\0");
        lumps[1] = Concat(F(0, 0, 1), F(0), I(0)); // plane: normal, dist, type
        lumps[2] = Concat(F(0, 0, 0), I(0), I(64), I(64), I(64), I(64)); // texdata: reflectivity, name id, size, view size
        lumps[3] = Concat(F(0, 0, 0), F(0, 64, 0), F(64, 64, 0), F(64, 0, 0));
        // texinfo: texture vectors (1 texel per unit), lightmap vectors (1 luxel per 16 units), flags, texdata
        lumps[6] = Concat(F(1, 0, 0, 0), F(0, 1, 0, 0), F(1 / 16f, 0, 0, 0), F(0, 1 / 16f, 0, 0), I(TexInfoFlags), I(0));
        lumps[7] = Face(Displacement ? 0 : -1);
        lumps[8] = Lighting();
        lumps[12] = Concat(U16(0, 0), U16(0, 1), U16(1, 2), U16(2, 3), U16(3, 0)); // edge 0 is a dummy
        lumps[13] = Concat(I(1), I(2), I(3), I(4));
        lumps[14] = Concat(F(0, 0, 0), F(64, 64, 8), F(0, 0, 0), I(0), I(0), I(1)); // the world model
        if (Displacement)
        {
            var info = new byte[176];
            Buffer.BlockCopy(Concat(F(0, 0, 0), I(0), I(0), I(2)), 0, info, 0, 24); // start position, vert start, tri start, power
            info[36] = 0; // map face
            lumps[26] = info;
            var verts = new List<byte[]>();
            for (int i = 0; i < 25; ++i)
                verts.Add(Concat(F(0, 0, 1, i == 12 ? 8f : 0f, 0f)));
            lumps[33] = Concat(verts.ToArray());
        }
        var name = Encoding.ASCII.GetBytes(Material + "\0");
        lumps[43] = name;
        lumps[44] = I(0);

        // The static prop lump lives after the lumps; the game lump directory points at it.
        byte[]? sprp = null;
        if (StaticProp)
        {
            var modelName = new byte[128];
            Encoding.ASCII.GetBytes("models/test/box.mdl", 0, 19, modelName, 0);
            var prop = new byte[56];
            Buffer.BlockCopy(F(10, 20, 30, 0, 90, 0), 0, prop, 0, 24); // origin, angles (pitch yaw roll)
            sprp = Concat(I(1), modelName, I(0), I(1), prop);
            lumps[35] = new byte[4 + 16]; // filled below
        }

        var headerSize = 8 + 64 * 16 + 4;
        var offsets = new int[64];
        var position = headerSize;
        for (int i = 0; i < 64; ++i)
        {
            offsets[i] = position;
            position += lumps[i].Length;
        }
        if (sprp != null)
            lumps[35] = Concat(I(1), I(0x73707270), new byte[] { 0, 0, 4, 0 }, I(position), I(sprp.Length));

        var ms = new MemoryStream();
        ms.Write(Encoding.ASCII.GetBytes("VBSP"), 0, 4);
        ms.Write(I(Version), 0, 4);
        for (int i = 0; i < 64; ++i)
        {
            ms.Write(I(offsets[i]), 0, 4);
            ms.Write(I(lumps[i].Length), 0, 4);
            ms.Write(I(0), 0, 4);
            ms.Write(I(CompressedLump && i == 7 ? 12345 : 0), 0, 4); // fourCC: non-zero means LZMA
        }
        ms.Write(I(1), 0, 4); // map revision
        foreach (var lump in lumps) ms.Write(lump, 0, lump.Length);
        if (sprp != null) ms.Write(sprp, 0, sprp.Length);
        return ms.ToArray();
    }

    private byte[] Face(int dispInfo)
    {
        var face = new byte[56];
        Buffer.BlockCopy(U16(0), 0, face, 0, 2);                 // plane
        Buffer.BlockCopy(I(0), 0, face, 4, 4);                   // first edge
        Buffer.BlockCopy(U16(4), 0, face, 8, 2);                 // edge count
        Buffer.BlockCopy(U16(0), 0, face, 10, 2);                // texinfo
        Buffer.BlockCopy(BitConverter.GetBytes((short)dispInfo), 0, face, 12, 2);
        face[16] = 0; face[17] = face[18] = face[19] = 255;      // light styles
        Buffer.BlockCopy(I(0), 0, face, 20, 4);                  // light offset
        Buffer.BlockCopy(I(4), 0, face, 36, 4);                  // lightmap size in luxels: 4 -> 5 texels
        Buffer.BlockCopy(I(4), 0, face, 40, 4);
        return face;
    }

    private static byte[] Lighting()
    {
        // 25 texels of ColorRGBExp32: mantissa 128, exponent 1 -> linear 1.0
        var data = new byte[25 * 4];
        for (int i = 0; i < 25; ++i)
        {
            data[i * 4] = data[i * 4 + 1] = data[i * 4 + 2] = 128;
            data[i * 4 + 3] = 1;
        }
        return data;
    }

    private static byte[] I(int value) => BitConverter.GetBytes(value);

    private static byte[] U16(params int[] values)
    {
        var data = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; ++i)
            Buffer.BlockCopy(BitConverter.GetBytes((ushort)values[i]), 0, data, i * 2, 2);
        return data;
    }

    private static byte[] F(params float[] values)
    {
        var data = new byte[values.Length * 4];
        Buffer.BlockCopy(values, 0, data, 0, data.Length);
        return data;
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

using System.Text;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>
/// Writes a small Quake III BSP (IBSP 46). Every shader gets a 64x64 floor quad at x = index * 100 (clockwise like real Q3 data,
/// lightmap page 0). Optionally a 3x3 bezier patch (at x = 1000, middle control point raised by 32), a vertex-lit triangle
/// (at x = 2000, lightmap marker -3) and a flare are appended.
/// </summary>
public sealed class Quake3TestBuilder
{
    public List<(string name, int flags)> Shaders { get; } = new List<(string, int)> { ("textures/test/wall", 0) };
    public bool IncludePatch { get; set; }
    public bool IncludeSoup { get; set; }
    public bool IncludeFlare { get; set; }
    public string Entities { get; set; } = "{\n\"classname\" \"worldspawn\"\n}\n";
    public byte LightValue { get; set; } = 64;
    public int Version { get; set; } = 46;

    private sealed class Vert
    {
        public float X, Y, Z, S, T, LmS, LmT, Nx, Ny, Nz;
        public byte R = 255, G = 255, B = 255, A = 255;
    }

    public byte[] Build()
    {
        var verts = new List<Vert>();
        var indices = new List<int>();
        var surfaces = new List<byte[]>();

        // One quad per shader.
        for (int i = 0; i < Shaders.Count; ++i)
        {
            var firstVert = verts.Count;
            var x0 = i * 100f;
            verts.Add(new Vert { X = x0, Y = 0, Z = 0, S = 0, T = 0, LmS = 0, LmT = 0, Nz = 1 });
            verts.Add(new Vert { X = x0 + 64, Y = 0, Z = 0, S = 1, T = 0, LmS = 1, LmT = 0, Nz = 1 });
            verts.Add(new Vert { X = x0 + 64, Y = 64, Z = 0, S = 1, T = 1, LmS = 1, LmT = 1, Nz = 1 });
            verts.Add(new Vert { X = x0, Y = 64, Z = 0, S = 0, T = 1, LmS = 0, LmT = 1, Nz = 1 });
            var firstIndex = indices.Count;
            indices.AddRange(new[] { 0, 2, 1, 0, 3, 2 }); // clockwise seen from +Z
            surfaces.Add(Surface(i, 1, firstVert, 4, firstIndex, 6, 0, 0, 0));
        }

        if (IncludePatch)
        {
            var firstVert = verts.Count;
            for (int r = 0; r < 3; ++r)
            {
                for (int c = 0; c < 3; ++c)
                {
                    var z = r == 1 && c == 1 ? 32f : 0f;
                    verts.Add(new Vert { X = 1000 + c * 32, Y = r * 32, Z = z, S = c / 2f, T = r / 2f, LmS = c / 2f, LmT = r / 2f, Nz = 1 });
                }
            }
            surfaces.Add(Surface(0, 2, firstVert, 9, 0, 0, 0, 3, 3));
        }

        if (IncludeSoup)
        {
            var firstVert = verts.Count;
            verts.Add(new Vert { X = 2000, Y = 0, Z = 0, Nz = 1, R = 100, G = 50, B = 25 });
            verts.Add(new Vert { X = 2064, Y = 0, Z = 0, Nz = 1, R = 100, G = 50, B = 25 });
            verts.Add(new Vert { X = 2064, Y = 64, Z = 0, Nz = 1, R = 100, G = 50, B = 25 });
            var firstIndex = indices.Count;
            indices.AddRange(new[] { 0, 2, 1 });
            surfaces.Add(Surface(0, 3, firstVert, 3, firstIndex, 3, -3, 0, 0));
        }

        if (IncludeFlare)
            surfaces.Add(Surface(0, 4, 0, 0, 0, 0, -1, 0, 0));

        var lumps = new byte[17][];
        for (int i = 0; i < lumps.Length; ++i) lumps[i] = Array.Empty<byte>();
        lumps[0] = Encoding.ASCII.GetBytes(Entities + "\0");
        lumps[1] = Concat(Shaders.Select(s =>
        {
            var name = new byte[64];
            Encoding.ASCII.GetBytes(s.name, 0, s.name.Length, name, 0);
            return Concat(name, I(s.flags), I(0));
        }).ToArray());
        lumps[7] = Concat(F(0, 0, 0), F(3000, 100, 40), I(0), I(surfaces.Count), I(0), I(0)); // one model with all surfaces
        lumps[10] = Concat(verts.Select(v => Concat(F(v.X, v.Y, v.Z, v.S, v.T, v.LmS, v.LmT, v.Nx, v.Ny, v.Nz), new[] { v.R, v.G, v.B, v.A })).ToArray());
        lumps[11] = Concat(indices.Select(I).ToArray());
        lumps[13] = Concat(surfaces.ToArray());
        var lightmap = new byte[128 * 128 * 3];
        for (int i = 0; i < lightmap.Length; ++i) lightmap[i] = LightValue;
        lightmap[0] = 200; lightmap[1] = 100; lightmap[2] = 50; // first texel clips after overbright
        lumps[14] = lightmap;

        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("IBSP"));
        w.Write(Version);
        var offset = 8 + 17 * 8;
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

    private static byte[] Surface(int shader, int type, int firstVert, int numVerts, int firstIndex, int numIndices, int lightmap, int patchW, int patchH)
        => Concat(I(shader), I(-1), I(type), I(firstVert), I(numVerts), I(firstIndex), I(numIndices), I(lightmap),
                  new byte[16 + 12 + 36], I(patchW), I(patchH));

    private static byte[] I(int v) => BitConverter.GetBytes(v);
    private static byte[] F(params float[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}

using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

internal enum BspVersion
{
    /// <summary>Quake 1, version 29.</summary>
    Quake29,
    /// <summary>Extended Quake 1 ("2PSB"): 32-bit edges and faces, 16-bit node data.</summary>
    Quake2PSB,
    /// <summary>Extended Quake 1 ("BSP2"): 32-bit edges and faces, float node data.</summary>
    QuakeBsp2,
    /// <summary>Half-Life / GoldSrc, version 30.</summary>
    HalfLife30,
    /// <summary>Quake II "IBSP" version 38.</summary>
    Quake2,
    /// <summary>Quake II "QBSP" (rerelease, extended limits): 32-bit edges and faces.</summary>
    Quake2Extended,
}

internal struct BspTexInfo
{
    public Vector3 SAxis;
    public float SOffset;
    public Vector3 TAxis;
    public float TOffset;
    /// <summary>Quake 1 / Half-Life: index into the miptex directory. Quake II: index into <see cref="BspData.TextureNames"/>.</summary>
    public int MipTex;
    /// <summary>Quake 1 / Half-Life: TEX_* flags. Quake II: SURF_* flags.</summary>
    public int Flags;
}

internal struct BspFace
{
    public int PlaneNum;
    public int Side;
    public int FirstEdge;
    public int NumEdges;
    public int TexInfo;
    /// <summary>First lightmap style (255 = none).</summary>
    public byte Style0;
    public int LightOffset;
}

internal struct BspModel
{
    public Vector3 Min, Max, Origin;
    public int FirstFace, NumFaces;
}

/// <summary>Per face lightmap description from the BSPX DECOUPLED_LM lump (ericw-tools, Quake II rerelease).</summary>
internal struct DecoupledLightmap
{
    public uint Offset;
    public int Width, Height;
    /// <summary>World to luxel transform: s = dot(position, S.xyz) + S.w.</summary>
    public Vector4 S, T;

    public bool HasData => Offset != 0xFFFFFFFFu && Width > 0 && Height > 0;
}

/// <summary>Parsed lumps of a Quake 1 / Half-Life / Quake II style BSP.</summary>
internal sealed class BspData
{
    public BspVersion Version { get; private set; }
    public bool IsHalfLife => Version == BspVersion.HalfLife30;
    public bool IsQuake2 => Version == BspVersion.Quake2 || Version == BspVersion.Quake2Extended;
    /// <summary>True when the LIGHTING lump stores 3 bytes (RGB) per luxel and offsets are byte offsets.</summary>
    public bool RgbLighting => IsHalfLife || IsQuake2;

    public Vector3[] PlaneNormals = Array.Empty<Vector3>();
    public Vector3[] Vertices = Array.Empty<Vector3>();
    /// <summary>Two vertex indices per edge.</summary>
    public int[] Edges = Array.Empty<int>();
    public int[] SurfEdges = Array.Empty<int>();
    public BspTexInfo[] TexInfos = Array.Empty<BspTexInfo>();
    public BspFace[] Faces = Array.Empty<BspFace>();
    public BspModel[] Models = Array.Empty<BspModel>();
    public byte[] Lighting = Array.Empty<byte>();
    /// <summary>Quake 1 / Half-Life: the whole TEXTURES lump; miptex offsets are relative to it.</summary>
    public byte[] TextureLump = Array.Empty<byte>();
    public int[] MipTexOffsets = Array.Empty<int>();
    /// <summary>Quake II: distinct texture names referenced by texinfos (path without "textures/" and extension).</summary>
    public List<string> TextureNames { get; } = new List<string>();
    public string Entities = "";
    /// <summary>BSPX extension lumps by name (empty when not present).</summary>
    public Dictionary<string, byte[]> Bspx { get; } = new Dictionary<string, byte[]>(StringComparer.Ordinal);
    /// <summary>One record per face when the map has a valid DECOUPLED_LM lump.</summary>
    public DecoupledLightmap[]? Decoupled { get; private set; }

    public static bool TryParse(byte[] raw, out BspData data, out string error)
    {
        data = new BspData();
        error = "";
        if (raw.Length < 8)
        {
            error = "File is too small for a BSP.";
            return false;
        }

        var ident = Encoding.ASCII.GetString(raw, 0, 4);
        if (ident == "IBSP" || ident == "QBSP")
        {
            var version = BitConverter.ToInt32(raw, 4);
            if (version != 38)
            {
                error = $"Unsupported {ident} version {version}.";
                return false;
            }
            data.Version = ident == "QBSP" ? BspVersion.Quake2Extended : BspVersion.Quake2;
            return data.ParseQuake2(raw, out error);
        }
        return data.ParseQuake1(raw, out error);
    }

    #region Quake 1 / Half-Life

    private const int Q1NumLumps = 15;
    private const int Q1Entities = 0, Q1Planes = 1, Q1Textures = 2, Q1Vertices = 3, Q1TexInfo = 6,
        Q1Faces = 7, Q1Lighting = 8, Q1Edges = 12, Q1SurfEdges = 13, Q1Models = 14;

    private bool ParseQuake1(byte[] raw, out string error)
    {
        error = "";
        if (raw.Length < 4 + Q1NumLumps * 8)
        {
            error = "File is too small for a BSP.";
            return false;
        }

        var versionField = BitConverter.ToInt32(raw, 0);
        switch (versionField)
        {
            case 29: Version = BspVersion.Quake29; break;
            case 30: Version = BspVersion.HalfLife30; break;
            case 0x32505342: Version = BspVersion.QuakeBsp2; break; // "BSP2"
            case 0x42535032: Version = BspVersion.Quake2PSB; break; // "2PSB"
            default:
                error = "Unsupported BSP version/ident 0x" + versionField.ToString("X8") + ".";
                return false;
        }

        if (!ReadLumpTable(raw, 4, Q1NumLumps, out var ofs, out var len, out var end, out error))
            return false;

        // Half-Life: Blue Shift swaps the entity and plane lumps.
        if (len[Q1Planes] > 0 && raw[ofs[Q1Planes]] == (byte)'{' &&
            (len[Q1Entities] == 0 || raw[ofs[Q1Entities]] != (byte)'{'))
        {
            (ofs[Q1Entities], ofs[Q1Planes]) = (ofs[Q1Planes], ofs[Q1Entities]);
            (len[Q1Entities], len[Q1Planes]) = (len[Q1Planes], len[Q1Entities]);
        }

        bool wide = Version == BspVersion.QuakeBsp2 || Version == BspVersion.Quake2PSB;

        Entities = ReadText(raw, ofs[Q1Entities], len[Q1Entities]);
        PlaneNormals = ReadPlanes(raw, ofs[Q1Planes], len[Q1Planes]);
        Vertices = ReadVertices(raw, ofs[Q1Vertices], len[Q1Vertices]);
        Edges = ReadEdges(raw, ofs[Q1Edges], len[Q1Edges], wide);
        SurfEdges = ReadSurfEdges(raw, ofs[Q1SurfEdges], len[Q1SurfEdges]);
        Faces = ReadFaces(raw, ofs[Q1Faces], len[Q1Faces], wide);

        // Texture info: vecs[2][4], miptex, flags
        {
            var n = len[Q1TexInfo] / 40;
            TexInfos = new BspTexInfo[n];
            for (int i = 0; i < n; ++i)
            {
                var o = ofs[Q1TexInfo] + i * 40;
                TexInfos[i] = new BspTexInfo
                {
                    SAxis = ReadVector3(raw, o),
                    SOffset = BitConverter.ToSingle(raw, o + 12),
                    TAxis = ReadVector3(raw, o + 16),
                    TOffset = BitConverter.ToSingle(raw, o + 28),
                    MipTex = BitConverter.ToInt32(raw, o + 32),
                    Flags = BitConverter.ToInt32(raw, o + 36),
                };
            }
        }

        // Models: mins[3], maxs[3], origin[3], headnode[4], visleafs, firstface, numfaces
        {
            var n = len[Q1Models] / 64;
            Models = new BspModel[n];
            for (int i = 0; i < n; ++i)
            {
                var o = ofs[Q1Models] + i * 64;
                Models[i] = new BspModel
                {
                    Min = ReadVector3(raw, o),
                    Max = ReadVector3(raw, o + 12),
                    Origin = ReadVector3(raw, o + 24),
                    FirstFace = BitConverter.ToInt32(raw, o + 56),
                    NumFaces = BitConverter.ToInt32(raw, o + 60),
                };
            }
        }

        Lighting = Slice(raw, ofs[Q1Lighting], len[Q1Lighting]);

        TextureLump = Slice(raw, ofs[Q1Textures], len[Q1Textures]);
        if (TextureLump.Length >= 4)
        {
            var count = BitConverter.ToInt32(TextureLump, 0);
            if (count < 0 || 4 + (long)count * 4 > TextureLump.Length)
            {
                error = "Invalid miptex directory.";
                return false;
            }
            MipTexOffsets = new int[count];
            for (int i = 0; i < count; ++i)
                MipTexOffsets[i] = BitConverter.ToInt32(TextureLump, 4 + i * 4);
        }

        ReadBspx(raw, (int)Math.Min(end, int.MaxValue));
        return true;
    }

    #endregion

    #region Quake II

    private const int Q2NumLumps = 19;
    private const int Q2Entities = 0, Q2Planes = 1, Q2Vertices = 2, Q2TexInfo = 5, Q2Faces = 6, Q2Lighting = 7,
        Q2Edges = 11, Q2SurfEdges = 12, Q2Models = 13;

    private bool ParseQuake2(byte[] raw, out string error)
    {
        error = "";
        if (raw.Length < 8 + Q2NumLumps * 8)
        {
            error = "File is too small for a BSP.";
            return false;
        }
        if (!ReadLumpTable(raw, 8, Q2NumLumps, out var ofs, out var len, out var end, out error))
            return false;

        bool wide = Version == BspVersion.Quake2Extended;

        Entities = ReadText(raw, ofs[Q2Entities], len[Q2Entities]);
        PlaneNormals = ReadPlanes(raw, ofs[Q2Planes], len[Q2Planes]);
        Vertices = ReadVertices(raw, ofs[Q2Vertices], len[Q2Vertices]);
        Edges = ReadEdges(raw, ofs[Q2Edges], len[Q2Edges], wide);
        SurfEdges = ReadSurfEdges(raw, ofs[Q2SurfEdges], len[Q2SurfEdges]);
        Faces = ReadFaces(raw, ofs[Q2Faces], len[Q2Faces], wide);

        // Texture info: vecs[2][4], flags, value, texture[32], nexttexinfo
        {
            var n = len[Q2TexInfo] / 76;
            TexInfos = new BspTexInfo[n];
            var ids = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < n; ++i)
            {
                var o = ofs[Q2TexInfo] + i * 76;
                var nameLen = 0;
                while (nameLen < 32 && raw[o + 40 + nameLen] != 0) ++nameLen;
                var name = Encoding.ASCII.GetString(raw, o + 40, nameLen);
                if (!ids.TryGetValue(name, out var id))
                {
                    id = TextureNames.Count;
                    ids[name] = id;
                    TextureNames.Add(name);
                }
                TexInfos[i] = new BspTexInfo
                {
                    SAxis = ReadVector3(raw, o),
                    SOffset = BitConverter.ToSingle(raw, o + 12),
                    TAxis = ReadVector3(raw, o + 16),
                    TOffset = BitConverter.ToSingle(raw, o + 28),
                    Flags = BitConverter.ToInt32(raw, o + 32),
                    MipTex = id,
                };
            }
        }

        // Models: mins[3], maxs[3], origin[3], headnode, firstface, numfaces
        {
            var n = len[Q2Models] / 48;
            Models = new BspModel[n];
            for (int i = 0; i < n; ++i)
            {
                var o = ofs[Q2Models] + i * 48;
                Models[i] = new BspModel
                {
                    Min = ReadVector3(raw, o),
                    Max = ReadVector3(raw, o + 12),
                    Origin = ReadVector3(raw, o + 24),
                    FirstFace = BitConverter.ToInt32(raw, o + 40),
                    NumFaces = BitConverter.ToInt32(raw, o + 44),
                };
            }
        }

        Lighting = Slice(raw, ofs[Q2Lighting], len[Q2Lighting]);

        ReadBspx(raw, (int)Math.Min(end, int.MaxValue));
        ReadDecoupledLightmaps();
        return true;
    }

    /// <summary>DECOUPLED_LM: uint16 width, uint16 height, int32 offset, float world_to_lm_s[4], float world_to_lm_t[4] per face.</summary>
    private void ReadDecoupledLightmaps()
    {
        if (!Bspx.TryGetValue("DECOUPLED_LM", out var lump) || lump.Length != Faces.Length * 40)
            return;
        var records = new DecoupledLightmap[Faces.Length];
        for (int i = 0; i < records.Length; ++i)
        {
            var o = i * 40;
            records[i] = new DecoupledLightmap
            {
                Width = BitConverter.ToUInt16(lump, o),
                Height = BitConverter.ToUInt16(lump, o + 2),
                Offset = BitConverter.ToUInt32(lump, o + 4),
                S = new Vector4(BitConverter.ToSingle(lump, o + 8), BitConverter.ToSingle(lump, o + 12), BitConverter.ToSingle(lump, o + 16), BitConverter.ToSingle(lump, o + 20)),
                T = new Vector4(BitConverter.ToSingle(lump, o + 24), BitConverter.ToSingle(lump, o + 28), BitConverter.ToSingle(lump, o + 32), BitConverter.ToSingle(lump, o + 36)),
            };
        }
        Decoupled = records;
    }

    #endregion

    #region Shared lump readers

    private static bool ReadLumpTable(byte[] raw, int tableOffset, int count, out int[] ofs, out int[] len, out long end, out string error)
    {
        ofs = new int[count];
        len = new int[count];
        error = "";
        end = tableOffset + count * 8L;
        for (int i = 0; i < count; ++i)
        {
            ofs[i] = BitConverter.ToInt32(raw, tableOffset + i * 8);
            len[i] = BitConverter.ToInt32(raw, tableOffset + 4 + i * 8);
            if (ofs[i] < 0 || len[i] < 0 || (long)ofs[i] + len[i] > raw.Length)
            {
                error = $"Lump {i} is out of file bounds.";
                return false;
            }
            end = Math.Max(end, (long)ofs[i] + len[i]);
        }
        return true;
    }

    private static string ReadText(byte[] raw, int ofs, int len)
        => Encoding.GetEncoding(28591).GetString(raw, ofs, len).TrimEnd('\0');

    private static byte[] Slice(byte[] raw, int ofs, int len)
    {
        var result = new byte[len];
        Buffer.BlockCopy(raw, ofs, result, 0, len);
        return result;
    }

    // Planes: normal[3], dist, type
    private static Vector3[] ReadPlanes(byte[] raw, int ofs, int len)
    {
        var planes = new Vector3[len / 20];
        for (int i = 0; i < planes.Length; ++i)
            planes[i] = ReadVector3(raw, ofs + i * 20);
        return planes;
    }

    private static Vector3[] ReadVertices(byte[] raw, int ofs, int len)
    {
        var vertices = new Vector3[len / 12];
        for (int i = 0; i < vertices.Length; ++i)
            vertices[i] = ReadVector3(raw, ofs + i * 12);
        return vertices;
    }

    private static int[] ReadEdges(byte[] raw, int ofs, int len, bool wide)
    {
        var stride = wide ? 8 : 4;
        var n = len / stride;
        var edges = new int[n * 2];
        for (int i = 0; i < n; ++i)
        {
            var o = ofs + i * stride;
            if (wide)
            {
                edges[i * 2] = BitConverter.ToInt32(raw, o);
                edges[i * 2 + 1] = BitConverter.ToInt32(raw, o + 4);
            }
            else
            {
                edges[i * 2] = BitConverter.ToUInt16(raw, o);
                edges[i * 2 + 1] = BitConverter.ToUInt16(raw, o + 2);
            }
        }
        return edges;
    }

    private static int[] ReadSurfEdges(byte[] raw, int ofs, int len)
    {
        var surfEdges = new int[len / 4];
        for (int i = 0; i < surfEdges.Length; ++i)
            surfEdges[i] = BitConverter.ToInt32(raw, ofs + i * 4);
        return surfEdges;
    }

    // Faces: planenum, side, firstedge, numedges, texinfo, styles[4], lightofs
    // (16-bit planenum/side/numedges/texinfo normally, 32-bit in BSP2, 2PSB and QBSP).
    private static BspFace[] ReadFaces(byte[] raw, int ofs, int len, bool wide)
    {
        var stride = wide ? 28 : 20;
        var faces = new BspFace[len / stride];
        for (int i = 0; i < faces.Length; ++i)
        {
            var o = ofs + i * stride;
            if (wide)
            {
                faces[i] = new BspFace
                {
                    PlaneNum = BitConverter.ToInt32(raw, o),
                    Side = BitConverter.ToInt32(raw, o + 4),
                    FirstEdge = BitConverter.ToInt32(raw, o + 8),
                    NumEdges = BitConverter.ToInt32(raw, o + 12),
                    TexInfo = BitConverter.ToInt32(raw, o + 16),
                    Style0 = raw[o + 20],
                    LightOffset = BitConverter.ToInt32(raw, o + 24),
                };
            }
            else
            {
                faces[i] = new BspFace
                {
                    PlaneNum = BitConverter.ToUInt16(raw, o),
                    Side = BitConverter.ToInt16(raw, o + 2),
                    FirstEdge = BitConverter.ToInt32(raw, o + 4),
                    NumEdges = BitConverter.ToUInt16(raw, o + 8),
                    TexInfo = BitConverter.ToUInt16(raw, o + 10),
                    Style0 = raw[o + 12],
                    LightOffset = BitConverter.ToInt32(raw, o + 16),
                };
            }
        }
        return faces;
    }

    private void ReadBspx(byte[] raw, int lumpEnd)
    {
        var pos = (lumpEnd + 3) & ~3;
        if (pos + 12 > raw.Length) return;
        if (raw[pos] != 'B' || raw[pos + 1] != 'S' || raw[pos + 2] != 'P' || raw[pos + 3] != 'X') return;
        var count = BitConverter.ToInt32(raw, pos + 4);
        if (count < 0 || count > 1024) return;
        for (int i = 0; i < count; ++i)
        {
            var o = pos + 8 + i * 32;
            if (o + 32 > raw.Length) return;
            var nameLen = 0;
            while (nameLen < 24 && raw[o + nameLen] != 0) ++nameLen;
            var name = Encoding.ASCII.GetString(raw, o, nameLen);
            var lumpOfs = BitConverter.ToInt32(raw, o + 24);
            var lumpLen = BitConverter.ToInt32(raw, o + 28);
            if (lumpOfs < 0 || lumpLen < 0 || (long)lumpOfs + lumpLen > raw.Length) continue;
            Bspx[name] = Slice(raw, lumpOfs, lumpLen);
        }
    }

    private static Vector3 ReadVector3(byte[] b, int o)
        => new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));

    #endregion
}

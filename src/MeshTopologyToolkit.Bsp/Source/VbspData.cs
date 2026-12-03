using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

internal struct VbspFace
{
    public int PlaneNum;
    public int Side;
    public int FirstEdge, NumEdges;
    public int TexInfo;
    public int DispInfo;
    public byte Style0;
    public int LightOffset;
    public int LightMinS, LightMinT, LightSizeS, LightSizeT;
}

internal struct VbspTexInfo
{
    public Vector4 S, T;
    public Vector4 LightS, LightT;
    public int Flags;
    public int TexData;
}

internal struct VbspTexData
{
    public int NameIndex;
    public int Width, Height;
}

internal struct VbspModel
{
    public Vector3 Min, Max, Origin;
    public int FirstFace, NumFaces;
}

internal struct VbspDispInfo
{
    public Vector3 StartPosition;
    public int VertStart;
    public int Power;
    public int MapFace;
}

internal struct VbspDispVert
{
    public Vector3 Vec;
    public float Dist;
    public float Alpha;
}

/// <summary>A static prop placement of the "sprp" game lump (model index into <see cref="VbspData.StaticPropModels"/>).</summary>
internal struct VbspStaticProp
{
    public Vector3 Origin;
    /// <summary>Pitch, yaw, roll in degrees.</summary>
    public Vector3 Angles;
    public int ModelIndex;
    public int Skin;
    public int Solid;
}

/// <summary>Parsed lumps of a Valve Source engine BSP (VBSP version 19 and 20, as used by Counter-Strike: Source).</summary>
internal sealed class VbspData
{
    public const int SurfSky2D = 0x2, SurfSky = 0x4, SurfWarp = 0x8, SurfTrans = 0x10, SurfTrigger = 0x40,
        SurfNoDraw = 0x80, SurfHint = 0x100, SurfSkip = 0x200, SurfNoLight = 0x400, SurfBumpLight = 0x800;

    private const int HeaderSize = 8 + 64 * 16 + 4;
    private const int LumpEntities = 0, LumpPlanes = 1, LumpTexData = 2, LumpVertexes = 3, LumpTexInfo = 6, LumpFaces = 7,
        LumpLighting = 8, LumpEdges = 12, LumpSurfEdges = 13, LumpModels = 14, LumpDispInfo = 26, LumpDispVerts = 33,
        LumpGame = 35, LumpPakfile = 40, LumpTexDataStringData = 43, LumpTexDataStringTable = 44;

    public int Version;
    public string Entities = "";
    public Vector3[] PlaneNormals = Array.Empty<Vector3>();
    public VbspTexData[] TexData = Array.Empty<VbspTexData>();
    public Vector3[] Vertices = Array.Empty<Vector3>();
    public VbspTexInfo[] TexInfos = Array.Empty<VbspTexInfo>();
    public VbspFace[] Faces = Array.Empty<VbspFace>();
    /// <summary>ColorRGBExp32 texels: r, g, b, signed exponent.</summary>
    public byte[] Lighting = Array.Empty<byte>();
    /// <summary>Vertex pairs; <c>Edges[2 * i]</c> and <c>Edges[2 * i + 1]</c> are the ends of edge i.</summary>
    public int[] Edges = Array.Empty<int>();
    public int[] SurfEdges = Array.Empty<int>();
    public VbspModel[] Models = Array.Empty<VbspModel>();
    public VbspDispInfo[] DispInfos = Array.Empty<VbspDispInfo>();
    public VbspDispVert[] DispVerts = Array.Empty<VbspDispVert>();
    public byte[] Pakfile = Array.Empty<byte>();
    public string[] TexDataNames = Array.Empty<string>();
    public string[] StaticPropModels = Array.Empty<string>();
    public VbspStaticProp[] StaticProps = Array.Empty<VbspStaticProp>();

    public static bool IsSource(byte[] raw)
        => raw.Length >= 8 && raw[0] == 'V' && raw[1] == 'B' && raw[2] == 'S' && raw[3] == 'P';

    public static bool TryParse(byte[] raw, out VbspData data, out string error)
    {
        data = new VbspData();
        error = "";
        if (!IsSource(raw))
        {
            error = "Not a Source engine BSP.";
            return false;
        }
        if (raw.Length < HeaderSize)
        {
            error = "File is too small for a BSP.";
            return false;
        }
        data.Version = BitConverter.ToInt32(raw, 4);
        if (data.Version < 19 || data.Version > 20)
        {
            error = $"Unsupported Source BSP version {data.Version} (19 and 20 are supported).";
            return false;
        }

        var ofs = new int[64];
        var len = new int[64];
        for (int i = 0; i < 64; ++i)
        {
            ofs[i] = BitConverter.ToInt32(raw, 8 + i * 16);
            len[i] = BitConverter.ToInt32(raw, 12 + i * 16);
            var fourCC = BitConverter.ToInt32(raw, 20 + i * 16);
            if (len[i] > 0 && fourCC != 0)
            {
                error = $"Lump {i} is compressed, which is not supported.";
                return false;
            }
            if (len[i] < 0 || ofs[i] < 0 || (len[i] > 0 && (long)ofs[i] + len[i] > raw.Length))
            {
                error = $"Lump {i} is out of file bounds.";
                return false;
            }
        }

        data.Entities = Encoding.GetEncoding(28591).GetString(raw, ofs[LumpEntities], len[LumpEntities]).TrimEnd('\0');

        // Plane: normal[3], dist, type
        var planes = len[LumpPlanes] / 20;
        data.PlaneNormals = new Vector3[planes];
        for (int i = 0; i < planes; ++i)
            data.PlaneNormals[i] = ReadVector3(raw, ofs[LumpPlanes] + i * 20);

        // TexData: reflectivity[3], nameStringTableID, width, height, view_width, view_height
        var texData = len[LumpTexData] / 32;
        data.TexData = new VbspTexData[texData];
        for (int i = 0; i < texData; ++i)
        {
            var o = ofs[LumpTexData] + i * 32;
            data.TexData[i] = new VbspTexData
            {
                NameIndex = BitConverter.ToInt32(raw, o + 12),
                Width = BitConverter.ToInt32(raw, o + 16),
                Height = BitConverter.ToInt32(raw, o + 20),
            };
        }

        data.Vertices = new Vector3[len[LumpVertexes] / 12];
        for (int i = 0; i < data.Vertices.Length; ++i)
            data.Vertices[i] = ReadVector3(raw, ofs[LumpVertexes] + i * 12);

        // TexInfo: textureVecs[2][4], lightmapVecs[2][4], flags, texdata
        data.TexInfos = new VbspTexInfo[len[LumpTexInfo] / 72];
        for (int i = 0; i < data.TexInfos.Length; ++i)
        {
            var o = ofs[LumpTexInfo] + i * 72;
            data.TexInfos[i] = new VbspTexInfo
            {
                S = ReadVector4(raw, o),
                T = ReadVector4(raw, o + 16),
                LightS = ReadVector4(raw, o + 32),
                LightT = ReadVector4(raw, o + 48),
                Flags = BitConverter.ToInt32(raw, o + 64),
                TexData = BitConverter.ToInt32(raw, o + 68),
            };
        }

        // Face (56 bytes)
        data.Faces = new VbspFace[len[LumpFaces] / 56];
        for (int i = 0; i < data.Faces.Length; ++i)
        {
            var o = ofs[LumpFaces] + i * 56;
            data.Faces[i] = new VbspFace
            {
                PlaneNum = BitConverter.ToUInt16(raw, o),
                Side = raw[o + 2],
                FirstEdge = BitConverter.ToInt32(raw, o + 4),
                NumEdges = BitConverter.ToInt16(raw, o + 8),
                TexInfo = BitConverter.ToInt16(raw, o + 10),
                DispInfo = BitConverter.ToInt16(raw, o + 12),
                Style0 = raw[o + 16],
                LightOffset = BitConverter.ToInt32(raw, o + 20),
                LightMinS = BitConverter.ToInt32(raw, o + 28),
                LightMinT = BitConverter.ToInt32(raw, o + 32),
                LightSizeS = BitConverter.ToInt32(raw, o + 36),
                LightSizeT = BitConverter.ToInt32(raw, o + 40),
            };
        }

        data.Lighting = new byte[len[LumpLighting]];
        Buffer.BlockCopy(raw, ofs[LumpLighting], data.Lighting, 0, data.Lighting.Length);

        // Edge: two unsigned shorts; store as a flat array.
        data.Edges = new int[len[LumpEdges] / 4 * 2];
        for (int i = 0; i < data.Edges.Length; ++i)
            data.Edges[i] = BitConverter.ToUInt16(raw, ofs[LumpEdges] + i * 2);

        data.SurfEdges = new int[len[LumpSurfEdges] / 4];
        for (int i = 0; i < data.SurfEdges.Length; ++i)
            data.SurfEdges[i] = BitConverter.ToInt32(raw, ofs[LumpSurfEdges] + i * 4);

        // Model: mins[3], maxs[3], origin[3], headnode, firstface, numfaces
        data.Models = new VbspModel[len[LumpModels] / 48];
        for (int i = 0; i < data.Models.Length; ++i)
        {
            var o = ofs[LumpModels] + i * 48;
            data.Models[i] = new VbspModel
            {
                Min = ReadVector3(raw, o),
                Max = ReadVector3(raw, o + 12),
                Origin = ReadVector3(raw, o + 24),
                FirstFace = BitConverter.ToInt32(raw, o + 40),
                NumFaces = BitConverter.ToInt32(raw, o + 44),
            };
        }

        // DispInfo (176 bytes): startPosition[3], DispVertStart, DispTriStart, power, minTess, smoothingAngle, contents, MapFace(u16), ...
        data.DispInfos = new VbspDispInfo[len[LumpDispInfo] / 176];
        for (int i = 0; i < data.DispInfos.Length; ++i)
        {
            var o = ofs[LumpDispInfo] + i * 176;
            data.DispInfos[i] = new VbspDispInfo
            {
                StartPosition = ReadVector3(raw, o),
                VertStart = BitConverter.ToInt32(raw, o + 12),
                Power = BitConverter.ToInt32(raw, o + 20),
                MapFace = BitConverter.ToUInt16(raw, o + 36),
            };
        }

        // DispVert: vec[3], dist, alpha
        data.DispVerts = new VbspDispVert[len[LumpDispVerts] / 20];
        for (int i = 0; i < data.DispVerts.Length; ++i)
        {
            var o = ofs[LumpDispVerts] + i * 20;
            data.DispVerts[i] = new VbspDispVert
            {
                Vec = ReadVector3(raw, o),
                Dist = BitConverter.ToSingle(raw, o + 12),
                Alpha = BitConverter.ToSingle(raw, o + 16),
            };
        }

        data.Pakfile = new byte[len[LumpPakfile]];
        Buffer.BlockCopy(raw, ofs[LumpPakfile], data.Pakfile, 0, data.Pakfile.Length);

        // Texture names: a table of offsets into a block of NUL terminated strings.
        var tableCount = len[LumpTexDataStringTable] / 4;
        data.TexDataNames = new string[tableCount];
        for (int i = 0; i < tableCount; ++i)
        {
            var start = BitConverter.ToInt32(raw, ofs[LumpTexDataStringTable] + i * 4);
            if (start < 0 || start >= len[LumpTexDataStringData])
            {
                data.TexDataNames[i] = "";
                continue;
            }
            var begin = ofs[LumpTexDataStringData] + start;
            var end = begin;
            var limit = ofs[LumpTexDataStringData] + len[LumpTexDataStringData];
            while (end < limit && raw[end] != 0) ++end;
            data.TexDataNames[i] = Encoding.ASCII.GetString(raw, begin, end - begin).Replace('\\', '/');
        }

        ParseStaticProps(raw, ofs[LumpGame], len[LumpGame], data);
        return true;
    }

    /// <summary>The game lump directory: count, then {id, flags(u16), version(u16), fileofs, filelen} records. "sprp" holds the static props.</summary>
    private static void ParseStaticProps(byte[] raw, int lumpOfs, int lumpLen, VbspData data)
    {
        if (lumpLen < 4) return;
        var count = BitConverter.ToInt32(raw, lumpOfs);
        if (count < 0 || count > 1024 || 4 + count * 16 > lumpLen) return;
        for (int i = 0; i < count; ++i)
        {
            var o = lumpOfs + 4 + i * 16;
            var id = BitConverter.ToInt32(raw, o);
            if (id != 0x73707270) continue; // 'sprp'
            var flags = BitConverter.ToUInt16(raw, o + 4);
            var fileOfs = BitConverter.ToInt32(raw, o + 8);
            var fileLen = BitConverter.ToInt32(raw, o + 12);
            if ((flags & 1) != 0) return; // compressed
            if (fileOfs < 0 || fileLen < 4 || (long)fileOfs + fileLen > raw.Length) return;
            ReadStaticPropLump(raw, fileOfs, fileLen, data);
            return;
        }
    }

    private static void ReadStaticPropLump(byte[] raw, int start, int length, VbspData data)
    {
        var end = start + length;
        var p = start;
        var dictCount = BitConverter.ToInt32(raw, p);
        p += 4;
        if (dictCount < 0 || p + (long)dictCount * 128 > end) return;
        var models = new string[dictCount];
        for (int i = 0; i < dictCount; ++i)
        {
            var n = 0;
            while (n < 128 && raw[p + n] != 0) ++n;
            models[i] = Encoding.ASCII.GetString(raw, p, n).Replace('\\', '/');
            p += 128;
        }

        if (p + 4 > end) return;
        var leafCount = BitConverter.ToInt32(raw, p);
        p += 4;
        if (leafCount < 0 || p + (long)leafCount * 2 > end) return;
        p += leafCount * 2;

        if (p + 4 > end) return;
        var propCount = BitConverter.ToInt32(raw, p);
        p += 4;
        if (propCount <= 0) { data.StaticPropModels = models; return; }
        var stride = (end - p) / propCount;
        if (stride < 56) return; // unknown layout

        var props = new VbspStaticProp[propCount];
        for (int i = 0; i < propCount; ++i)
        {
            var o = p + i * stride;
            props[i] = new VbspStaticProp
            {
                Origin = ReadVector3(raw, o),
                Angles = ReadVector3(raw, o + 12),
                ModelIndex = BitConverter.ToUInt16(raw, o + 24),
                Solid = raw[o + 30],
                Skin = BitConverter.ToInt32(raw, o + 32),
            };
        }
        data.StaticPropModels = models;
        data.StaticProps = props;
    }

    private static Vector3 ReadVector3(byte[] b, int o)
        => new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));

    private static Vector4 ReadVector4(byte[] b, int o)
        => new Vector4(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8), BitConverter.ToSingle(b, o + 12));
}

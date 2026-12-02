using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Bsp;

internal struct Q3Vertex
{
    public Vector3 Position;
    public Vector2 St;
    public Vector2 Lightmap;
    public Vector3 Normal;
    public byte R, G, B, A;
}

internal enum Q3SurfaceType
{
    Bad = 0,
    Planar = 1,
    Patch = 2,
    TriangleSoup = 3,
    Flare = 4,
}

internal struct Q3Surface
{
    public int Shader;
    public int Fog;
    public Q3SurfaceType Type;
    public int FirstVertex, NumVertices;
    public int FirstIndex, NumIndices;
    /// <summary>Lightmap page, or a negative marker: -1 none, -2 white image, -3 lit by vertex colours.</summary>
    public int LightmapNum;
    public int PatchWidth, PatchHeight;
}

internal struct Q3Model
{
    public Vector3 Min, Max;
    public int FirstSurface, NumSurfaces;
}

internal struct Q3ShaderRef
{
    public string Name;
    public int SurfaceFlags;
    public int ContentFlags;
}

/// <summary>Parsed lumps of a Quake III Arena BSP (IBSP version 46; version 47 shares the layout).</summary>
internal sealed class Q3BspData
{
    public const int SurfSky = 0x4, SurfNoDraw = 0x80, SurfHint = 0x100, SurfSkip = 0x200;
    public const int LightmapSize = 128;

    private const int NumLumps = 17;
    private const int LumpEntities = 0, LumpShaders = 1, LumpModels = 7, LumpVertices = 10, LumpIndices = 11,
        LumpSurfaces = 13, LumpLightmaps = 14;

    public string Entities = "";
    public Q3ShaderRef[] Shaders = Array.Empty<Q3ShaderRef>();
    public Q3Model[] Models = Array.Empty<Q3Model>();
    public Q3Vertex[] Vertices = Array.Empty<Q3Vertex>();
    public int[] Indices = Array.Empty<int>();
    public Q3Surface[] Surfaces = Array.Empty<Q3Surface>();
    /// <summary>128x128 RGB pages.</summary>
    public byte[] Lightmaps = Array.Empty<byte>();

    public int LightmapCount => Lightmaps.Length / (LightmapSize * LightmapSize * 3);

    public static bool IsQuake3(byte[] raw)
        => raw.Length >= 8 && raw[0] == 'I' && raw[1] == 'B' && raw[2] == 'S' && raw[3] == 'P' &&
           (BitConverter.ToInt32(raw, 4) == 46 || BitConverter.ToInt32(raw, 4) == 47);

    public static bool TryParse(byte[] raw, out Q3BspData data, out string error)
    {
        data = new Q3BspData();
        error = "";
        if (!IsQuake3(raw))
        {
            error = "Not a Quake III BSP.";
            return false;
        }
        if (raw.Length < 8 + NumLumps * 8)
        {
            error = "File is too small for a BSP.";
            return false;
        }

        var ofs = new int[NumLumps];
        var len = new int[NumLumps];
        for (int i = 0; i < NumLumps; ++i)
        {
            ofs[i] = BitConverter.ToInt32(raw, 8 + i * 8);
            len[i] = BitConverter.ToInt32(raw, 12 + i * 8);
            if (ofs[i] < 0 || len[i] < 0 || (long)ofs[i] + len[i] > raw.Length)
            {
                error = $"Lump {i} is out of file bounds.";
                return false;
            }
        }

        data.Entities = Encoding.GetEncoding(28591).GetString(raw, ofs[LumpEntities], len[LumpEntities]).TrimEnd('\0');

        // Shader: name[64], surfaceFlags, contentFlags
        data.Shaders = new Q3ShaderRef[len[LumpShaders] / 72];
        for (int i = 0; i < data.Shaders.Length; ++i)
        {
            var o = ofs[LumpShaders] + i * 72;
            var nameLen = 0;
            while (nameLen < 64 && raw[o + nameLen] != 0) ++nameLen;
            data.Shaders[i] = new Q3ShaderRef
            {
                Name = Encoding.ASCII.GetString(raw, o, nameLen),
                SurfaceFlags = BitConverter.ToInt32(raw, o + 64),
                ContentFlags = BitConverter.ToInt32(raw, o + 68),
            };
        }

        // Model: mins[3], maxs[3], firstSurface, numSurfaces, firstBrush, numBrushes
        data.Models = new Q3Model[len[LumpModels] / 40];
        for (int i = 0; i < data.Models.Length; ++i)
        {
            var o = ofs[LumpModels] + i * 40;
            data.Models[i] = new Q3Model
            {
                Min = ReadVector3(raw, o),
                Max = ReadVector3(raw, o + 12),
                FirstSurface = BitConverter.ToInt32(raw, o + 24),
                NumSurfaces = BitConverter.ToInt32(raw, o + 28),
            };
        }

        // Vertex: xyz[3], st[2], lightmap[2], normal[3], color[4]
        data.Vertices = new Q3Vertex[len[LumpVertices] / 44];
        for (int i = 0; i < data.Vertices.Length; ++i)
        {
            var o = ofs[LumpVertices] + i * 44;
            data.Vertices[i] = new Q3Vertex
            {
                Position = ReadVector3(raw, o),
                St = new Vector2(BitConverter.ToSingle(raw, o + 12), BitConverter.ToSingle(raw, o + 16)),
                Lightmap = new Vector2(BitConverter.ToSingle(raw, o + 20), BitConverter.ToSingle(raw, o + 24)),
                Normal = ReadVector3(raw, o + 28),
                R = raw[o + 40], G = raw[o + 41], B = raw[o + 42], A = raw[o + 43],
            };
        }

        data.Indices = new int[len[LumpIndices] / 4];
        for (int i = 0; i < data.Indices.Length; ++i)
            data.Indices[i] = BitConverter.ToInt32(raw, ofs[LumpIndices] + i * 4);

        // Surface (104 bytes): shader, fog, type, firstVert, numVerts, firstIndex, numIndexes, lightmapNum,
        // lightmapX/Y/Width/Height, lightmapOrigin[3], lightmapVecs[3][3], patchWidth, patchHeight
        data.Surfaces = new Q3Surface[len[LumpSurfaces] / 104];
        for (int i = 0; i < data.Surfaces.Length; ++i)
        {
            var o = ofs[LumpSurfaces] + i * 104;
            data.Surfaces[i] = new Q3Surface
            {
                Shader = BitConverter.ToInt32(raw, o),
                Fog = BitConverter.ToInt32(raw, o + 4),
                Type = (Q3SurfaceType)BitConverter.ToInt32(raw, o + 8),
                FirstVertex = BitConverter.ToInt32(raw, o + 12),
                NumVertices = BitConverter.ToInt32(raw, o + 16),
                FirstIndex = BitConverter.ToInt32(raw, o + 20),
                NumIndices = BitConverter.ToInt32(raw, o + 24),
                LightmapNum = BitConverter.ToInt32(raw, o + 28),
                PatchWidth = BitConverter.ToInt32(raw, o + 96),
                PatchHeight = BitConverter.ToInt32(raw, o + 100),
            };
        }

        var lightmapBytes = len[LumpLightmaps] / (LightmapSize * LightmapSize * 3) * (LightmapSize * LightmapSize * 3);
        data.Lightmaps = new byte[lightmapBytes];
        Buffer.BlockCopy(raw, ofs[LumpLightmaps], data.Lightmaps, 0, lightmapBytes);
        return true;
    }

    private static Vector3 ReadVector3(byte[] b, int o)
        => new Vector3(BitConverter.ToSingle(b, o), BitConverter.ToSingle(b, o + 4), BitConverter.ToSingle(b, o + 8));
}

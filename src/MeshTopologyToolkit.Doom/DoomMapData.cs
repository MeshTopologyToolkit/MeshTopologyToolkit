using System.IO.Compression;
using System.Text;

namespace MeshTopologyToolkit.Doom;

internal struct DoomVertex
{
    public double X;
    public double Y;
}

internal struct DoomLineDef
{
    public int V1, V2, Flags, Special, Tag;
    public int Right, Left; // sidedef indices, -1 = none
    public byte[] Args; // Hexen only
}

internal struct DoomSideDef
{
    public int XOffset, YOffset;
    public string Upper, Lower, Middle;
    public int Sector;
}

internal struct DoomSectorData
{
    public int FloorHeight, CeilingHeight;
    public string FloorFlat, CeilingFlat;
    public int Light, Special, Tag;
}

internal struct DoomSeg
{
    public int V1, V2, LineDef, Side;
}

internal struct DoomSubsector
{
    public int SegCount, FirstSeg;
}

internal struct DoomNode
{
    public double X, Y, Dx, Dy;
    public int Right, Left; // child: index of a node, or (index | SubsectorFlag)
}

/// <summary>The raw records of a map, parsed from its lumps: Doom and Hexen layouts, and ZDoom extended nodes (XNOD, ZNOD).</summary>
internal sealed class DoomMapData
{
    public const int SubsectorFlag = 1 << 30;
    private const int NoIndex = -1;

    public bool IsHexen;
    public DoomThing[] Things = Array.Empty<DoomThing>();
    public DoomLineDef[] LineDefs = Array.Empty<DoomLineDef>();
    public DoomSideDef[] SideDefs = Array.Empty<DoomSideDef>();
    public DoomVertex[] Vertices = Array.Empty<DoomVertex>();
    public DoomSectorData[] Sectors = Array.Empty<DoomSectorData>();
    public DoomSeg[] Segs = Array.Empty<DoomSeg>();
    public DoomSubsector[] Subsectors = Array.Empty<DoomSubsector>();
    public DoomNode[] Nodes = Array.Empty<DoomNode>();

    public static bool TryParse(DoomWad wad, string mapName, out DoomMapData map, out string error)
    {
        map = null!;
        error = "";
        var lumps = wad.GetMapLumps(mapName);
        if (lumps == null)
        {
            error = $"map {mapName} not found";
            return false;
        }

        ReadOnlySpan<byte> Get(string name)
        {
            var lump = lumps.Find(name);
            return lump == null ? ReadOnlySpan<byte>.Empty : wad.GetLumpSpan(lump);
        }

        var result = new DoomMapData { IsHexen = lumps.IsHexen };
        result.ReadVertices(Get("VERTEXES"));
        result.ReadSectors(Get("SECTORS"));
        result.ReadSideDefs(Get("SIDEDEFS"));
        result.ReadLineDefs(Get("LINEDEFS"));
        result.ReadThings(Get("THINGS"));

        var nodes = Get("NODES");
        if (nodes.Length >= 4 && (IsIdent(nodes, "XNOD") || IsIdent(nodes, "ZNOD")))
        {
            if (!result.ReadExtendedNodes(nodes))
            {
                error = "extended nodes are corrupt";
                return false;
            }
        }
        else
        {
            result.ReadSegs(Get("SEGS"));
            result.ReadSubsectors(Get("SSECTORS"));
            result.ReadNodes(nodes);
        }

        if (result.Sectors.Length == 0 || result.Subsectors.Length == 0)
        {
            error = "map has no sectors or no subsectors (the nodes have not been built)";
            return false;
        }
        map = result;
        return true;
    }

    private static bool IsIdent(ReadOnlySpan<byte> data, string ident)
        => data[0] == ident[0] && data[1] == ident[1] && data[2] == ident[2] && data[3] == ident[3];

    private static int U16(ReadOnlySpan<byte> d, int o) => BitConverter.ToUInt16(d.Slice(o, 2));

    private static int S16(ReadOnlySpan<byte> d, int o) => BitConverter.ToInt16(d.Slice(o, 2));

    private static int Index16(ReadOnlySpan<byte> d, int o)
    {
        var v = U16(d, o);
        return v == 0xFFFF ? NoIndex : v;
    }

    private void ReadVertices(ReadOnlySpan<byte> d)
    {
        Vertices = new DoomVertex[d.Length / 4];
        for (int i = 0; i < Vertices.Length; ++i)
            Vertices[i] = new DoomVertex { X = S16(d, i * 4), Y = S16(d, i * 4 + 2) };
    }

    private void ReadSectors(ReadOnlySpan<byte> d)
    {
        Sectors = new DoomSectorData[d.Length / 26];
        for (int i = 0; i < Sectors.Length; ++i)
        {
            var o = i * 26;
            Sectors[i] = new DoomSectorData
            {
                FloorHeight = S16(d, o),
                CeilingHeight = S16(d, o + 2),
                FloorFlat = DoomResources.ReadName(d, o + 4),
                CeilingFlat = DoomResources.ReadName(d, o + 12),
                Light = S16(d, o + 20),
                Special = S16(d, o + 22),
                Tag = S16(d, o + 24),
            };
        }
    }

    private void ReadSideDefs(ReadOnlySpan<byte> d)
    {
        SideDefs = new DoomSideDef[d.Length / 30];
        for (int i = 0; i < SideDefs.Length; ++i)
        {
            var o = i * 30;
            SideDefs[i] = new DoomSideDef
            {
                XOffset = S16(d, o),
                YOffset = S16(d, o + 2),
                Upper = DoomResources.ReadName(d, o + 4),
                Lower = DoomResources.ReadName(d, o + 12),
                Middle = DoomResources.ReadName(d, o + 20),
                Sector = Index16(d, o + 28),
            };
        }
    }

    private void ReadLineDefs(ReadOnlySpan<byte> d)
    {
        var size = IsHexen ? 16 : 14;
        LineDefs = new DoomLineDef[d.Length / size];
        for (int i = 0; i < LineDefs.Length; ++i)
        {
            var o = i * size;
            var line = new DoomLineDef { V1 = U16(d, o), V2 = U16(d, o + 2), Flags = U16(d, o + 4), Args = Array.Empty<byte>() };
            if (IsHexen)
            {
                line.Special = d[o + 6];
                line.Args = d.Slice(o + 7, 5).ToArray();
                line.Right = Index16(d, o + 12);
                line.Left = Index16(d, o + 14);
            }
            else
            {
                line.Special = U16(d, o + 6);
                line.Tag = S16(d, o + 8);
                line.Right = Index16(d, o + 10);
                line.Left = Index16(d, o + 12);
            }
            LineDefs[i] = line;
        }
    }

    private void ReadThings(ReadOnlySpan<byte> d)
    {
        var size = IsHexen ? 20 : 10;
        Things = new DoomThing[d.Length / size];
        for (int i = 0; i < Things.Length; ++i)
        {
            var o = i * size;
            if (IsHexen)
            {
                // tid, x, y, z, angle, type, flags, special, args[5]
                Things[i] = new DoomThing(S16(d, o), S16(d, o + 2), S16(d, o + 4), S16(d, o + 6), S16(d, o + 8), U16(d, o + 10), U16(d, o + 12),
                    d[o + 14], d.Slice(o + 15, 5).ToArray());
            }
            else
            {
                // x, y, angle, type, flags
                Things[i] = new DoomThing(0, S16(d, o), S16(d, o + 2), 0, S16(d, o + 4), U16(d, o + 6), U16(d, o + 8), 0, Array.Empty<byte>());
            }
        }
    }

    private void ReadSegs(ReadOnlySpan<byte> d)
    {
        Segs = new DoomSeg[d.Length / 12];
        for (int i = 0; i < Segs.Length; ++i)
        {
            var o = i * 12;
            Segs[i] = new DoomSeg { V1 = U16(d, o), V2 = U16(d, o + 2), LineDef = U16(d, o + 6), Side = S16(d, o + 8) };
        }
    }

    private void ReadSubsectors(ReadOnlySpan<byte> d)
    {
        Subsectors = new DoomSubsector[d.Length / 4];
        for (int i = 0; i < Subsectors.Length; ++i)
            Subsectors[i] = new DoomSubsector { SegCount = U16(d, i * 4), FirstSeg = U16(d, i * 4 + 2) };
    }

    private void ReadNodes(ReadOnlySpan<byte> d)
    {
        Nodes = new DoomNode[d.Length / 28];
        for (int i = 0; i < Nodes.Length; ++i)
        {
            var o = i * 28;
            Nodes[i] = new DoomNode
            {
                X = S16(d, o), Y = S16(d, o + 2), Dx = S16(d, o + 4), Dy = S16(d, o + 6),
                Right = Child16(U16(d, o + 24)),
                Left = Child16(U16(d, o + 26)),
            };
        }
    }

    private static int Child16(int value) => (value & 0x8000) != 0 ? (value & 0x7FFF) | SubsectorFlag : value;

    /// <summary>ZDoom extended nodes: "XNOD" is raw, "ZNOD" is zlib compressed. They hold their own extra vertices, segs, subsectors and nodes.</summary>
    private bool ReadExtendedNodes(ReadOnlySpan<byte> lump)
    {
        byte[] body;
        if (lump[0] == 'Z')
        {
            if (lump.Length < 6) return false;
            // Skip the two byte zlib header; what follows is a raw deflate stream.
            using var input = new MemoryStream(lump.Slice(6).ToArray());
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            try { deflate.CopyTo(output); }
            catch (InvalidDataException) { return false; }
            body = output.ToArray();
        }
        else
        {
            body = lump.Slice(4).ToArray();
        }

        var d = new ReadOnlySpan<byte>(body);
        var p = 0;
        bool Has(long bytes) => p + bytes <= body.Length;
        uint U32() { var v = BitConverter.ToUInt32(body, p); p += 4; return v; }

        if (!Has(8)) return false;
        var original = (int)U32();
        var added = (int)U32();
        if (added < 0 || !Has((long)added * 8)) return false;
        var vertices = new List<DoomVertex>(Vertices.Take(original));
        while (vertices.Count < original) vertices.Add(default);
        for (int i = 0; i < added; ++i)
        {
            var x = BitConverter.ToInt32(d.Slice(p, 4)) / 65536.0;
            var y = BitConverter.ToInt32(d.Slice(p + 4, 4)) / 65536.0;
            p += 8;
            vertices.Add(new DoomVertex { X = x, Y = y });
        }
        Vertices = vertices.ToArray();

        if (!Has(4)) return false;
        var subsectorCount = (int)U32();
        if (subsectorCount < 0 || !Has((long)subsectorCount * 4)) return false;
        Subsectors = new DoomSubsector[subsectorCount];
        var first = 0;
        for (int i = 0; i < subsectorCount; ++i)
        {
            var count = (int)U32();
            Subsectors[i] = new DoomSubsector { SegCount = count, FirstSeg = first };
            first += count;
        }

        if (!Has(4)) return false;
        var segCount = (int)U32();
        if (segCount < 0 || !Has((long)segCount * 11)) return false;
        Segs = new DoomSeg[segCount];
        for (int i = 0; i < segCount; ++i)
        {
            Segs[i] = new DoomSeg { V1 = (int)BitConverter.ToUInt32(d.Slice(p, 4)), V2 = (int)BitConverter.ToUInt32(d.Slice(p + 4, 4)), LineDef = U16(d, p + 8), Side = d[p + 10] };
            p += 11;
        }

        if (!Has(4)) return false;
        var nodeCount = (int)U32();
        if (nodeCount < 0 || !Has((long)nodeCount * 32)) return false;
        Nodes = new DoomNode[nodeCount];
        for (int i = 0; i < nodeCount; ++i)
        {
            Nodes[i] = new DoomNode
            {
                X = S16(d, p), Y = S16(d, p + 2), Dx = S16(d, p + 4), Dy = S16(d, p + 6),
                Right = Child32(BitConverter.ToUInt32(d.Slice(p + 24, 4))),
                Left = Child32(BitConverter.ToUInt32(d.Slice(p + 28, 4))),
            };
            p += 32;
        }
        return true;
    }

    private static int Child32(uint value) => (value & 0x80000000u) != 0 ? (int)(value & 0x7FFFFFFFu) | SubsectorFlag : (int)value;

    /// <summary>Descends the node tree to the subsector that contains the point. Returns -1 when the tree is empty or broken.</summary>
    public int FindSubsector(double x, double y)
    {
        if (Nodes.Length == 0) return Subsectors.Length > 0 ? 0 : -1;
        var child = Nodes.Length - 1;
        for (int guard = 0; guard < Nodes.Length + 1; ++guard)
        {
            var n = Nodes[child];
            var side = (x - n.X) * n.Dy - (y - n.Y) * n.Dx;
            child = side > 0 ? n.Right : n.Left;
            if ((child & SubsectorFlag) != 0) return (child & ~SubsectorFlag) < Subsectors.Length ? child & ~SubsectorFlag : -1;
            if (child < 0 || child >= Nodes.Length) return -1;
        }
        return -1;
    }

    /// <summary>The sector of a subsector: the sector on the front of its first usable seg. -1 when it cannot be told.</summary>
    public int SectorOfSubsector(int subsector)
    {
        var sub = Subsectors[subsector];
        for (int i = 0; i < sub.SegCount; ++i)
        {
            var segIndex = sub.FirstSeg + i;
            if (segIndex < 0 || segIndex >= Segs.Length) break;
            var seg = Segs[segIndex];
            if (seg.LineDef < 0 || seg.LineDef >= LineDefs.Length) continue;
            var line = LineDefs[seg.LineDef];
            var side = seg.Side == 0 ? line.Right : line.Left;
            if (side >= 0 && side < SideDefs.Length && SideDefs[side].Sector >= 0 && SideDefs[side].Sector < Sectors.Length)
                return SideDefs[side].Sector;
        }
        return -1;
    }
}

using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Tests.Doom3;

/// <summary>Writes small Doom 3 files for the tests: binary models and proc files, resource containers, text proc files, LWO objects.</summary>
internal static class Doom3TestBuilder
{
    public sealed class SurfaceSpec
    {
        public string Material = "textures/test/wall";
        public Vector3[] Positions = Array.Empty<Vector3>();
        public Vector2[] UVs = Array.Empty<Vector2>();
        public int[] Indices = Array.Empty<int>();
    }

    public sealed class Writer
    {
        public MemoryStream Stream { get; } = new MemoryStream();

        public void Byte(int b) => Stream.WriteByte((byte)b);

        public void Bool(bool b) => Byte(b ? 1 : 0);

        public void BigU16(int v) { Byte(v >> 8); Byte(v); }

        public void BigInt(int v) { Byte(v >> 24); Byte(v >> 16); Byte(v >> 8); Byte(v); }

        public void BigInt64(long v) { BigInt((int)(v >> 32)); BigInt((int)v); }

        public void BigFloat(float f) => BigInt(BitConverter.SingleToInt32Bits(f));

        public void LittleInt(int v) => Stream.Write(BitConverter.GetBytes(v), 0, 4);

        public void LittleFloat(float f) => Stream.Write(BitConverter.GetBytes(f), 0, 4);

        public void LittleVec3(Vector3 v) { LittleFloat(v.X); LittleFloat(v.Y); LittleFloat(v.Z); }

        public void String(string s)
        {
            LittleInt(s.Length);
            var bytes = Encoding.ASCII.GetBytes(s);
            Stream.Write(bytes, 0, bytes.Length);
        }

        public void Raw(byte[] bytes) => Stream.Write(bytes, 0, bytes.Length);

        public byte[] ToArray() => Stream.ToArray();
    }

    /// <summary>A binary render model of Doom 3 BFG Edition ("BRMl").</summary>
    public static byte[] BinaryModel(string name, params SurfaceSpec[] surfaces)
    {
        var w = new Writer();
        w.Raw(new byte[] { (byte)'B', (byte)'R', (byte)'M', 108 });
        w.BigInt64(0x4F0B434D);
        w.BigInt(surfaces.Length);
        for (int i = 0; i < surfaces.Length; ++i)
        {
            var s = surfaces[i];
            w.BigInt(i);
            w.String(s.Material);
            w.Bool(true);
            w.LittleVec3(s.Positions.Aggregate(Vector3.Min));
            w.LittleVec3(s.Positions.Aggregate(Vector3.Max));
            w.BigInt(0); // ambient view count
            w.Byte(1); w.Byte(1); w.Byte(0); w.Byte(0);
            w.BigInt(s.Positions.Length);
            w.BigInt(s.Positions.Length);
            for (int v = 0; v < s.Positions.Length; ++v)
            {
                w.LittleVec3(s.Positions[v]);
                w.BigU16(BitConverter.HalfToUInt16Bits((Half)s.UVs[v].X));
                w.BigU16(BitConverter.HalfToUInt16Bits((Half)s.UVs[v].Y));
                w.Byte(128); w.Byte(128); w.Byte(255); w.Byte(255); // normal: +Z
                w.Raw(new byte[12]); // tangent, color, color2
            }
            w.BigInt(0); // pre-light shadow vertexes
            w.BigInt(s.Indices.Length);
            foreach (var index in s.Indices) w.BigU16(index);
            w.BigInt(0); // silhouette indexes
            w.BigInt(0); // mirrored vertexes
            w.BigInt(0); // duplicate vertexes
            w.BigInt(0); // silhouette edges
            w.Bool(false); // dominant triangles
            w.Raw(new byte[12]);
        }
        w.Raw(new byte[24]); // bounds
        w.Raw(new byte[12]);
        w.String(name);
        w.Raw(new byte[9]);
        return w.ToArray();
    }

    public sealed class PortalSpec
    {
        public int PositiveArea;
        public int NegativeArea;
        public Vector3[] Points = Array.Empty<Vector3>();
    }

    /// <summary>A ".bproc" file: the area models, the named models, the portals and the node tree.</summary>
    public static byte[] BinaryProc(string mapName, (string name, SurfaceSpec[] surfaces)[] models, int numAreas, PortalSpec[] portals, (Vector4 plane, int positive, int negative)[] nodes)
    {
        var w = new Writer();
        w.Raw(new byte[] { (byte)'P', (byte)'R', (byte)'O', 1 });
        w.BigInt(models.Length + 2);
        w.String(mapName);
        w.BigInt64(0x50206 * 0x1000L);
        foreach (var (name, surfaces) in models)
        {
            w.String("shadowmodel"); // the original BFG files store every model with this type
            w.String(name);
            w.Raw(BinaryModel(name, surfaces));
        }
        w.String("interAreaPortals");
        w.BigInt(numAreas);
        w.BigInt(portals.Length);
        foreach (var p in portals)
        {
            w.BigInt(p.Points.Length);
            w.BigInt(p.PositiveArea);
            w.BigInt(p.NegativeArea);
            foreach (var pt in p.Points) { w.BigFloat(pt.X); w.BigFloat(pt.Y); w.BigFloat(pt.Z); }
        }
        w.String("nodes");
        w.BigInt(nodes.Length);
        foreach (var (plane, positive, negative) in nodes)
        {
            w.BigFloat(plane.X); w.BigFloat(plane.Y); w.BigFloat(plane.Z); w.BigFloat(plane.W);
            w.BigInt(positive);
            w.BigInt(negative);
        }
        return w.ToArray();
    }

    /// <summary>A BFG Edition ".resources" container.</summary>
    public static byte[] Resources(params (string name, byte[] data)[] files)
    {
        var w = new Writer();
        w.BigInt(unchecked((int)0xD000000D));
        w.BigInt(0); // table offset, patched below
        w.BigInt(0); // table size
        var offsets = new List<int>();
        foreach (var (_, data) in files)
        {
            offsets.Add((int)w.Stream.Length);
            w.Raw(data);
        }
        var tableStart = (int)w.Stream.Length;
        w.BigInt(files.Length);
        for (int i = 0; i < files.Length; ++i)
        {
            w.LittleInt(files[i].name.Length);
            w.Raw(Encoding.ASCII.GetBytes(files[i].name));
            w.BigInt(offsets[i]);
            w.BigInt(files[i].data.Length);
        }
        var bytes = w.ToArray();
        var tableSize = bytes.Length - tableStart;
        void PutBig(int at, int v) { bytes[at] = (byte)(v >> 24); bytes[at + 1] = (byte)(v >> 16); bytes[at + 2] = (byte)(v >> 8); bytes[at + 3] = (byte)v; }
        PutBig(4, tableStart);
        PutBig(8, tableSize);
        return bytes;
    }

    /// <summary>A ".bimage" with one uncompressed RGBA8 level.</summary>
    public static byte[] BImageRgba8(int width, int height, Color32[] pixels, int colorFormat = 0)
    {
        var w = new Writer();
        w.BigInt64(0x4F0B4000);
        w.BigInt(0x0A4D4942); // "BIM\n"
        w.BigInt(1); // 2D
        w.BigInt(1); // RGBA8
        w.BigInt(colorFormat);
        w.BigInt(width);
        w.BigInt(height);
        w.BigInt(1);
        w.BigInt(0);
        w.BigInt(0);
        w.BigInt(width);
        w.BigInt(height);
        w.BigInt(width * height * 4);
        foreach (var p in pixels) { w.Byte(p.R); w.Byte(p.G); w.Byte(p.B); w.Byte(p.A); }
        return w.ToArray();
    }

    /// <summary>A text proc file with the given areas (each a square floor of 64 units), one portal between area 0 and area 1 at x = 64, and a node that separates them.</summary>
    public static string TextProc(string material = "textures/test/wall")
    {
        var sb = new StringBuilder();
        sb.AppendLine("mapProcFile003");
        sb.AppendLine();
        for (int area = 0; area < 2; ++area)
        {
            var x = area * 64;
            sb.AppendLine($"model {{ /* name = */ \"_area{area}\" /* numSurfaces = */ 1");
            sb.AppendLine($"/* surface 0 */ {{ \"{material}\" /* numVerts = */ 4 /* numIndexes = */ 6");
            sb.AppendLine($"( {x} 0 0 0 0 0 0 1 ) ( {x + 64} 0 0 1 0 0 0 1 ) ( {x + 64} 64 0 1 1 0 0 1 ) ( {x} 64 0 0 1 0 0 1 )");
            sb.AppendLine("0 2 1 0 3 2");
            sb.AppendLine("}");
            sb.AppendLine("}");
        }
        sb.AppendLine("interAreaPortals {");
        sb.AppendLine("/* numAreas = */ 2");
        sb.AppendLine("/* numIAP = */ 1");
        sb.AppendLine("/* iap 0 */ 4 0 1 ( 64 0 0 ) ( 64 64 0 ) ( 64 64 64 ) ( 64 0 64 )");
        sb.AppendLine("}");
        sb.AppendLine("nodes { /* numNodes = */ 1");
        sb.AppendLine("/* node 0 */ ( 1 0 0 -64 ) -2 -1");
        sb.AppendLine("}");
        sb.AppendLine("shadowModel { \"_prelight_light_1\" 0 0 }");
        return sb.ToString();
    }

    /// <summary>A LWO2 object with one triangle (in LightWave's Y-up space) on the surface "textures/test/wall", with UVs.</summary>
    public static byte[] Lwo2Triangle()
    {
        byte[] Chunk(string id, byte[] body)
        {
            var w = new Writer();
            w.Raw(Encoding.ASCII.GetBytes(id));
            w.BigInt(body.Length);
            w.Raw(body);
            if ((body.Length & 1) != 0) w.Byte(0);
            return w.ToArray();
        }

        byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

        var tag = Encoding.ASCII.GetBytes("textures/test/wall\0"); // 19 bytes: padded to 20
        var tags = new byte[tag.Length + 1];
        tag.CopyTo(tags, 0);

        var pnts = new Writer();
        foreach (var p in new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) })
        { pnts.BigFloat(p.X); pnts.BigFloat(p.Y); pnts.BigFloat(p.Z); }

        var pols = new Writer();
        pols.Raw(Encoding.ASCII.GetBytes("FACE"));
        pols.BigU16(3); pols.BigU16(0); pols.BigU16(1); pols.BigU16(2);

        var ptag = new Writer();
        ptag.Raw(Encoding.ASCII.GetBytes("SURF"));
        ptag.BigU16(0); ptag.BigU16(0);

        var vmap = new Writer();
        vmap.Raw(Encoding.ASCII.GetBytes("TXUV"));
        vmap.BigU16(2);
        vmap.Raw(Encoding.ASCII.GetBytes("uv\0\0")); // "uv" padded to an even length
        var uvs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1) };
        for (int i = 0; i < 3; ++i) { vmap.BigU16(i); vmap.BigFloat(uvs[i].X); vmap.BigFloat(uvs[i].Y); }

        var body = Cat(Encoding.ASCII.GetBytes("LWO2"), Chunk("TAGS", tags), Chunk("PNTS", pnts.ToArray()), Chunk("VMAP", vmap.ToArray()), Chunk("POLS", pols.ToArray()), Chunk("PTAG", ptag.ToArray()));
        var file = new Writer();
        file.Raw(Encoding.ASCII.GetBytes("FORM"));
        file.BigInt(body.Length);
        file.Raw(body);
        return file.ToArray();
    }

    /// <summary>A binary collision model ("BCM" magic) of a flat square polygon (normal +Z at the height of its points) and a box brush around it, with a two leaf tree.</summary>
    public static byte[] BinaryCollisionModel(string name, Vector3 min, Vector3 max, string polygonMaterial, int polygonContents, int brushContents)
    {
        var w = new Writer();
        w.BigInt(0x424F0064);
        w.BigInt64(0x4F0B4000);
        w.String(name);
        foreach (var v in new[] { min, max }) { w.BigFloat(v.X); w.BigFloat(v.Y); w.BigFloat(v.Z); }
        w.BigInt(polygonContents | brushContents);
        w.Byte(0); // not convex
        foreach (var count in new[] { 4, 5, 1, 1, 3, 2, 2, 0, 0, 0, 0 }) w.BigInt(count);

        var z = max.Z;
        var corners = new[] { new Vector3(min.X, min.Y, z), new Vector3(max.X, min.Y, z), new Vector3(max.X, max.Y, z), new Vector3(min.X, max.Y, z) };
        foreach (var c in corners) { w.BigFloat(c.X); w.BigFloat(c.Y); w.BigFloat(c.Z); w.Raw(new byte[12]); }

        for (int edge = 0; edge < 5; ++edge)
        {
            w.BigInt(0); w.BigU16(0); w.BigU16(edge == 0 ? 0 : 1); w.BigInt(0); w.BigInt(0);
            w.BigInt(edge == 0 ? 0 : edge - 1); w.BigInt(edge == 0 ? 0 : edge % 4);
            w.Raw(new byte[12]);
        }
        w.BigInt(100); // polygon memory
        w.BigInt(100); // brush memory

        w.BigInt(1);
        w.String(polygonMaterial);

        // polygon: material, edges, bounds, check count, contents, plane, edge list
        w.BigInt(0); w.BigInt(4);
        foreach (var v in new[] { new Vector3(min.X, min.Y, z), new Vector3(max.X, max.Y, z) }) { w.BigFloat(v.X); w.BigFloat(v.Y); w.BigFloat(v.Z); }
        w.BigInt(0); w.BigInt(polygonContents);
        w.BigFloat(0); w.BigFloat(0); w.BigFloat(1); w.BigFloat(-z);
        for (int e = 1; e <= 4; ++e) w.BigInt(e);

        // brush: material, planes, check count, bounds, contents, primitive, planes
        w.BigInt(0); w.BigInt(6); w.BigInt(0);
        foreach (var v in new[] { min, max }) { w.BigFloat(v.X); w.BigFloat(v.Y); w.BigFloat(v.Z); }
        w.BigInt(brushContents); w.BigInt(7);
        var planes = new[]
        {
            (1f, 0f, 0f, -max.X), (-1f, 0f, 0f, min.X), (0f, 1f, 0f, -max.Y), (0f, -1f, 0f, min.Y), (0f, 0f, 1f, -max.Z), (0f, 0f, -1f, min.Z),
        };
        foreach (var (a, b, c, d) in planes) { w.BigFloat(a); w.BigFloat(b); w.BigFloat(c); w.BigFloat(d); }

        // tree: the root splits at x = 0 (axis 0); both leaves list the polygon and the brush
        w.BigInt(0); w.BigFloat(0); w.BigInt(-1); w.BigInt(-1);
        for (int leaf = 0; leaf < 2; ++leaf)
        {
            w.BigInt(-1); w.BigFloat(0);
            w.BigInt(0); w.BigInt(-1);
            w.BigInt(0); w.BigInt(-1);
        }
        return w.ToArray();
    }

    /// <summary>A ".bcm" file with the given models.</summary>
    public static byte[] BinaryCollisionFile(params byte[][] models)
    {
        var w = new Writer();
        w.BigInt(models.Length);
        w.String(string.Empty);
        w.BigInt(1234);
        w.String("CM");
        w.String("1.00");
        foreach (var model in models) w.Raw(model);
        return w.ToArray();
    }

    /// <summary>The text form (".cm") of a model like the one of <see cref="BinaryCollisionModel"/>, with a polygon and a brush, using the Doom 3 syntax.</summary>
    public static string TextCollisionFile(string name, string polygonMaterial, string brushContents)
    {
        return $@"CM ""1.00""

1234

collisionModel ""{name}"" {{
vertices {{ /* numVertices = */ 4
/* 0 */ ( 0 0 16 )
/* 1 */ ( 16 0 16 )
/* 2 */ ( 16 16 16 )
/* 3 */ ( 0 16 16 )
}}
edges {{ /* numEdges = */ 5
/* 0 */ ( 0 0 ) 0 0
/* 1 */ ( 0 1 ) 0 1
/* 2 */ ( 1 2 ) 0 1
/* 3 */ ( 2 3 ) 0 1
/* 4 */ ( 3 0 ) 0 1
}}
nodes {{
( 0 8 )
( -1 0 )
( -1 0 )
}}
polygons /* polygonMemory = */ 100 {{
4 ( 1 2 3 4 ) ( 0 0 1 ) 16 ( 0 0 16 ) ( 16 16 16 ) ""{polygonMaterial}""
}}
brushes /* brushMemory = */ 100 {{
6 {{
( 1 0 0 ) 16
( -1 0 0 ) 0
( 0 1 0 ) 16
( 0 -1 0 ) 0
( 0 0 1 ) 16
( 0 0 -1 ) 0
}} ( 0 0 0 ) ( 16 16 16 ) ""{brushContents}""
}}
}}
";
    }
}

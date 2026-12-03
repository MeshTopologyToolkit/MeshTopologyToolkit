using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Lwo;

/// <summary>Reads LightWave 2 object files (.lwo): TAGS, PNTS, POLS (FACE), PTAG (SURF), VMAP/VMAD (TXUV) and SURF (COLR, SMAN).</summary>
public static class LwoReader
{
    /// <summary>True when <paramref name="data"/> starts like a LightWave object file ("FORM", size, "LWO2" or "LWOB").</summary>
    public static bool HasMagic(byte[] data)
        => data.Length >= 12 && data[0] == 'F' && data[1] == 'O' && data[2] == 'R' && data[3] == 'M' && data[8] == 'L' && data[9] == 'W' && data[10] == 'O';

    /// <exception cref="InvalidDataException">The data is not a LightWave 2 object file.</exception>
    public static LwoObject Read(byte[] data)
    {
        if (!HasMagic(data)) throw new InvalidDataException("Not a LightWave object file.");
        if (data[11] != '2') throw new InvalidDataException("Only LWO2 files are supported.");

        var obj = new LwoObject();
        var pending = new List<(int poly, int tag)>();

        var pos = 12;
        while (pos + 8 <= data.Length)
        {
            var id = Encoding.ASCII.GetString(data, pos, 4);
            var size = ReadInt(data, pos + 4);
            var start = pos + 8;
            if (size < 0 || start + size > data.Length) break;
            var end = start + size;
            switch (id)
            {
                case "TAGS":
                {
                    var p = start;
                    while (p < end) obj.Tags.Add(ReadString(data, ref p, end));
                    break;
                }
                case "PNTS":
                    for (var p = start; p + 12 <= end; p += 12)
                        obj.Points.Add(new Vector3(ReadFloat(data, p), ReadFloat(data, p + 4), ReadFloat(data, p + 8)));
                    break;
                case "POLS":
                {
                    if (end - start < 4 || Encoding.ASCII.GetString(data, start, 4) != "FACE") break;
                    var p = start + 4;
                    while (p + 2 <= end)
                    {
                        var count = ReadU16(data, p) & 0x3ff;
                        p += 2;
                        var points = new int[count];
                        for (int i = 0; i < count; ++i) points[i] = ReadVx(data, ref p);
                        obj.Polygons.Add(new LwoPolygon(points, -1));
                    }
                    break;
                }
                case "PTAG":
                {
                    if (end - start < 4 || Encoding.ASCII.GetString(data, start, 4) != "SURF") break;
                    var p = start + 4;
                    while (p < end)
                    {
                        var poly = ReadVx(data, ref p);
                        var tag = ReadU16(data, p);
                        p += 2;
                        pending.Add((poly, tag));
                    }
                    break;
                }
                case "VMAP":
                case "VMAD":
                {
                    if (end - start < 6 || Encoding.ASCII.GetString(data, start, 4) != "TXUV") break;
                    var dim = ReadU16(data, start + 4);
                    if (dim != 2) break;
                    var p = start + 6;
                    ReadString(data, ref p, end);
                    while (p < end)
                    {
                        var point = ReadVx(data, ref p);
                        var poly = id == "VMAD" ? ReadVx(data, ref p) : -1;
                        var uv = new Vector2(ReadFloat(data, p), ReadFloat(data, p + 4));
                        p += 8;
                        if (id == "VMAP") obj.SetPointUv(point, uv);
                        else obj.SetCornerUv(poly, point, uv);
                    }
                    break;
                }
                case "SURF":
                {
                    var p = start;
                    var surfaceName = ReadString(data, ref p, end);
                    ReadString(data, ref p, end); // parent
                    var surface = new LwoSurface(surfaceName);
                    while (p + 6 <= end)
                    {
                        var sub = Encoding.ASCII.GetString(data, p, 4);
                        var subSize = ReadU16(data, p + 4);
                        if (sub == "SMAN" && subSize >= 4) surface.SmoothingAngle = ReadFloat(data, p + 6);
                        else if (sub == "COLR" && subSize >= 12) surface.Color = new Vector3(ReadFloat(data, p + 6), ReadFloat(data, p + 10), ReadFloat(data, p + 14));
                        p += 6 + subSize;
                    }
                    obj.Surfaces[surfaceName] = surface;
                    break;
                }
            }
            pos = end + (size & 1);
        }

        foreach (var (poly, tag) in pending)
        {
            if (poly >= 0 && poly < obj.Polygons.Count) obj.Polygons[poly].SurfaceTag = tag;
        }
        return obj;
    }

    private static int ReadVx(byte[] data, ref int p)
    {
        if (data[p] == 0xFF)
        {
            var v = (data[p + 1] << 16) | (data[p + 2] << 8) | data[p + 3];
            p += 4;
            return v;
        }
        var s = (data[p] << 8) | data[p + 1];
        p += 2;
        return s;
    }

    private static string ReadString(byte[] data, ref int p, int end)
    {
        var s = p;
        while (p < end && data[p] != 0) ++p;
        var text = Encoding.ASCII.GetString(data, s, p - s);
        ++p; // the terminator
        if (((p - s) & 1) != 0) ++p; // padded to an even length
        return text;
    }

    private static int ReadInt(byte[] d, int p) => d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3];

    private static int ReadU16(byte[] d, int p) => d[p] << 8 | d[p + 1];

    private static float ReadFloat(byte[] d, int p) => BitConverter.Int32BitsToSingle(ReadInt(d, p));
}

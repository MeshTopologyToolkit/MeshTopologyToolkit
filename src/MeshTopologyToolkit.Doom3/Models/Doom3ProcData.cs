using System.Numerics;

namespace MeshTopologyToolkit.Doom3;

/// <summary>An opening between two areas of the map: a convex polygon. The points are counter-clockwise seen from the negative area, so <see cref="Plane"/> (which faces the positive area) is the reverse of their winding.</summary>
public sealed class Doom3Portal
{
    public Doom3Portal(int positiveArea, int negativeArea, IReadOnlyList<Vector3> points)
    {
        PositiveArea = positiveArea;
        NegativeArea = negativeArea;
        Points = points;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var p in points)
        {
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        if (points.Count == 0) min = max = Vector3.Zero;
        BoundsMin = min;
        BoundsMax = max;
    }

    /// <summary>The area in front of <see cref="Plane"/>.</summary>
    public int PositiveArea { get; }

    /// <summary>The area behind <see cref="Plane"/>.</summary>
    public int NegativeArea { get; }

    public IReadOnlyList<Vector3> Points { get; }

    /// <summary>The box around the points. Doors that close the portal are found by their bounds, see <see cref="Doom3Map.FindPortal"/>.</summary>
    public Vector3 BoundsMin { get; }

    public Vector3 BoundsMax { get; }

    public Vector3 Center => (BoundsMin + BoundsMax) * 0.5f;

    /// <summary>The plane of the portal, facing the positive area: dot(normal, p) + w is positive in <see cref="PositiveArea"/> and negative in <see cref="NegativeArea"/>.</summary>
    public Vector4 Plane
    {
        get
        {
            if (Points.Count < 3) return Vector4.Zero;
            var n = Vector3.Zero;
            for (int i = 0; i < Points.Count; ++i)
                n += Vector3.Cross(Points[i], Points[(i + 1) % Points.Count]);
            var l = n.Length();
            if (l < 1e-9f) return Vector4.Zero;
            n /= -l; // the points wind counter-clockwise seen from the negative area
            return new Vector4(n, -Vector3.Dot(n, Points[0]));
        }
    }
}

/// <summary>A node of the binary tree that maps a point of the world to an area (it is not the Quake BSP: only the cuts needed to tell the areas apart).</summary>
public sealed class Doom3AreaNode
{
    public Doom3AreaNode(Vector4 plane, int positiveChild, int negativeChild)
    {
        Plane = plane;
        PositiveChild = positiveChild;
        NegativeChild = negativeChild;
    }

    /// <summary>Plane normal (x, y, z) and distance (w): a point is in front when dot(normal, p) + w is not negative.</summary>
    public Vector4 Plane { get; }

    /// <summary>Child in front of the plane. A positive value is the index of a node, zero is solid space, a negative value is area (-1 - value).</summary>
    public int PositiveChild { get; }

    public int NegativeChild { get; }
}

/// <summary>What a .proc or .bproc file holds: the models (areas and entity brush models), the portals between areas and the node tree.</summary>
internal sealed class Doom3ProcData
{
    public List<Doom3Model> Models { get; } = new List<Doom3Model>();

    public int NumAreas { get; set; }

    public List<Doom3Portal> Portals { get; } = new List<Doom3Portal>();

    public List<Doom3AreaNode> Nodes { get; } = new List<Doom3AreaNode>();

    /// <summary>Name of the .map file the proc file was built from (binary files only).</summary>
    public string? MapName { get; set; }

    public static bool IsAreaModel(string name) => name.StartsWith("_area", StringComparison.OrdinalIgnoreCase);

    public static bool IsShadowModel(string name) => name.StartsWith("_prelight_", StringComparison.OrdinalIgnoreCase);

    public static int AreaIndex(string name)
        => IsAreaModel(name) && int.TryParse(name.AsSpan(5), out var n) ? n : -1;

    public static bool HasBinaryMagic(byte[] data)
        => data.Length >= 4 && data[0] == 'P' && data[1] == 'R' && data[2] == 'O' && (data[3] == 1 || data[3] == 2);

    /// <summary>Reads a ".bproc" file of Doom 3 BFG Edition.</summary>
    public static Doom3ProcData ParseBinary(byte[] data)
    {
        var r = new BigReader(data);
        if (!HasBinaryMagic(data)) throw new InvalidDataException("Not a binary proc file.");
        r.Skip(4);
        var entries = r.ReadBigInt();
        var result = new Doom3ProcData { MapName = r.ReadString() };
        r.ReadBigInt64(); // time stamp
        for (int i = 0; i < entries; ++i)
        {
            var type = r.ReadString().ToLowerInvariant();
            switch (type)
            {
                case "model":
                case "shadowmodel":
                {
                    var name = r.ReadString();
                    var model = BinaryModelReader.Read(r, name);
                    if (!IsShadowModel(name)) result.Models.Add(model);
                    break;
                }
                case "interareaportals":
                {
                    result.NumAreas = r.ReadBigInt();
                    var count = r.ReadBigInt();
                    if (count < 0 || count > 1_000_000) throw new InvalidDataException("Invalid portal count.");
                    for (int p = 0; p < count; ++p)
                    {
                        var numPoints = r.ReadBigInt();
                        var a1 = r.ReadBigInt();
                        var a2 = r.ReadBigInt();
                        if (numPoints < 0 || numPoints > 1024) throw new InvalidDataException("Invalid portal size.");
                        var points = new List<Vector3>(numPoints);
                        for (int k = 0; k < numPoints; ++k)
                            points.Add(new Vector3(r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat()));
                        result.Portals.Add(new Doom3Portal(a1, a2, points));
                    }
                    break;
                }
                case "nodes":
                {
                    var count = r.ReadBigInt();
                    if (count < 0 || count > 10_000_000) throw new InvalidDataException("Invalid node count.");
                    for (int n = 0; n < count; ++n)
                    {
                        var plane = new Vector4(r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat(), r.ReadBigFloat());
                        result.Nodes.Add(new Doom3AreaNode(plane, r.ReadBigInt(), r.ReadBigInt()));
                    }
                    break;
                }
                default:
                    throw new InvalidDataException($"Unexpected entry '{type}' in a binary proc file.");
            }
        }
        return result;
    }

    /// <summary>Reads a text ".proc" file of Doom 3.</summary>
    public static Doom3ProcData ParseText(string text)
    {
        var lexer = new IdLexer(text);
        var id = lexer.NextString();
        if (!id.StartsWith("mapProcFile", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Not a proc file.");
        var result = new Doom3ProcData();
        while (!lexer.AtEnd)
        {
            var token = lexer.NextString();
            if (string.Equals(token, "model", StringComparison.OrdinalIgnoreCase))
            {
                var model = ParseModel(lexer);
                if (!IsShadowModel(model.Name)) result.Models.Add(model);
            }
            else if (string.Equals(token, "shadowModel", StringComparison.OrdinalIgnoreCase))
            {
                lexer.SkipBracedSection();
            }
            else if (string.Equals(token, "interAreaPortals", StringComparison.OrdinalIgnoreCase))
            {
                lexer.Expect("{");
                result.NumAreas = lexer.NextInt();
                var count = lexer.NextInt();
                for (int i = 0; i < count; ++i)
                {
                    var numPoints = lexer.NextInt();
                    var a1 = lexer.NextInt();
                    var a2 = lexer.NextInt();
                    var points = new List<Vector3>(numPoints);
                    for (int k = 0; k < numPoints; ++k) points.Add(lexer.NextVector3());
                    result.Portals.Add(new Doom3Portal(a1, a2, points));
                }
                lexer.Expect("}");
            }
            else if (string.Equals(token, "nodes", StringComparison.OrdinalIgnoreCase))
            {
                lexer.Expect("{");
                var count = lexer.NextInt();
                for (int i = 0; i < count; ++i)
                {
                    var p = lexer.NextVector(4);
                    result.Nodes.Add(new Doom3AreaNode(new Vector4(p[0], p[1], p[2], p[3]), lexer.NextInt(), lexer.NextInt()));
                }
                lexer.Expect("}");
            }
            else
            {
                throw new InvalidDataException($"Unexpected '{token}' in a proc file.");
            }
        }
        return result;
    }

    private static Doom3Model ParseModel(IdLexer lexer)
    {
        lexer.Expect("{");
        var model = new Doom3Model(lexer.NextString());
        var numSurfaces = lexer.NextInt();
        for (int s = 0; s < numSurfaces; ++s)
        {
            lexer.Expect("{");
            var surface = new Doom3Surface(lexer.NextString());
            var numVerts = lexer.NextInt();
            var numIndexes = lexer.NextInt();
            for (int v = 0; v < numVerts; ++v)
            {
                var f = lexer.NextVector(8);
                surface.Positions.Add(new Vector3(f[0], f[1], f[2]));
                surface.TexCoords.Add(new Vector2(f[3], f[4]));
                surface.Normals.Add(new Vector3(f[5], f[6], f[7]));
            }
            for (int i = 0; i < numIndexes; ++i) surface.Indices.Add(lexer.NextInt());
            lexer.Expect("}");
            if (surface.HasGeometry) model.Surfaces.Add(surface);
        }
        lexer.Expect("}");
        return model;
    }
}

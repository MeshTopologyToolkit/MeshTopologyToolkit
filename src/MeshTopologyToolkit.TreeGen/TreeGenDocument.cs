using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace MeshTopologyToolkit.TreeGen;

/// <summary>An RGBA8 image of a tree material; the first row is the row at v = 0.</summary>
public sealed class TreeGenImage
{
    public TreeGenImage(int width, int height, byte[] rgba)
    {
        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Rgba { get; }
}

/// <summary>A surface of the tree: "bark", "leaf" or "cut" (sawn wood).</summary>
public sealed class TreeGenMaterial
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Coverage of the leaves, 0..1; below 1 the upstream engines drop a part of the pixels.</summary>
    public float Opacity { get; set; } = 1f;

    /// <summary>Base colour (sRGB), alpha is the cut-out mask.</summary>
    public TreeGenImage Albedo { get; set; } = null!;

    /// <summary>Tangent space normals, +Y.</summary>
    public TreeGenImage Normal { get; set; } = null!;

    /// <summary>Occlusion (R), roughness (G), metalness (B).</summary>
    public TreeGenImage Orm { get; set; } = null!;
}

/// <summary>The triangles of one material at one level of detail.</summary>
public sealed class TreeGenPart
{
    public string Material { get; set; } = string.Empty;

    public Vector3[] Positions { get; set; } = Array.Empty<Vector3>();

    public Vector3[] Normals { get; set; } = Array.Empty<Vector3>();

    /// <summary>Linear tint of each vertex; can be above 1.</summary>
    public Vector3[] Colors { get; set; } = Array.Empty<Vector3>();

    public Vector2[] TexCoords { get; set; } = Array.Empty<Vector2>();

    /// <summary>Four bytes per vertex: base-to-tip weight, phase in turns, flexibility, blade span in metres (at most 1).</summary>
    public byte[] Wind { get; set; } = Array.Empty<byte>();

    public int[] Indices { get; set; } = Array.Empty<int>();
}

public sealed class TreeGenLevel
{
    /// <summary>The level is used while the tree is lower than this fraction of the screen height (level 0: 1).</summary>
    public float Below { get; set; } = 1f;

    public List<TreeGenPart> Parts { get; } = new List<TreeGenPart>();
}

/// <summary>A trunk or branch capsule: two end points of the axis and a radius.</summary>
public sealed class TreeGenCapsule
{
    public string Part { get; set; } = string.Empty;

    public Vector3 Start { get; set; }

    public Vector3 End { get; set; }

    public float Radius { get; set; }
}

public sealed class TreeGenWind
{
    public float Strength { get; set; }

    /// <summary>Degrees, from +X towards +Z.</summary>
    public float Direction { get; set; }

    public float Speed { get; set; } = 1f;

    public float Flutter { get; set; } = 1f;

    /// <summary>Leaf flutter frequency in Hz; 0 varies it from leaf to leaf.</summary>
    public float FlutterHz { get; set; }

    /// <summary>Stone and the like: no wind.</summary>
    public bool Rigid { get; set; }
}

/// <summary>
/// The content of a TreeGen Studio engine file (<c>.treegen</c>, magic <c>TGE1</c>). The space is that of glTF: right-handed, Y up, metres,
/// counter-clockwise front faces.
/// </summary>
public sealed class TreeGenDocument
{
    private const uint Magic = 0x31454754; // "TGE1"
    private const int MaxHeaderSize = 1048576;
    private const int MaxVertices = 4_000_000;
    private const int MaxIndices = 18_000_000;
    private const int MaxImageSize = 4096;
    private const int MaxLevels = 6;
    private const int MaxMaterials = 3;
    private const int MaxCapsules = 64;

    public float Height { get; set; }

    public TreeGenWind Wind { get; set; } = new TreeGenWind();

    /// <summary>The recipe the tree was grown from, as JSON text.</summary>
    public string Recipe { get; set; } = "{}";

    public List<TreeGenCapsule> Capsules { get; } = new List<TreeGenCapsule>();

    public List<TreeGenMaterial> Materials { get; } = new List<TreeGenMaterial>();

    public List<TreeGenLevel> Levels { get; } = new List<TreeGenLevel>();

    /// <exception cref="InvalidDataException">The stream is not a valid <c>.treegen</c> file.</exception>
    public static TreeGenDocument Read(Stream stream)
    {
        if (stream == null) throw new ArgumentNullException(nameof(stream));
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            copy.Position = 0;
            stream = copy;
        }

        Span<byte> prefix = stackalloc byte[8];
        Fill(stream, prefix);
        if (BitConverter.ToUInt32(prefix) != Magic) throw new InvalidDataException("Not a TreeGen engine file (TGE1).");
        int size = BitConverter.ToInt32(prefix.Slice(4));
        Check(size > 1 && size <= MaxHeaderSize, "header size");
        var header = new byte[size];
        Fill(stream, header);

        try
        {
            using var json = JsonDocument.Parse(header);
            return Read(stream, json.RootElement);
        }
        catch (Exception e) when (e is JsonException || e is InvalidOperationException || e is KeyNotFoundException || e is FormatException)
        {
            throw new InvalidDataException("The header of the TreeGen file is not valid: " + e.Message, e);
        }
    }

    private static TreeGenDocument Read(Stream stream, JsonElement header)
    {
        var document = new TreeGenDocument { Height = header.GetProperty("height").GetSingle() };
        Check(document.Height > 0 && document.Height < 10000, "height");
        if (header.TryGetProperty("recipe", out var recipe)) document.Recipe = recipe.GetRawText();

        if (header.TryGetProperty("wind", out var wind))
        {
            document.Wind = new TreeGenWind
            {
                Strength = Number(wind, "strength", 0f),
                Direction = Number(wind, "direction", 0f),
                Speed = Number(wind, "speed", 1f),
                Flutter = Number(wind, "flutter", 1f),
                FlutterHz = Number(wind, "flutterHz", 0f),
                Rigid = wind.TryGetProperty("rigid", out var rigid) && rigid.GetBoolean(),
            };
        }

        if (header.TryGetProperty("capsules", out var capsules))
        {
            Check(capsules.GetArrayLength() <= MaxCapsules, "capsule count");
            foreach (var capsule in capsules.EnumerateArray())
            {
                document.Capsules.Add(new TreeGenCapsule
                {
                    Part = capsule.TryGetProperty("part", out var part) ? part.GetString() ?? string.Empty : string.Empty,
                    Start = Point(capsule.GetProperty("start")),
                    End = Point(capsule.GetProperty("end")),
                    Radius = capsule.GetProperty("radius").GetSingle(),
                });
            }
        }

        var materials = header.GetProperty("materials");
        Check(materials.GetArrayLength() >= 1 && materials.GetArrayLength() <= MaxMaterials, "material count");
        foreach (var source in materials.EnumerateArray())
        {
            var maps = source.GetProperty("maps");
            Check(maps.GetArrayLength() == 3, "map count");
            document.Materials.Add(new TreeGenMaterial
            {
                Name = source.GetProperty("name").GetString() ?? string.Empty,
                Opacity = Number(source, "opacity", 1f),
                Albedo = ReadImage(stream, maps[0]),
                Normal = ReadImage(stream, maps[1]),
                Orm = ReadImage(stream, maps[2]),
            });
        }

        var levels = header.GetProperty("levels");
        Check(levels.GetArrayLength() >= 1 && levels.GetArrayLength() <= MaxLevels, "level count");
        foreach (var source in levels.EnumerateArray())
        {
            var level = new TreeGenLevel { Below = Number(source, "below", 1f) };
            var parts = source.GetProperty("parts");
            Check(parts.GetArrayLength() <= MaxMaterials, "part count");
            foreach (var part in parts.EnumerateArray())
                level.Parts.Add(ReadPart(stream, part, document.Materials));
            document.Levels.Add(level);
        }

        Check(stream.Position == stream.Length, "data after the last part");
        return document;
    }

    private static TreeGenImage ReadImage(Stream stream, JsonElement size)
    {
        int width = size.GetProperty("width").GetInt32();
        int height = size.GetProperty("height").GetInt32();
        Check(width > 0 && width <= MaxImageSize && height > 0 && height <= MaxImageSize, "image size");
        Check(stream.Length - stream.Position >= (long)width * height * 4, "image data");
        var rgba = new byte[width * height * 4];
        Fill(stream, rgba);
        return new TreeGenImage(width, height, rgba);
    }

    private static TreeGenPart ReadPart(Stream stream, JsonElement source, List<TreeGenMaterial> materials)
    {
        var name = source.GetProperty("name").GetString() ?? string.Empty;
        Check(materials.Exists(m => m.Name == name), "part without a material");
        int vertices = source.GetProperty("n").GetInt32();
        int indices = source.GetProperty("i").GetInt32();
        Check(vertices >= 3 && vertices <= MaxVertices, "vertex count");
        Check(indices >= 3 && indices <= MaxIndices && indices % 3 == 0, "index count");
        // position, normal, colour (12 bytes each), uv (8), wind (4).
        Check(stream.Length - stream.Position >= vertices * 48L + indices * 4L, "mesh data");

        var part = new TreeGenPart
        {
            Material = name,
            Positions = ReadArray<Vector3>(stream, vertices),
            Normals = ReadArray<Vector3>(stream, vertices),
            Colors = ReadArray<Vector3>(stream, vertices),
            TexCoords = ReadArray<Vector2>(stream, vertices),
            Wind = ReadArray<byte>(stream, vertices * 4),
            Indices = ReadArray<int>(stream, indices),
        };
        foreach (var index in part.Indices) Check((uint)index < (uint)vertices, "index out of range");
        return part;
    }

    private static T[] ReadArray<T>(Stream stream, int count) where T : unmanaged
    {
        var result = new T[count];
        Fill(stream, MemoryMarshal.AsBytes(result.AsSpan()));
        return result;
    }

    private static void Fill(Stream stream, Span<byte> target)
    {
        while (target.Length > 0)
        {
            int read = stream.Read(target);
            if (read <= 0) throw new InvalidDataException("The TreeGen file is truncated.");
            target = target.Slice(read);
        }
    }

    private static float Number(JsonElement element, string name, float fallback)
        => element.TryGetProperty(name, out var value) ? value.GetSingle() : fallback;

    private static Vector3 Point(JsonElement element)
    {
        Check(element.GetArrayLength() == 3, "point");
        return new Vector3(element[0].GetSingle(), element[1].GetSingle(), element[2].GetSingle());
    }

    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidDataException($"Invalid TreeGen file: {what}.");
    }
}

using MeshTopologyToolkit.Dds;
using System.Numerics;
using System.Text;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>How an image is used by a material. The BFG Edition stores one converted file per usage ("name#__0100.bimage").</summary>
internal enum ImageUsage
{
    Specular = 0,
    Diffuse = 1,
    Default = 2,
    Bump = 3,
    Light = 5,
}

/// <summary>
/// Finds and decodes the images of materials. The BFG Edition keeps converted images in "generated/images/&lt;name&gt;#__UUCC.bimage";
/// the original Doom 3 keeps TGA files (and DDS copies in "dds/"). An image can be an expression such as
/// "addnormals(textures/a_local.tga, heightmap(textures/a_h.tga, 4))": the BFG files hold the result, the original files are combined here.
/// </summary>
internal sealed class Doom3ImageLoader
{
    private static readonly StbImageFormat Stb = new StbImageFormat();
    private static readonly string[] Extensions = { ".tga", ".png", ".jpg", ".jpeg", ".dds" };

    private readonly SearchPathFileSystem _search;
    private readonly Dictionary<string, Doom3Image?> _cache = new Dictionary<string, Doom3Image?>(StringComparer.OrdinalIgnoreCase);

    public Doom3ImageLoader(SearchPathFileSystem search)
    {
        _search = search;
    }

    /// <summary>The name of the generated BFG file (without usage suffix and extension) for an image expression.</summary>
    public static string GeneratedName(string expression)
    {
        var sb = new StringBuilder();
        foreach (var c in expression.ToLowerInvariant())
        {
            if (c == '(' || c == ',') sb.Append('/');
            else if (c == ')' || c == ' ' || c == '\t') { }
            else sb.Append(c);
        }
        var name = sb.ToString().Replace('\\', '/');
        foreach (var ext in new[] { ".tga", ".dds", ".png", ".jpg" })
            name = name.Replace(ext, string.Empty);
        return name;
    }

    public bool TryLoad(string expression, ImageUsage usage, out Doom3Image image)
    {
        var key = usage + "|" + expression;
        if (_cache.TryGetValue(key, out var cached))
        {
            image = cached!;
            return cached != null;
        }
        var ok = TryLoadUncached(expression, usage, out image);
        _cache[key] = ok ? image : null;
        return ok;
    }

    private bool TryLoadUncached(string expression, ImageUsage usage, out Doom3Image image)
    {
        image = null!;
        expression = expression.Trim();
        if (expression.Length == 0 || expression[0] == '_') return false;

        // The BFG Edition: the image as it was converted for the usage.
        var name = GeneratedName(expression);
        var usages = new List<ImageUsage> { usage };
        foreach (var u in new[] { ImageUsage.Diffuse, ImageUsage.Default, ImageUsage.Specular, ImageUsage.Bump, ImageUsage.Light })
        {
            if (!usages.Contains(u)) usages.Add(u);
        }
        foreach (var u in usages)
        {
            // Bump maps that were converted for another usage are no normal maps: only try the matching usage for them.
            if (usage == ImageUsage.Bump && u != ImageUsage.Bump) continue;
            var entry = _search.Find($"generated/images/{name}#__{(int)u:00}00.bimage");
            var bytes = entry == null ? null : ReadAll(entry);
            if (bytes != null && BImageDecoder.TryDecode(bytes, out image)) return true;
        }

        // The original game: the source images.
        try
        {
            var lexer = new IdLexer(expression);
            var evaluated = Evaluate(lexer);
            if (evaluated != null)
            {
                image = evaluated;
                return true;
            }
        }
        catch (InvalidDataException)
        {
        }
        return false;
    }

    private Doom3Image? Evaluate(IdLexer lexer)
    {
        var token = lexer.Next();
        if (token == null) return null;
        if (lexer.Peek() != "(") return LoadFile(token);

        lexer.Expect("(");
        var function = token.ToLowerInvariant();
        var args = new List<Doom3Image?>();
        var numbers = new List<float>();
        while (true)
        {
            var next = lexer.Peek();
            if (next == null) throw new InvalidDataException("Unterminated image expression.");
            if (next == ")") { lexer.Next(); break; }
            if (next == ",") { lexer.Next(); continue; }
            if (float.TryParse(next, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number))
            {
                lexer.Next();
                numbers.Add(number);
                continue;
            }
            args.Add(Evaluate(lexer));
        }
        if (args.Count == 0 || args[0] == null) return null;

        switch (function)
        {
            case "heightmap":
                return HeightmapToNormals(args[0]!, numbers.Count > 0 ? numbers[0] : 1f);
            case "addnormals":
                return args.Count > 1 && args[1] != null ? AddNormals(args[0]!, args[1]!) : args[0];
            default:
                // add, scale, invertalpha, makealpha, ...: the first image is the closest approximation.
                return args[0];
        }
    }

    private Doom3Image? LoadFile(string path)
    {
        path = path.Replace('\\', '/').TrimStart('/');
        if (path.Length == 0 || path[0] == '_') return null;
        var candidates = new List<string>();
        var ext = Path.GetExtension(path);
        var stem = ext.Length > 0 && Array.Exists(Extensions, e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase)) ? path.Substring(0, path.Length - ext.Length) : path;
        foreach (var e in Extensions)
        {
            candidates.Add(stem + e);
            if (e == ".dds") candidates.Add("dds/" + stem + e);
        }
        foreach (var candidate in candidates)
        {
            var entry = _search.Find(candidate);
            if (entry == null) continue;
            var bytes = ReadAll(entry);
            if (bytes == null) continue;
            if (candidate.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            {
                if (DdsImageFormat.TryRead(bytes, out var dds) && dds.Count > 0)
                    return new Doom3Image(dds[0].Width, dds[0].Height, dds[0].GetPixels().ToArray());
                continue;
            }
            if (Stb.TryRead(new InMemoryFileSystemEntry(Path.GetFileName(candidate), bytes), out var container) && container.Count > 0)
            {
                var mip = container[0];
                return new Doom3Image(mip.Width, mip.Height, mip.GetPixels().ToArray());
            }
        }
        return null;
    }

    private static byte[]? ReadAll(IFileSystemEntry entry)
    {
        using var stream = entry.OpenRead();
        if (stream == null) return null;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Converts a height map to a tangent space normal map; the scale says how steep the slopes are.</summary>
    private static Doom3Image HeightmapToNormals(Doom3Image heights, float scale)
    {
        int w = heights.Width, h = heights.Height;
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; ++y)
        {
            for (int x = 0; x < w; ++x)
            {
                float H(int xx, int yy) => heights.Pixels[((yy % h + h) % h) * w + ((xx % w + w) % w)].R / 255f;
                var dx = (H(x + 1, y) - H(x - 1, y)) * 0.5f * scale;
                var dy = (H(x, y + 1) - H(x, y - 1)) * 0.5f * scale;
                pixels[y * w + x] = EncodeNormal(Vector3.Normalize(new Vector3(-dx, dy, 1f)));
            }
        }
        return new Doom3Image(w, h, pixels);
    }

    /// <summary>Combines two normal maps: the slopes add up (the smaller map is repeated over the larger one).</summary>
    private static Doom3Image AddNormals(Doom3Image a, Doom3Image b)
    {
        var w = Math.Max(a.Width, b.Width);
        var h = Math.Max(a.Height, b.Height);
        var pixels = new Color32[w * h];
        for (int y = 0; y < h; ++y)
        {
            for (int x = 0; x < w; ++x)
            {
                var pa = a.Pixels[(y * a.Height / h) * a.Width + x * a.Width / w];
                var pb = b.Pixels[(y * b.Height / h) * b.Width + x * b.Width / w];
                var na = Decode(pa);
                var nb = Decode(pb);
                var n = new Vector3(na.X + nb.X, na.Y + nb.Y, na.Z * nb.Z);
                pixels[y * w + x] = EncodeNormal(Vector3.Normalize(n));
            }
        }
        return new Doom3Image(w, h, pixels);
    }

    private static Vector3 Decode(Color32 c) => new Vector3(c.R / 127.5f - 1f, c.G / 127.5f - 1f, c.B / 127.5f - 1f);

    private static Color32 EncodeNormal(Vector3 n)
        => new Color32((byte)Math.Round((n.X * 0.5f + 0.5f) * 255f), (byte)Math.Round((n.Y * 0.5f + 0.5f) * 255f), (byte)Math.Round((n.Z * 0.5f + 0.5f) * 255f), 255);
}

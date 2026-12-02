using MeshTopologyToolkit.Archives;
using System.Text;
using System.Text.RegularExpressions;

namespace MeshTopologyToolkit.Bsp;

internal enum Q3Blend
{
    Opaque,
    /// <summary>dst * src: multiplies the framebuffer (used by lightmap filter stages).</summary>
    Filter,
    /// <summary>Source alpha blending.</summary>
    Blend,
    /// <summary>Additive.</summary>
    Add,
}

internal sealed class Q3Stage
{
    /// <summary>Image path, or "$lightmap" / "$whiteimage".</summary>
    public string Map = "";
    public Q3Blend Blend = Q3Blend.Opaque;
    public bool HasAlphaFunc;

    public bool IsSpecialImage => Map.StartsWith("$", StringComparison.Ordinal);
}

internal sealed class Q3Shader
{
    public string Name = "";
    public readonly List<Q3Stage> Stages = new List<Q3Stage>();
    public bool NoDraw, Sky, CullNone;
    public string? EditorImage;
}

/// <summary>Parses the subset of Quake III shader scripts (scripts/*.shader) needed to pick textures and basic material flags.</summary>
internal sealed class Q3ShaderLibrary
{
    private readonly Dictionary<string, Q3Shader> _shaders = new Dictionary<string, Q3Shader>(StringComparer.OrdinalIgnoreCase);

    public int Count => _shaders.Count;

    public Q3Shader? Find(string name) => _shaders.TryGetValue(Normalize(name), out var shader) ? shader : null;

    public static string Normalize(string name) => name.Replace('\\', '/').Trim();

    /// <summary>Loads every scripts/*.shader visible in the search path. The first definition of a name wins (later mounts first).</summary>
    public static Q3ShaderLibrary Load(SearchPathFileSystem search)
    {
        var library = new Q3ShaderLibrary();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in search.FindInDirectory("scripts", ".shader"))
        {
            var key = (entry as ArchiveFileSystemEntry)?.FullName ?? entry.Name;
            if (!seen.Add(key)) continue;
            using var stream = entry.OpenRead();
            if (stream == null) continue;
            using var reader = new StreamReader(stream, Encoding.GetEncoding(28591));
            library.Parse(reader.ReadToEnd());
        }
        return library;
    }

    public void Parse(string text)
    {
        text = Regex.Replace(text, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        text = text.Replace("{", "\n{\n").Replace("}", "\n}\n");

        int depth = 0;
        string? pendingName = null;
        Q3Shader? shader = null;
        Q3Stage? stage = null;

        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine;
            var comment = line.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) line = line.Substring(0, comment);
            line = line.Trim();
            if (line.Length == 0) continue;

            if (line == "{")
            {
                ++depth;
                if (depth == 1)
                    shader = new Q3Shader { Name = Normalize(pendingName ?? "") };
                else if (depth == 2 && shader != null)
                    stage = new Q3Stage();
                continue;
            }
            if (line == "}")
            {
                if (depth == 2 && shader != null && stage != null)
                {
                    shader.Stages.Add(stage);
                    stage = null;
                }
                else if (depth == 1 && shader != null)
                {
                    if (shader.Name.Length > 0 && !_shaders.ContainsKey(shader.Name))
                        _shaders[shader.Name] = shader;
                    shader = null;
                }
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (depth == 0)
            {
                pendingName = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0];
                continue;
            }

            var tokens = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var key = tokens[0].ToLowerInvariant();
            if (depth == 1 && shader != null)
            {
                switch (key)
                {
                    case "surfaceparm" when tokens.Length > 1:
                        var parm = tokens[1].ToLowerInvariant();
                        if (parm == "nodraw") shader.NoDraw = true;
                        else if (parm == "sky") shader.Sky = true;
                        break;
                    case "cull" when tokens.Length > 1:
                        var cull = tokens[1].ToLowerInvariant();
                        if (cull == "none" || cull == "disable" || cull == "twosided") shader.CullNone = true;
                        break;
                    case "qer_editorimage" when tokens.Length > 1:
                        shader.EditorImage = tokens[1].Replace('\\', '/');
                        break;
                    case "skyparms":
                        shader.Sky = true;
                        break;
                }
            }
            else if (depth == 2 && stage != null)
            {
                switch (key)
                {
                    case "map" when tokens.Length > 1:
                    case "clampmap" when tokens.Length > 1:
                        stage.Map = tokens[1].Replace('\\', '/');
                        break;
                    case "animmap" when tokens.Length > 3:
                        stage.Map = tokens[3].Replace('\\', '/'); // first frame: animMap <freq> <frame0> ...
                        break;
                    case "blendfunc":
                        stage.Blend = ParseBlend(tokens);
                        break;
                    case "alphafunc":
                        stage.HasAlphaFunc = true;
                        break;
                }
            }
        }
    }

    private static Q3Blend ParseBlend(string[] tokens)
    {
        if (tokens.Length == 2)
        {
            switch (tokens[1].ToLowerInvariant())
            {
                case "add": return Q3Blend.Add;
                case "filter": return Q3Blend.Filter;
                case "blend": return Q3Blend.Blend;
            }
            return Q3Blend.Blend;
        }
        if (tokens.Length < 3) return Q3Blend.Opaque;

        var src = tokens[1].ToLowerInvariant();
        var dst = tokens[2].ToLowerInvariant();
        if (src == "gl_one" && dst == "gl_zero") return Q3Blend.Opaque;
        if (src == "gl_one" && dst == "gl_one") return Q3Blend.Add;
        if (src == "gl_src_alpha" && dst == "gl_one") return Q3Blend.Add;
        if ((src == "gl_dst_color" && dst == "gl_zero") || (src == "gl_zero" && dst == "gl_src_color")) return Q3Blend.Filter;
        return Q3Blend.Blend;
    }
}

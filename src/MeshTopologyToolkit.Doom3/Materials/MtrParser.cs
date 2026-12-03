using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>The parts of a Doom 3 material declaration (.mtr) that matter for importing a surface.</summary>
public sealed class Doom3MaterialDecl
{
    public Doom3MaterialDecl(string name)
    {
        Name = name;
    }

    public string Name { get; }

    /// <summary>Image expressions of the lit stages ("diffusemap", "bumpmap", "specularmap"), empty when missing.</summary>
    public string? DiffuseMap { get; set; }

    public string? BumpMap { get; set; }

    public string? SpecularMap { get; set; }

    public string? EditorImage { get; set; }

    /// <summary>The image of the first ordinary stage ("map ..."), used by materials that have no diffuse map (lights, screens, effects).</summary>
    public string? StageMap { get; set; }

    /// <summary>The blend of that stage ("add", "blend", "filter", ...), empty when the stage is opaque.</summary>
    public string? StageBlend { get; set; }

    public bool Translucent { get; set; }

    public bool AlphaTest { get; set; }

    public bool TwoSided { get; set; }

    public bool IsSky { get; set; }

    public bool NoShadows { get; set; }

    /// <summary>
    /// What a surface with this material is made of for collision. Starts as solid and is changed by keywords such as "playerclip", "nonsolid" or "water";
    /// opaque is added unless the material is translucent (an approximation of the game's rule, which looks at the stages). The compiled collision files of the
    /// BFG Edition store the exact value, so this is only used for the text ".cm" files of the original game.
    /// </summary>
    public Doom3ContentFlags Contents { get; set; } = Doom3ContentFlags.Solid;

    /// <summary>Surface type (metal, stone, ...) and properties such as "slick" and "ladder".</summary>
    public Doom3SurfaceFlags SurfaceFlags { get; set; }

    /// <summary>The surface type of the material (footsteps, impacts).</summary>
    public Doom3SurfaceType SurfaceType => (Doom3SurfaceType)(SurfaceFlags & Doom3SurfaceFlags.TypeMask);

    /// <summary>True for materials that draw something: they have a lit stage or an ordinary stage. Clip, caulk, trigger and similar materials do not.</summary>
    public bool IsDrawn => DiffuseMap != null || BumpMap != null || SpecularMap != null || StageMap != null || IsSky;
}

/// <summary>Reads Doom 3 material declaration files.</summary>
internal static class MtrParser
{
    public static void Parse(string text, IDictionary<string, Doom3MaterialDecl> into)
    {
        var lexer = new IdLexer(text);
        while (!lexer.AtEnd)
        {
            var token = lexer.NextString();
            if (token == "{" || token == "}") continue; // stray braces of a damaged file

            if (string.Equals(token, "table", StringComparison.OrdinalIgnoreCase))
            {
                lexer.Next();
                if (lexer.Peek() == "{") lexer.SkipBracedSection();
                continue;
            }
            if (string.Equals(token, "material", StringComparison.OrdinalIgnoreCase) && lexer.Peek() != "{")
                token = lexer.NextString();
            else if (string.Equals(token, "skin", StringComparison.OrdinalIgnoreCase) || string.Equals(token, "sound", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(token, "particle", StringComparison.OrdinalIgnoreCase) || string.Equals(token, "fx", StringComparison.OrdinalIgnoreCase))
            {
                lexer.Next();
                if (lexer.Peek() == "{") lexer.SkipBracedSection();
                continue;
            }

            if (lexer.Peek() != "{") continue;
            var decl = ParseBody(token, lexer);
            if (!into.ContainsKey(decl.Name)) into[decl.Name] = decl; // the first declaration wins
        }
    }

    /// <summary>Reads "{ ... }" of a material.</summary>
    private static Doom3MaterialDecl ParseBody(string name, IdLexer lexer)
    {
        var decl = new Doom3MaterialDecl(name);
        lexer.Expect("{");
        while (true)
        {
            var token = lexer.Next(out var quoted);
            if (token == null || (token == "}" && !quoted)) break;
            if (quoted) continue;

            if (token == "{")
            {
                ParseStage(lexer, decl);
                continue;
            }

            switch (token.ToLowerInvariant())
            {
                case "diffusemap":
                    decl.DiffuseMap = ReadImage(lexer);
                    break;
                case "bumpmap":
                    decl.BumpMap = ReadImage(lexer);
                    break;
                case "specularmap":
                    decl.SpecularMap = ReadImage(lexer);
                    break;
                case "qer_editorimage":
                    decl.EditorImage = ReadImage(lexer);
                    break;
                case "translucent":
                    decl.Translucent = true;
                    break;
                case "twosided":
                    decl.TwoSided = true;
                    break;
                case "noshadows":
                    decl.NoShadows = true;
                    break;
                case "skybox":
                    decl.IsSky = true;
                    break;
                default:
                    ApplyPhysics(decl, token);
                    break;
            }
        }
        if (!decl.Translucent && (decl.DiffuseMap != null || decl.BumpMap != null || decl.SpecularMap != null || (decl.StageMap != null && string.IsNullOrEmpty(decl.StageBlend))))
            decl.Contents |= Doom3ContentFlags.Opaque;
        return decl;
    }

    private static readonly string[] SurfaceTypeNames =
    {
        "", "metal", "stone", "flesh", "wood", "cardboard", "liquid", "glass", "plastic", "ricochet",
        "surftype10", "surftype11", "surftype12", "surftype13", "surftype14", "surftype15",
    };

    /// <summary>The keywords of a material that set its contents and surface flags (the "info parms" of the game).</summary>
    private static void ApplyPhysics(Doom3MaterialDecl decl, string keyword)
    {
        var k = keyword.ToLowerInvariant();
        void Set(Doom3ContentFlags flag, bool clearSolid = false)
        {
            if (clearSolid) decl.Contents &= ~Doom3ContentFlags.Solid;
            decl.Contents |= flag;
        }
        switch (k)
        {
            case "solid": Set(Doom3ContentFlags.Solid); return;
            case "water": Set(Doom3ContentFlags.Water, true); return;
            case "playerclip": Set(Doom3ContentFlags.PlayerClip); return;
            case "monsterclip": Set(Doom3ContentFlags.MonsterClip); return;
            case "moveableclip": Set(Doom3ContentFlags.MoveableClip); return;
            case "ikclip": Set(Doom3ContentFlags.IkClip); return;
            case "blood": Set(Doom3ContentFlags.Blood); return;
            case "trigger": Set(Doom3ContentFlags.Trigger); return;
            case "aassolid": Set(Doom3ContentFlags.AasSolid); return;
            case "aasobstacle": Set(Doom3ContentFlags.AasObstacle); return;
            case "flashlight_trigger": Set(Doom3ContentFlags.FlashlightTrigger); return;
            case "nonsolid": Set(Doom3ContentFlags.None, true); return;
            case "areaportal": Set(Doom3ContentFlags.AreaPortal, true); return;
            case "qer_nocarve": Set(Doom3ContentFlags.NoCsg, true); return;
            case "origin": decl.Contents = Doom3ContentFlags.Origin; return;
            case "discrete":
                decl.Contents &= ~Doom3ContentFlags.Solid;
                decl.SurfaceFlags |= Doom3SurfaceFlags.Discrete;
                return;
            case "nullnormal": decl.SurfaceFlags |= Doom3SurfaceFlags.NullNormal; return;
            case "nofragment": decl.SurfaceFlags |= Doom3SurfaceFlags.NoFragment; return;
            case "occlusion": decl.SurfaceFlags |= Doom3SurfaceFlags.Occlusion; return;
            case "slick": decl.SurfaceFlags |= Doom3SurfaceFlags.Slick; return;
            case "collision": decl.SurfaceFlags |= Doom3SurfaceFlags.Collision; return;
            case "noimpact": decl.SurfaceFlags |= Doom3SurfaceFlags.NoImpact; return;
            case "nodamage": decl.SurfaceFlags |= Doom3SurfaceFlags.NoDamage; return;
            case "ladder": decl.SurfaceFlags |= Doom3SurfaceFlags.Ladder; return;
            case "nosteps": decl.SurfaceFlags |= Doom3SurfaceFlags.NoSteps; return;
        }
        var type = Array.IndexOf(SurfaceTypeNames, k);
        if (type > 0)
            decl.SurfaceFlags = (decl.SurfaceFlags & ~Doom3SurfaceFlags.TypeMask) | (Doom3SurfaceFlags)type;
    }

    private static void ParseStage(IdLexer lexer, Doom3MaterialDecl decl)
    {
        string? map = null;
        string? blend = null;
        var alphaTest = false;
        var depth = 1;
        while (depth > 0)
        {
            var token = lexer.Next(out var quoted);
            if (token == null) break;
            if (quoted) continue;
            if (token == "{") { ++depth; continue; }
            if (token == "}") { --depth; continue; }

            switch (token.ToLowerInvariant())
            {
                case "blend":
                    blend = lexer.Next();
                    // "blend diffusemap" / "bumpmap" / "specularmap" are the lit stages written the long way.
                    break;
                case "map":
                    map = ReadImage(lexer);
                    break;
                case "alphatest":
                    alphaTest = true;
                    break;
                case "cubemap":
                case "videomap":
                case "soundmap":
                case "mirrorrendermap":
                case "remoterendermap":
                    map = null;
                    break;
            }
        }

        if (blend != null && (string.Equals(blend, "diffusemap", StringComparison.OrdinalIgnoreCase)))
        {
            decl.DiffuseMap ??= map;
            if (alphaTest) decl.AlphaTest = true;
        }
        else if (blend != null && string.Equals(blend, "bumpmap", StringComparison.OrdinalIgnoreCase))
        {
            decl.BumpMap ??= map;
        }
        else if (blend != null && string.Equals(blend, "specularmap", StringComparison.OrdinalIgnoreCase))
        {
            decl.SpecularMap ??= map;
        }
        else if (map != null && map.Length > 0 && map[0] != '_' && decl.StageMap == null)
        {
            decl.StageMap = map;
            decl.StageBlend = blend;
            if (alphaTest) decl.AlphaTest = true;
        }
        else if (alphaTest)
        {
            decl.AlphaTest = true;
        }
    }

    /// <summary>Reads an image expression: a name, or a function call such as "heightmap (name, 3)". The result has no extra spaces.</summary>
    private static string ReadImage(IdLexer lexer)
    {
        var token = lexer.Next(out _);
        if (token == null) return string.Empty;
        if (lexer.Peek() != "(") return token;

        var sb = new System.Text.StringBuilder(token);
        var depth = 0;
        while (true)
        {
            var t = lexer.Next(out _);
            if (t == null) break;
            sb.Append(t);
            if (t == "(") ++depth;
            else if (t == ")" && --depth == 0) break;
        }
        return sb.ToString();
    }
}

/// <summary>All the material declarations of a game: every "materials/*.mtr" of the search path.</summary>
internal sealed class Doom3MaterialLibrary
{
    private readonly Dictionary<string, Doom3MaterialDecl> _decls = new Dictionary<string, Doom3MaterialDecl>(StringComparer.OrdinalIgnoreCase);

    public Doom3MaterialLibrary(SearchPathFileSystem search)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in search.FindInDirectory("materials", ".mtr"))
        {
            // The search path lists the latest mount first, so the first declaration of a name is the one that overrides the others.
            if (!seen.Add(entry.Name)) continue;
            try
            {
                using var stream = entry.OpenRead();
                if (stream == null) continue;
                using var reader = new StreamReader(stream, System.Text.Encoding.GetEncoding(28591));
                MtrParser.Parse(reader.ReadToEnd(), _decls);
            }
            catch (InvalidDataException e)
            {
                System.Diagnostics.Debug.WriteLine($"Doom3: {entry.Name}: {e.Message}");
            }
        }
    }

    public int Count => _decls.Count;

    public Doom3MaterialDecl? Find(string name) => _decls.TryGetValue(name, out var decl) ? decl : null;
}

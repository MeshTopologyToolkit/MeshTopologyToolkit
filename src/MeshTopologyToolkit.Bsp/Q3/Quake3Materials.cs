using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Bsp;

/// <summary>What a Quake III shader name resolves to once its script and images are looked up.</summary>
internal sealed class Q3ResolvedMaterial
{
    public string Name = "";
    public Texture? BaseColor;
    public Texture? Glow;
    public AlphaMode AlphaMode = AlphaMode.Opaque;
    public bool DoubleSided;
    /// <summary>The shader (or its tool name) means the surface is never drawn.</summary>
    public bool Skip;
}

/// <summary>
/// Maps Quake III shader names to images and flat material settings. Scripts are reduced to a single material:
/// the first non-lightmap stage is the base colour, a following additive stage becomes the emissive glow.
/// </summary>
internal sealed class Quake3Materials
{
    private static readonly string[] ImageExtensions = { ".tga", ".jpg", ".jpeg", ".png" };

    private readonly SearchPathFileSystem _search;
    private readonly Q3ShaderLibrary _shaders;
    private readonly Dictionary<string, Q3ResolvedMaterial> _cache = new Dictionary<string, Q3ResolvedMaterial>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Color32[]?> _imagePixels = new Dictionary<string, Color32[]?>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int w, int h)> _imageSizes = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
    private readonly Func<Texture> _missing;

    public Quake3Materials(SearchPathFileSystem search, Q3ShaderLibrary shaders, Func<Texture> missing)
    {
        _search = search;
        _shaders = shaders;
        _missing = missing;
    }

    public Q3ResolvedMaterial Resolve(string shaderName)
    {
        var name = Q3ShaderLibrary.Normalize(shaderName);
        if (_cache.TryGetValue(name, out var cached))
            return cached;
        var result = ResolveUncached(name);
        _cache[name] = result;
        return result;
    }

    private Q3ResolvedMaterial ResolveUncached(string name)
    {
        var result = new Q3ResolvedMaterial { Name = name };
        if (name.Equals("noshader", StringComparison.OrdinalIgnoreCase))
        {
            result.Skip = true;
            return result;
        }

        var shader = _shaders.Find(name);
        if (shader != null)
        {
            if (shader.NoDraw || shader.Sky)
            {
                result.Skip = true;
                return result;
            }
            result.DoubleSided = shader.CullNone;
        }

        Q3Stage? baseStage = null, additiveBase = null;
        var baseIndex = -1;
        if (shader != null)
        {
            for (int i = 0; i < shader.Stages.Count; ++i)
            {
                var stage = shader.Stages[i];
                if (stage.IsSpecialImage || stage.Map.Length == 0) continue;
                if (stage.Blend == Q3Blend.Add)
                {
                    additiveBase ??= stage;
                    continue;
                }
                baseStage = stage;
                baseIndex = i;
                break;
            }
        }

        // Image candidates: the base stage, an additive-only shader's stage, the shader name itself, the editor image.
        string? imageName = null;
        Color32[]? pixels = null;
        int w = 0, h = 0;
        var additiveOnly = false;
        foreach (var candidate in new[] { baseStage?.Map, additiveBase != null && baseStage == null ? additiveBase.Map : null, name, shader?.EditorImage })
        {
            if (string.IsNullOrEmpty(candidate)) continue;
            if (TryLoadImage(candidate!, out pixels, out w, out h))
            {
                imageName = candidate;
                additiveOnly = baseStage == null && additiveBase != null && candidate == additiveBase.Map;
                break;
            }
        }

        if (pixels == null)
        {
            // Tool shaders without any image (caulk, clip, ...) are not meant to be seen.
            if (name.StartsWith("textures/common/", StringComparison.OrdinalIgnoreCase))
            {
                result.Skip = true;
                return result;
            }
            result.BaseColor = _missing();
            return result;
        }

        if (additiveOnly)
        {
            // Additive effects (flames, beams): approximate with source alpha blending using the brightest channel as alpha.
            var baked = new Color32[pixels.Length];
            for (int i = 0; i < pixels.Length; ++i)
            {
                var p = pixels[i];
                baked[i] = new Color32(p.R, p.G, p.B, Math.Max(p.R, Math.Max(p.G, p.B)));
            }
            pixels = baked;
            result.AlphaMode = AlphaMode.Blend;
            result.DoubleSided = true;
        }
        else if (baseStage != null && baseStage.HasAlphaFunc)
        {
            result.AlphaMode = AlphaMode.Mask;
            result.DoubleSided = true;
        }
        else if (baseStage != null && baseStage.Blend == Q3Blend.Blend)
        {
            result.AlphaMode = AlphaMode.Blend;
        }

        result.BaseColor = MakeTexture(imageName!, w, h, pixels, additiveOnly ? "_add" : "");

        // Glow: the first additive layer after the base stage.
        if (shader != null && baseIndex >= 0)
        {
            for (int i = baseIndex + 1; i < shader.Stages.Count; ++i)
            {
                var stage = shader.Stages[i];
                if (stage.Blend != Q3Blend.Add || stage.IsSpecialImage || stage.Map.Length == 0) continue;
                if (TryLoadImage(stage.Map, out var glow, out var gw, out var gh))
                    result.Glow = MakeTexture(stage.Map, gw, gh, glow!, "_glow");
                break;
            }
        }
        return result;
    }

    private static Texture MakeTexture(string imageName, int w, int h, Color32[] pixels, string suffix)
    {
        var safe = string.Concat(System.IO.Path.ChangeExtension(imageName, null).Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        return new Texture(safe + suffix + ".png", MiptexDecoder.EncodePng(w, h, pixels))
        {
            Filter = TextureFilter.Linear,
        };
    }

    /// <summary>Quake III looks for the exact name first, then swaps the extension (tga, jpg).</summary>
    private bool TryLoadImage(string name, out Color32[]? pixels, out int width, out int height)
    {
        name = name.Replace('\\', '/').TrimStart('/');
        pixels = null;
        width = height = 0;
        if (_imagePixels.TryGetValue(name, out var cached))
        {
            pixels = cached;
            if (cached != null) (width, height) = _imageSizes[name];
            return cached != null;
        }

        var stem = System.IO.Path.HasExtension(name) ? name.Substring(0, name.Length - System.IO.Path.GetExtension(name).Length) : name;
        var candidates = new List<string>();
        if (System.IO.Path.HasExtension(name)) candidates.Add(name);
        foreach (var extension in ImageExtensions)
            candidates.Add(stem + extension);

        foreach (var candidate in candidates)
        {
            var entry = _search.Find(candidate);
            if (entry == null) continue;
            try
            {
                if (new StbImageFormat().TryRead(entry, out var image) && image.Count > 0)
                {
                    var mip = image[0];
                    pixels = mip.GetPixels().ToArray();
                    width = mip.Width;
                    height = mip.Height;
                    _imageSizes[name] = (width, height);
                    break;
                }
            }
            catch (Exception)
            {
                // Unreadable image: try the next extension.
            }
        }
        _imagePixels[name] = pixels;
        return pixels != null;
    }
}

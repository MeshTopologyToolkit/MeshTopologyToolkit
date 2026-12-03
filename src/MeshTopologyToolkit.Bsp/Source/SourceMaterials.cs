using MeshTopologyToolkit.Archives;
using System.Numerics;

namespace MeshTopologyToolkit.Bsp;

/// <summary>What a Source material name (a VMT file) resolves to once its script and texture are looked up.</summary>
internal sealed class SourceResolvedMaterial
{
    public string Name = "";
    public Texture? BaseColor;
    public Vector4 BaseColorFactor = Vector4.One;
    public AlphaMode AlphaMode = AlphaMode.Opaque;
    public bool DoubleSided;
    /// <summary>The material is not lit by the lightmap or by vertex lighting (sky, unlit shaders).</summary>
    public bool Unlit;
    /// <summary>A tool material (clip, skip, hint, nodraw, ...) that is never drawn.</summary>
    public bool Skip;
    public bool Sky;
    public bool Liquid;
    public bool Trigger;
}

/// <summary>Maps Source material names to a flat material: the VMT's base texture plus its transparency flags.</summary>
internal sealed class SourceMaterials
{
    private const int MaxIncludeDepth = 8;

    private readonly SearchPathFileSystem _search;
    private readonly Func<Texture> _missing;
    private readonly Dictionary<string, SourceResolvedMaterial> _cache = new Dictionary<string, SourceResolvedMaterial>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (Color32[] pixels, int w, int h, bool hasAlpha)?> _images = new Dictionary<string, (Color32[], int, int, bool)?>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture> _textures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);

    public SourceMaterials(SearchPathFileSystem search, Func<Texture> missing)
    {
        _search = search;
        _missing = missing;
    }

    /// <summary>Number of materials whose texture could not be found.</summary>
    public int MissingCount { get; private set; }

    public SourceResolvedMaterial Resolve(string materialName)
    {
        var name = Normalize(materialName);
        if (_cache.TryGetValue(name, out var cached))
            return cached;
        var result = ResolveUncached(name);
        _cache[name] = result;
        return result;
    }

    /// <summary>True when a VMT or a bare VTF with the name exists.</summary>
    public bool Exists(string materialName)
    {
        var name = Normalize(materialName);
        return _search.Find("materials/" + name + ".vmt") != null || _search.Find("materials/" + name + ".vtf") != null;
    }

    private static string Normalize(string name)
    {
        name = name.Replace('\\', '/').Trim().TrimStart('/');
        if (name.StartsWith("materials/", StringComparison.OrdinalIgnoreCase)) name = name.Substring("materials/".Length);
        if (name.EndsWith(".vmt", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
        return name.ToLowerInvariant();
    }

    private SourceResolvedMaterial ResolveUncached(string name)
    {
        var result = new SourceResolvedMaterial { Name = name };

        if (name.StartsWith("tools/", StringComparison.Ordinal))
        {
            if (name == "tools/toolsskybox" || name == "tools/toolsskybox2d") result.Sky = true;
            else if (name == "tools/toolstrigger") result.Trigger = true;
            result.Skip = true;
            return result;
        }

        var parameters = LoadParameters(name, out var shader);
        if (parameters == null)
        {
            // No VMT: Source can still show a bare texture of the same name.
            if (TryLoadImage(name, out var bare))
            {
                result.BaseColor = MakeTexture(name, bare, keepAlpha: false);
                return result;
            }
            ++MissingCount;
            result.BaseColor = _missing();
            return result;
        }

        var shaderName = shader ?? "";
        if (shaderName.Equals("Sky", StringComparison.OrdinalIgnoreCase) || name.StartsWith("skybox/", StringComparison.Ordinal))
            result.Sky = true;
        result.Unlit = result.Sky || shaderName.Equals("UnlitGeneric", StringComparison.OrdinalIgnoreCase);

        if (shaderName.Equals("Water", StringComparison.OrdinalIgnoreCase) || shaderName.Equals("Refract", StringComparison.OrdinalIgnoreCase) && name.Contains("water") ||
            name.StartsWith("nature/water", StringComparison.Ordinal) || name.StartsWith("water/", StringComparison.Ordinal))
        {
            // Water shaders have no base texture, only normal maps and fog: use a flat translucent blue.
            result.Liquid = true;
            result.BaseColorFactor = new Vector4(0.25f, 0.45f, 0.55f, 0.6f);
            result.AlphaMode = AlphaMode.Blend;
            result.DoubleSided = true;
            result.Unlit = true;
            return result;
        }

        var translucent = Flag(parameters, "$translucent");
        var alphaTest = Flag(parameters, "$alphatest");
        var additive = Flag(parameters, "$additive");
        result.DoubleSided = Flag(parameters, "$nocull");

        if (parameters.TryGetValue("$basetexture", out var baseTexture) && baseTexture.Length > 0 && TryLoadImage(baseTexture, out var image))
        {
            if (additive)
            {
                // Additive effects: approximate with alpha blending, using the brightest channel as alpha.
                var baked = new Color32[image.pixels.Length];
                for (int i = 0; i < baked.Length; ++i)
                {
                    var p = image.pixels[i];
                    baked[i] = new Color32(p.R, p.G, p.B, Math.Max(p.R, Math.Max(p.G, p.B)));
                }
                image = (baked, image.w, image.h, true);
                result.AlphaMode = AlphaMode.Blend;
                result.DoubleSided = true;
                result.Unlit = true;
            }
            else if (translucent)
            {
                result.AlphaMode = AlphaMode.Blend;
                result.DoubleSided = true;
            }
            else if (alphaTest)
            {
                result.AlphaMode = AlphaMode.Mask;
                result.DoubleSided = true;
            }
            result.BaseColor = MakeTexture(baseTexture, image, keepAlpha: translucent || alphaTest || additive);
        }
        else
        {
            ++MissingCount;
            result.BaseColor = _missing();
        }
        return result;
    }

    private static bool Flag(Dictionary<string, string> parameters, string key)
        => parameters.TryGetValue(key, out var value) && value.Trim().Length > 0 && value.Trim() != "0";

    /// <summary>Loads the parameters of a VMT (keys lowercase), following "patch" includes and applying their replace/insert sections.</summary>
    private Dictionary<string, string>? LoadParameters(string name, out string? shader, int depth = 0)
    {
        shader = null;
        if (depth > MaxIncludeDepth) return null;
        var entry = _search.Find("materials/" + name + ".vmt");
        if (entry == null) return null;

        KeyValues root;
        try
        {
            using var stream = entry.OpenRead();
            if (stream == null) return null;
            root = KeyValues.Parse(stream);
        }
        catch (Exception)
        {
            return null;
        }
        if (root.Children.Count == 0) return null;

        var shaderNode = root.Children[0];
        shader = shaderNode.Key;
        if (shaderNode.Key.Equals("patch", StringComparison.OrdinalIgnoreCase))
        {
            var include = shaderNode.GetString("include");
            if (string.IsNullOrEmpty(include)) return null;
            var inner = LoadParameters(Normalize(include!), out shader, depth + 1);
            if (inner == null) return null;
            foreach (var section in new[] { "insert", "replace" })
            {
                var node = shaderNode.Find(section);
                if (node == null) continue;
                foreach (var child in node.Children)
                    if (!child.IsSection) inner[child.Key.ToLowerInvariant()] = child.Value!;
            }
            return inner;
        }

        var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in shaderNode.Children)
            if (!child.IsSection) parameters[child.Key.ToLowerInvariant()] = child.Value!;
        return parameters;
    }

    private bool TryLoadImage(string textureName, out (Color32[] pixels, int w, int h, bool hasAlpha) image)
    {
        var name = Normalize(textureName);
        if (_images.TryGetValue(name, out var cached))
        {
            image = cached ?? default;
            return cached != null;
        }

        (Color32[], int, int, bool)? found = null;
        var entry = _search.Find("materials/" + name + ".vtf");
        if (entry != null)
        {
            try
            {
                using var stream = entry.OpenRead();
                if (stream != null)
                {
                    using var ms = new MemoryStream();
                    stream.CopyTo(ms);
                    if (VtfDecoder.TryDecode(ms.ToArray(), out var w, out var h, out var pixels, out var hasAlpha))
                        found = (pixels, w, h, hasAlpha);
                }
            }
            catch (Exception)
            {
                // Unreadable texture: treated as missing.
            }
        }
        _images[name] = found;
        image = found ?? default;
        return found != null;
    }

    private Texture MakeTexture(string imageName, (Color32[] pixels, int w, int h, bool hasAlpha) image, bool keepAlpha)
    {
        var key = Normalize(imageName) + (keepAlpha ? "#a" : "");
        if (_textures.TryGetValue(key, out var existing))
            return existing;

        var pixels = image.pixels;
        if (!keepAlpha && image.hasAlpha)
        {
            // The alpha channel of opaque materials carries other data (env map masks, phong masks): drop it.
            pixels = new Color32[image.pixels.Length];
            for (int i = 0; i < pixels.Length; ++i)
            {
                var p = image.pixels[i];
                pixels[i] = new Color32(p.R, p.G, p.B, 255);
            }
        }
        var safe = string.Concat(Normalize(imageName).Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        var texture = new Texture(safe + (keepAlpha ? "_a" : "") + ".png", FastPng.Encode(image.w, image.h, pixels))
        {
            Filter = TextureFilter.Linear,
        };
        _textures[key] = texture;
        return texture;
    }
}

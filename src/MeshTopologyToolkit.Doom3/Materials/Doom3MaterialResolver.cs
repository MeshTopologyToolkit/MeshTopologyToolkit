using System.Numerics;
using MeshTopologyToolkit.Archives;

namespace MeshTopologyToolkit.Doom3;

/// <summary>
/// Turns the material names of surfaces into <see cref="Material"/>s with textures: the diffuse map becomes the base color, the bump map the normal map
/// and the specular map the specular color. Materials that draw nothing (clip, caulk, triggers, ...) resolve to null. Names that are not declared
/// are looked up as images of that name (the editor of Doom 3 allows this). Every material and image is created once per resolver.
/// </summary>
internal sealed class Doom3MaterialResolver
{
    private readonly Doom3MaterialLibrary _library;
    private readonly Doom3ImageLoader _images;
    private readonly Dictionary<string, Material?> _materials = new Dictionary<string, Material?>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture?> _textures = new Dictionary<string, Texture?>(StringComparer.OrdinalIgnoreCase);
    private Texture? _missing;

    public Doom3MaterialResolver(SearchPathFileSystem search)
    {
        _library = new Doom3MaterialLibrary(search);
        _images = new Doom3ImageLoader(search);
    }

    public int DeclarationCount => _library.Count;

    /// <summary>Number of materials that were declared but whose images could not be found (they use the checker board).</summary>
    public int MissingCount { get; private set; }

    public IEnumerable<Material> Materials => _materials.Values.Where(m => m != null)!;

    public Doom3MaterialDecl? Find(string name) => _library.Find(name);

    /// <summary>The material for a surface, or null when the material is not drawn.</summary>
    public Material? Resolve(string name, bool includeInvisible)
    {
        var key = name + (includeInvisible ? "|all" : string.Empty);
        if (_materials.TryGetValue(key, out var cached)) return cached;
        var material = Create(name, includeInvisible);
        _materials[key] = material;
        return material;
    }

    private Material? Create(string name, bool includeInvisible)
    {
        var decl = _library.Find(name);
        if (decl == null)
        {
            // No declaration: the name may be an image.
            if (string.IsNullOrEmpty(name)) return includeInvisible ? CreateMaterial(name, null, null, null, null) : null;
            if (_images.TryLoad(name, ImageUsage.Diffuse, out _))
                return CreateMaterial(name, name, null, null, null);
            MissingCount++;
            return includeInvisible || LooksVisible(name) ? CreateMaterial(name, null, null, null, null) : null;
        }

        if (decl.IsSky) return null;
        if (!decl.IsDrawn)
        {
            if (!includeInvisible) return null;
            return CreateMaterial(name, decl.EditorImage, null, null, decl);
        }

        var diffuse = decl.DiffuseMap ?? decl.StageMap;
        return CreateMaterial(name, diffuse, decl.BumpMap, decl.SpecularMap, decl);
    }

    private static bool LooksVisible(string name)
        => !name.StartsWith("textures/common/", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("textures/editor/", StringComparison.OrdinalIgnoreCase);

    private Material CreateMaterial(string name, string? diffuse, string? bump, string? specular, Doom3MaterialDecl? decl)
    {
        var material = new Material(SafeName(name), Vector4.One);
        var diffuseTexture = diffuse == null ? null : GetTexture(diffuse, ImageUsage.Diffuse, keepAlpha: decl != null && (decl.AlphaTest || decl.Translucent || decl.StageBlend != null));
        if (diffuseTexture == null)
        {
            MissingCount++;
            diffuseTexture = GetMissingTexture();
        }
        material.SetTexture(MaterialParam.BaseColor, diffuseTexture);

        var normalTexture = bump == null ? null : GetTexture(bump, ImageUsage.Bump, keepAlpha: false);
        if (normalTexture != null) material.SetTexture(MaterialParam.Normal, normalTexture);
        var specularTexture = specular == null ? null : GetTexture(specular, ImageUsage.Specular, keepAlpha: false);
        if (specularTexture != null) material.SetTexture(MaterialParam.SpecularColor, specularTexture);

        material.SetScalar(MaterialParam.MetallicFactor, 0.0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1.0f);
        if (decl != null)
        {
            material.DoubleSided = decl.TwoSided;
            if (decl.AlphaTest)
            {
                material.AlphaMode = AlphaMode.Mask;
                material.AlphaCutoff = 0.5f;
            }
            else if (decl.Translucent)
            {
                material.AlphaMode = AlphaMode.Blend;
                material.DoubleSided = true;
            }
        }
        return material;
    }

    private Texture? GetTexture(string expression, ImageUsage usage, bool keepAlpha)
    {
        var key = usage + "|" + keepAlpha + "|" + expression;
        if (_textures.TryGetValue(key, out var cached)) return cached;
        Texture? texture = null;
        if (_images.TryLoad(expression, usage, out var image))
        {
            var pixels = image.Pixels;
            if (!keepAlpha)
            {
                pixels = (Color32[])pixels.Clone();
                for (int i = 0; i < pixels.Length; ++i) pixels[i].A = 255;
            }
            texture = new Texture(SafeName(Doom3ImageLoader.GeneratedName(expression)) + "_" + usage.ToString().ToLowerInvariant() + ".png", FastPng.Encode(image.Width, image.Height, pixels));
        }
        _textures[key] = texture;
        return texture;
    }

    private Texture GetMissingTexture()
    {
        if (_missing != null) return _missing;
        var pixels = new Color32[64 * 64];
        for (int y = 0; y < 64; ++y)
        {
            for (int x = 0; x < 64; ++x)
                pixels[y * 64 + x] = ((x / 8 + y / 8) & 1) == 0 ? new Color32(255, 0, 255, 255) : new Color32(32, 32, 32, 255);
        }
        return _missing = new Texture("missing.png", FastPng.Encode(64, 64, pixels)) { Filter = TextureFilter.Nearest };
    }

    private static string SafeName(string name)
        => string.IsNullOrEmpty(name) ? "material" : string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
}

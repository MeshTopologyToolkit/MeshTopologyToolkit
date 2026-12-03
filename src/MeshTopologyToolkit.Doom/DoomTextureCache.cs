using System.Numerics;

namespace MeshTopologyToolkit.Doom;

/// <summary>
/// Creates the textures and materials of a read: one PNG per wall texture or flat, one material per texture (two for wall textures:
/// opaque and alpha tested, the latter for the see-through middle textures of two sided lines). Shared by all maps that are read together.
/// </summary>
internal sealed class DoomTextureCache
{
    private static readonly StbImageFormat Png = new StbImageFormat();

    private readonly DoomResources _resources;
    private readonly Dictionary<string, Texture> _wallTextures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Texture> _flatTextures = new Dictionary<string, Texture>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (int w, int h)> _sizes = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Material> _materials = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
    private Texture? _missing;

    public DoomTextureCache(DoomResources resources)
    {
        _resources = resources;
    }

    public IEnumerable<Material> Materials => _materials.Values;

    /// <summary>The material of a wall texture and its size. Unknown names give the "missing" checker board.</summary>
    public Material GetWallMaterial(string name, bool masked, out int width, out int height)
    {
        var texture = GetWallTexture(name, out width, out height);
        var key = (masked ? "masked:" : "wall:") + name;
        if (_materials.TryGetValue(key, out var existing)) return existing;

        var material = CreateMaterial(masked ? name + "_masked" : name, texture);
        if (masked)
        {
            material.AlphaMode = AlphaMode.Mask;
            material.DoubleSided = true;
        }
        _materials[key] = material;
        return material;
    }

    /// <summary>The material of a flat, and its size.</summary>
    public Material GetFlatMaterial(string name, out int width, out int height)
    {
        var key = "flat:" + name;
        if (!_flatTextures.TryGetValue(name, out var texture))
        {
            if (_resources.TryRenderFlat(name, out var w, out var h, out var pixels))
            {
                texture = CreateTexture("flat_" + name, w, h, pixels);
                _sizes[key] = (w, h);
            }
            else
            {
                texture = GetMissingTexture();
                _sizes[key] = (64, 64);
            }
            _flatTextures[name] = texture;
        }
        (width, height) = _sizes[key];
        if (_materials.TryGetValue(key, out var existing)) return existing;
        return _materials[key] = CreateMaterial("flat_" + name, texture);
    }

    private Texture GetWallTexture(string name, out int width, out int height)
    {
        var key = "wall:" + name;
        if (!_wallTextures.TryGetValue(name, out var texture))
        {
            if (_resources.TryRenderTexture(name, out var w, out var h, out var pixels))
            {
                texture = CreateTexture(name, w, h, pixels);
                _sizes[key] = (w, h);
            }
            else
            {
                texture = GetMissingTexture();
                _sizes[key] = (64, 64);
            }
            _wallTextures[name] = texture;
        }
        (width, height) = _sizes[key];
        return texture;
    }

    private static Material CreateMaterial(string name, Texture texture)
    {
        var material = new Material(name, Vector4.One);
        material.SetTexture(MaterialParam.BaseColor, texture);
        material.SetScalar(MaterialParam.MetallicFactor, 0.0f);
        material.SetScalar(MaterialParam.RoughnessFactor, 1.0f);
        return material;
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
        return _missing = CreateTexture("missing", 64, 64, pixels);
    }

    private static Texture CreateTexture(string name, int w, int h, Color32[] pixels)
    {
        var safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_'));
        return new Texture(safe + ".png", EncodePng(w, h, pixels)) { Filter = TextureFilter.Nearest };
    }

    internal static byte[] EncodePng(int width, int height, Color32[] pixels)
    {
        var files = new Dictionary<string, byte[]>();
        var entry = new InMemoryFileSystemEntry("image.png", files);
        var image = new ImageContainer(new LDRImageMipMap(width, height, 1, pixels));
        if (!Png.TryWrite(entry, image))
            throw new InvalidOperationException("Failed to encode PNG image.");
        return files["image.png"];
    }
}

using System.Numerics;

namespace MeshTopologyToolkit.Blend;

/// <summary>
/// Converts Blender materials to <see cref="Material"/>. The Principled BSDF (or a Diffuse / Emission shader) connected to the material output
/// supplies the PBR factors; image texture nodes plugged straight into Base Color, Normal (through a Normal Map node), Emission and Alpha
/// become textures. Materials without nodes use the viewport color.
/// </summary>
internal sealed class BlendMaterialReader
{
    private const int BlendMethodClip = 3;   // MA_BM_CLIP, 2.8 - 4.1
    private const int BlendMethodHashed = 4; // MA_BM_HASHED
    private const int BlendMethodBlend = 5;  // MA_BM_BLEND
    private const int BlendFlagCullBackface = 1 << 2; // MA_BL_CULL_BACKFACE

    private readonly IFileSystemEntry _entry;
    private readonly Dictionary<ulong, Material> _materials = new Dictionary<ulong, Material>();
    private readonly Dictionary<ulong, Texture?> _images = new Dictionary<ulong, Texture?>();
    private readonly FileContainer _container;

    public BlendMaterialReader(IFileSystemEntry entry, FileContainer container)
    {
        _entry = entry;
        _container = container;
    }

    public Material Read(BlendStruct material)
    {
        if (_materials.TryGetValue(material.Block.OldPointer, out var cached)) return cached;

        var result = new Material(material.IdName);
        _materials.Add(material.Block.OldPointer, result);
        _container.Materials.Add(result);

        var color = new Vector4(material.GetFloat("r"), material.GetFloat("g"), material.GetFloat("b"), Math.Clamp(material.GetFloat("a"), 0f, 1f));
        if (!material.Has("r")) color = new Vector4(0.8f, 0.8f, 0.8f, 1f);
        var metallic = material.GetFloat("metallic");
        var roughness = material.Has("roughness") ? material.GetFloat("roughness") : 0.5f;
        result.SetScalar(MaterialParam.MetallicFactor, metallic);
        result.SetScalar(MaterialParam.RoughnessFactor, roughness);
        result.DoubleSided = (material.GetInt("blend_flag") & BlendFlagCullBackface) == 0;

        var blendMethod = material.GetInt("blend_method");
        var surfaceRenderMethod = material.GetInt("surface_render_method"); // 4.2+: 0 dithered, 1 blended
        var alphaMode = AlphaMode.Opaque;
        if (blendMethod == BlendMethodClip) alphaMode = AlphaMode.Mask;
        else if (blendMethod == BlendMethodBlend || blendMethod == BlendMethodHashed || surfaceRenderMethod == 1) alphaMode = AlphaMode.Blend;
        if (alphaMode == AlphaMode.Mask) result.AlphaCutoff = material.GetFloat("alpha_threshold");

        var tree = material.Deref("nodetree");
        if (tree.HasValue)
            ApplyNodeTree(tree.Value, result, ref color, ref alphaMode);

        result.SetVector4(MaterialParam.BaseColor, color);
        result.AlphaMode = alphaMode;
        return result;
    }

    private void ApplyNodeTree(BlendStruct tree, Material result, ref Vector4 color, ref AlphaMode alphaMode)
    {
        var nodes = tree.List("nodes").ToList();
        var links = tree.List("links").ToList();
        if (nodes.Count == 0) return;

        var shader = FindSurfaceShader(nodes, links);
        if (shader == null) return;

        switch (shader.Value.GetString("idname"))
        {
            case "ShaderNodeBsdfPrincipled":
                ApplyPrincipled(shader.Value, links, result, ref color, ref alphaMode);
                break;
            case "ShaderNodeBsdfDiffuse":
            case "ShaderNodeBsdfToon":
            case "ShaderNodeBsdfSheen":
                ApplyColorInput(shader.Value, links, result, ref color, "Color");
                result.SetScalar(MaterialParam.MetallicFactor, 0f);
                result.SetScalar(MaterialParam.RoughnessFactor, 1f);
                break;
            case "ShaderNodeEmission":
                {
                    var c = InputValue(shader.Value, "Color");
                    if (c.Length >= 3) result.SetVector4(MaterialParam.Emissive, new Vector4(c[0], c[1], c[2], 1f));
                    var emissionTexture = TextureFrom(shader.Value, links, "Color");
                    if (emissionTexture != null) result.SetTexture(MaterialParam.Emissive, emissionTexture);
                    break;
                }
        }
    }

    private void ApplyPrincipled(BlendStruct shader, List<BlendStruct> links, Material result, ref Vector4 color, ref AlphaMode alphaMode)
    {
        ApplyColorInput(shader, links, result, ref color, "Base Color");

        var metallic = InputValue(shader, "Metallic");
        if (metallic.Length > 0) result.SetScalar(MaterialParam.MetallicFactor, metallic[0]);
        var roughness = InputValue(shader, "Roughness");
        if (roughness.Length > 0) result.SetScalar(MaterialParam.RoughnessFactor, roughness[0]);

        var metallicRoughness = TextureFrom(shader, links, "Roughness");
        if (metallicRoughness != null && TextureFrom(shader, links, "Metallic") is { } metalTexture && ReferenceEquals(metalTexture.FileSystemEntry, metallicRoughness.FileSystemEntry))
            result.SetTexture(MaterialParam.MetallicRoughness, metallicRoughness);

        // Alpha
        var alpha = InputValue(shader, "Alpha");
        if (alpha.Length > 0)
        {
            color.W = Math.Clamp(alpha[0], 0f, 1f);
            if (color.W < 1f && alphaMode == AlphaMode.Opaque) alphaMode = AlphaMode.Blend;
        }
        if (FindLink(links, shader, "Alpha") != null && alphaMode == AlphaMode.Opaque && TextureFrom(shader, links, "Alpha") != null)
            alphaMode = AlphaMode.Blend;

        // Emission (4.0 renamed the color input from "Emission" to "Emission Color")
        var emission = InputValue(shader, "Emission Color");
        if (emission.Length == 0) emission = InputValue(shader, "Emission");
        var emissionStrength = InputValue(shader, "Emission Strength");
        var strength = emissionStrength.Length > 0 ? emissionStrength[0] : 1f;
        var emissionTexture = TextureFrom(shader, links, "Emission Color") ?? TextureFrom(shader, links, "Emission");
        if (emissionTexture != null)
        {
            result.SetTexture(MaterialParam.Emissive, emissionTexture);
            result.SetVector4(MaterialParam.Emissive, Vector4.One);
            if (strength != 1f) result.SetScalar(MaterialParam.EmissiveStrength, strength);
        }
        else if (emission.Length >= 3 && strength > 0f && (emission[0] > 0f || emission[1] > 0f || emission[2] > 0f))
        {
            result.SetVector4(MaterialParam.Emissive, new Vector4(emission[0], emission[1], emission[2], 1f));
            if (strength != 1f) result.SetScalar(MaterialParam.EmissiveStrength, strength);
        }

        // Normal map: Normal <- Normal Map node <- Color <- Image Texture
        var normalLink = FindLink(links, shader, "Normal");
        if (normalLink.HasValue)
        {
            var from = normalLink.Value.Deref("fromnode");
            if (from.HasValue && from.Value.GetString("idname") == "ShaderNodeNormalMap")
            {
                var normalTexture = TextureFrom(from.Value, links, "Color");
                if (normalTexture != null)
                {
                    result.SetTexture(MaterialParam.Normal, normalTexture);
                    var strengthInput = InputValue(from.Value, "Strength");
                    if (strengthInput.Length > 0 && strengthInput[0] != 1f) result.SetScalar(MaterialParam.NormalScale, strengthInput[0]);
                }
            }
        }
    }

    private void ApplyColorInput(BlendStruct shader, List<BlendStruct> links, Material result, ref Vector4 color, string input)
    {
        var value = InputValue(shader, input);
        if (value.Length >= 3) color = new Vector4(value[0], value[1], value[2], color.W);
        var texture = TextureFrom(shader, links, input);
        if (texture != null)
        {
            result.SetTexture(MaterialParam.BaseColor, texture);
            color = new Vector4(1f, 1f, 1f, color.W);
        }
    }

    // ----- node tree helpers -----

    private static BlendStruct? FindSurfaceShader(List<BlendStruct> nodes, List<BlendStruct> links)
    {
        BlendStruct? output = null;
        foreach (var n in nodes)
        {
            if (n.GetString("idname") != "ShaderNodeOutputMaterial") continue;
            output ??= n;
            // The active output carries NODE_DO_OUTPUT (1 << 6) in flag.
            if ((n.GetInt("flag") & (1 << 6)) != 0) { output = n; break; }
        }
        if (output.HasValue)
        {
            var link = FindLink(links, output.Value, "Surface");
            var from = link?.Deref("fromnode");
            if (from.HasValue) return from;
        }
        foreach (var n in nodes)
            if (n.GetString("idname") == "ShaderNodeBsdfPrincipled") return n;
        return null;
    }

    private static BlendStruct? FindLink(List<BlendStruct> links, BlendStruct toNode, string inputName)
    {
        foreach (var link in links)
        {
            if (link.GetPointer("tonode") != toNode.Block.OldPointer) continue;
            var socket = link.Deref("tosock");
            if (socket.HasValue && socket.Value.GetString("name") == inputName) return link;
        }
        return null;
    }

    /// <summary>
    /// The default value of an input socket: 4 floats for colors, 3 for vectors, 1 for floats. The value is a struct
    /// (bNodeSocketValueFloat starts with a subtype int), so it is read by field name rather than from the first bytes.
    /// </summary>
    private static float[] InputValue(BlendStruct node, string name)
    {
        foreach (var socket in node.List("inputs"))
        {
            if (socket.GetString("name") != name) continue;
            var value = socket.Deref("default_value");
            return value.HasValue ? value.Value.GetFloats("value") : Array.Empty<float>();
        }
        return Array.Empty<float>();
    }

    private Texture? TextureFrom(BlendStruct node, List<BlendStruct> links, string input)
    {
        var link = FindLink(links, node, input);
        var from = link?.Deref("fromnode");
        if (!from.HasValue || from.Value.GetString("idname") != "ShaderNodeTexImage") return null;
        var image = from.Value.Deref("id");
        if (!image.HasValue || image.Value.TypeName != "Image") return null;
        var texture = ReadImage(image.Value);
        if (texture == null) return null;

        var storage = from.Value.Deref("storage");
        if (storage.HasValue)
        {
            // NodeTexImage.extension: 0 repeat, 1 extend, 2 clip, 3 mirror. interpolation: 1 = closest.
            var wrap = storage.Value.GetInt("extension") switch { 1 => TextureWrap.Clamp, 2 => TextureWrap.Clamp, 3 => TextureWrap.Mirror, _ => TextureWrap.Repeat };
            texture = new Texture { FileSystemEntry = texture.FileSystemEntry, WrapU = wrap, WrapV = wrap, Filter = storage.Value.GetInt("interpolation") == 1 ? TextureFilter.Nearest : TextureFilter.Linear };
        }
        return texture;
    }

    private Texture? ReadImage(BlendStruct image)
    {
        if (_images.TryGetValue(image.Block.OldPointer, out var cached)) return cached;
        Texture? texture = null;
        var name = image.IdName;

        // Packed images carry their file contents (PNG, JPEG, ...). 2.9+ may hold several (UDIM tiles): use the first.
        var packed = image.Deref("packedfile");
        if (!packed.HasValue)
        {
            var first = image.List("packedfiles").FirstOrDefault();
            if (first.Type != null) packed = first.Deref("packedfile");
        }
        if (packed.HasValue)
        {
            var size = packed.Value.GetInt("size");
            var block = packed.Value.DerefBlock("data");
            if (block != null && size > 0 && size <= block.Length)
            {
                var bytes = new byte[size];
                Buffer.BlockCopy(image.File.Data, block.DataOffset, bytes, 0, size);
                texture = new Texture(name.Length > 0 ? name : "texture", bytes);
            }
        }

        if (texture == null)
        {
            var path = image.GetString("filepath", "name");
            if (path.Length > 0)
                texture = ResolveExternal(path);
        }

        _images.Add(image.Block.OldPointer, texture);
        return texture;
    }

    private Texture? ResolveExternal(string path)
    {
        var relative = path.StartsWith("//") ? path.Substring(2) : path;
        foreach (var candidate in new[] { relative, GetLeafName(relative) })
        {
            if (string.IsNullOrEmpty(candidate)) continue;
            try
            {
                var neighbour = _entry.GetNeigbourEntry(candidate.Replace('\\', '/'));
                if (neighbour != null && neighbour.Exists) return new Texture(neighbour);
            }
            catch (Exception)
            {
                // Invalid file names are skipped.
            }
        }
        return null;
    }

    private static string GetLeafName(string path)
    {
        var i = Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\'));
        return i >= 0 ? path.Substring(i + 1) : path;
    }
}

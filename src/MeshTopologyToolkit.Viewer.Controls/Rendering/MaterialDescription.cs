using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>Shader variant switches; <see cref="ShaderFeatureSet.ToDefines"/> turns them into <c>#define</c>s.</summary>
[Flags]
public enum ShaderFeature
{
    None = 0,
    VertexColor = 1 << 0,
    BaseColorTexture = 1 << 1,
    NormalMap = 1 << 2,
    VertexTangents = 1 << 3,
    EmissiveTexture = 1 << 4,
    MetallicRoughnessTexture = 1 << 5,
    AlphaMask = 1 << 6,
    Skinned = 1 << 7,
    BaseColorUv1 = 1 << 8,
    NormalUv1 = 1 << 9,
    EmissiveUv1 = 1 << 10,
    MetallicRoughnessUv1 = 1 << 11,
    Unlit = 1 << 12,
    Lightmap = 1 << 13,
}

public static class ShaderFeatureSet
{
    /// <summary>Maximum number of joints the skinning shader supports (uniform array size).</summary>
    public const int MaxBones = 128;

    /// <summary>Deterministic GLSL define block for a feature set (also used as the variant cache key).</summary>
    public static string ToDefines(ShaderFeature features)
    {
        var sb = new StringBuilder();
        void Add(ShaderFeature f, string define)
        {
            if ((features & f) != 0)
                sb.Append("#define ").Append(define).Append('\n');
        }
        Add(ShaderFeature.VertexColor, "HAS_COLOR");
        Add(ShaderFeature.BaseColorTexture, "HAS_BASE_TEX");
        Add(ShaderFeature.NormalMap, "HAS_NORMAL_MAP");
        Add(ShaderFeature.VertexTangents, "HAS_TANGENTS");
        Add(ShaderFeature.EmissiveTexture, "HAS_EMISSIVE_TEX");
        Add(ShaderFeature.MetallicRoughnessTexture, "HAS_MR_TEX");
        Add(ShaderFeature.AlphaMask, "ALPHA_MASK");
        Add(ShaderFeature.Skinned, "SKINNED");
        Add(ShaderFeature.BaseColorUv1, "BASE_UV1");
        Add(ShaderFeature.NormalUv1, "NORMAL_UV1");
        Add(ShaderFeature.EmissiveUv1, "EMISSIVE_UV1");
        Add(ShaderFeature.MetallicRoughnessUv1, "MR_UV1");
        Add(ShaderFeature.Unlit, "UNLIT");
        Add(ShaderFeature.Lightmap, "HAS_LIGHTMAP");
        if ((features & ShaderFeature.Skinned) != 0)
            sb.Append("#define MAX_BONES ").Append(MaxBones).Append('\n');
        return sb.ToString();
    }
}

/// <summary>
/// GL-free, simplified view of a core <see cref="Material"/>: the handful of values and textures the viewer's
/// Blinn-Phong style shader uses.
/// </summary>
public sealed class MaterialDescription
{
    public static readonly MaterialDescription Default = new MaterialDescription();

    public Vector4 BaseColor { get; init; } = Vector4.One;
    public Texture? BaseColorTexture { get; init; }
    public int BaseColorTexCoord { get; init; }

    public Texture? NormalTexture { get; init; }
    public int NormalTexCoord { get; init; }
    public float NormalScale { get; init; } = 1f;

    public Vector3 Emissive { get; init; }
    public Texture? EmissiveTexture { get; init; }
    public int EmissiveTexCoord { get; init; }

    /// <summary>glTF metallic-roughness texture: green = roughness, blue = metalness.</summary>
    public Texture? MetallicRoughnessTexture { get; init; }
    public int MetallicRoughnessTexCoord { get; init; }
    public float Metallic { get; init; }
    public float Roughness { get; init; } = 0.5f;

    /// <summary>Baked light multiplied into the base color; always sampled with UV set 1.</summary>
    public Texture? LightmapTexture { get; init; }

    public AlphaMode AlphaMode { get; init; } = AlphaMode.Opaque;
    public float AlphaCutoff { get; init; } = 0.5f;
    public bool DoubleSided { get; init; }

    public static MaterialDescription From(Material? material)
    {
        if (material == null)
            return Default;

        Texture? Tex(string slot) => material.TextureParams.TryGetValue(slot, out var t) ? t : null;
        int Uv(string slot) => material.TexCoordParams.TryGetValue(slot, out var set) ? set : 0;
        float Scalar(string name, float fallback) => material.ScalarParams.TryGetValue(name, out var v) ? v : fallback;

        var baseColor = material.Vector4Params.TryGetValue(MaterialParam.BaseColor, out var bc) ? bc : Vector4.One;
        var emissive = Vector3.Zero;
        if (material.Vector4Params.TryGetValue(MaterialParam.Emissive, out var em))
            emissive = new Vector3(em.X, em.Y, em.Z) * Scalar(MaterialParam.EmissiveStrength, 1f);
        else if (Tex(MaterialParam.Emissive) != null)
            emissive = Vector3.One * Scalar(MaterialParam.EmissiveStrength, 1f);

        return new MaterialDescription
        {
            BaseColor = baseColor,
            BaseColorTexture = Tex(MaterialParam.BaseColor),
            BaseColorTexCoord = Uv(MaterialParam.BaseColor),
            NormalTexture = Tex(MaterialParam.Normal),
            NormalTexCoord = Uv(MaterialParam.Normal),
            NormalScale = Scalar(MaterialParam.NormalScale, 1f),
            Emissive = emissive,
            EmissiveTexture = Tex(MaterialParam.Emissive),
            EmissiveTexCoord = Uv(MaterialParam.Emissive),
            MetallicRoughnessTexture = Tex(MaterialParam.MetallicRoughness),
            MetallicRoughnessTexCoord = Uv(MaterialParam.MetallicRoughness),
            // A material without metallic data is treated as a plain dielectric rather than glTF's metal default,
            // which would look black without environment lighting.
            Metallic = Scalar(MaterialParam.MetallicFactor, 0f),
            Roughness = Scalar(MaterialParam.RoughnessFactor, 0.5f),
            LightmapTexture = Tex(MaterialParam.Lightmap),
            AlphaMode = material.AlphaMode,
            AlphaCutoff = material.AlphaCutoff,
            DoubleSided = material.DoubleSided,
        };
    }

    /// <summary>The shader variant needed to draw this material on a mesh with the given vertex attributes.</summary>
    /// <param name="textureAvailable">Decides if a texture is usable (it may have failed to load); null means all are.</param>
    public ShaderFeature GetFeatures(MeshVertexFeatures vertex, bool skinned, Func<Texture, bool>? textureAvailable = null)
    {
        bool Usable(Texture? t) => t != null && (textureAvailable == null || textureAvailable(t));
        var f = ShaderFeature.None;
        if ((vertex & MeshVertexFeatures.Colors) != 0) f |= ShaderFeature.VertexColor;
        if ((vertex & MeshVertexFeatures.Tangents) != 0) f |= ShaderFeature.VertexTangents;
        if (skinned && (vertex & MeshVertexFeatures.Skin) != 0) f |= ShaderFeature.Skinned;
        if (Usable(BaseColorTexture)) f |= ShaderFeature.BaseColorTexture | (BaseColorTexCoord == 1 ? ShaderFeature.BaseColorUv1 : 0);
        if (Usable(NormalTexture)) f |= ShaderFeature.NormalMap | (NormalTexCoord == 1 ? ShaderFeature.NormalUv1 : 0);
        if (Usable(EmissiveTexture)) f |= ShaderFeature.EmissiveTexture | (EmissiveTexCoord == 1 ? ShaderFeature.EmissiveUv1 : 0);
        if (Usable(MetallicRoughnessTexture)) f |= ShaderFeature.MetallicRoughnessTexture | (MetallicRoughnessTexCoord == 1 ? ShaderFeature.MetallicRoughnessUv1 : 0);
        if (Usable(LightmapTexture) && (vertex & MeshVertexFeatures.Uv1) != 0) f |= ShaderFeature.Lightmap;
        if (AlphaMode == AlphaMode.Mask) f |= ShaderFeature.AlphaMask;
        return f;
    }
}

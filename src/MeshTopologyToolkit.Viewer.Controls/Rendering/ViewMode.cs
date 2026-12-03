namespace MeshTopologyToolkit.Viewer.Rendering;

/// <summary>How the viewer draws meshes.</summary>
public enum ViewMode
{
    /// <summary>Lit by the light and the ambient term, with textures.</summary>
    Shaded,

    /// <summary>No dynamic lighting: texture times vertex color (and the baked lightmap, if a material has one).</summary>
    Flat,

    /// <summary>Lit, but without textures: the surface color comes from the material color and vertex colors only.</summary>
    ShadedNoTextures,

    /// <summary>No lighting and no textures: material color times vertex color.</summary>
    FlatNoTextures,

    /// <summary>The edges of the triangles, unlit and untextured.</summary>
    Wireframe,
}

/// <summary>GL-free helpers that turn a <see cref="ViewMode"/> into shader variants.</summary>
public static class ViewModes
{
    private const ShaderFeature TextureFeatures =
        ShaderFeature.BaseColorTexture | ShaderFeature.NormalMap | ShaderFeature.VertexTangents | ShaderFeature.EmissiveTexture
        | ShaderFeature.MetallicRoughnessTexture | ShaderFeature.Lightmap
        | ShaderFeature.BaseColorUv1 | ShaderFeature.NormalUv1 | ShaderFeature.EmissiveUv1 | ShaderFeature.MetallicRoughnessUv1;

    public static bool IsUnlit(this ViewMode mode) => mode is ViewMode.Flat or ViewMode.FlatNoTextures or ViewMode.Wireframe;

    public static bool IsTextured(this ViewMode mode) => mode is ViewMode.Shaded or ViewMode.Flat;

    public static string Describe(this ViewMode mode) => mode switch
    {
        ViewMode.Shaded => "Shaded",
        ViewMode.Flat => "Flat",
        ViewMode.ShadedNoTextures => "Shaded, no textures",
        ViewMode.FlatNoTextures => "Flat, no textures",
        ViewMode.Wireframe => "Wireframe",
        _ => mode.ToString(),
    };

    /// <summary>
    /// Adjusts the shader features a material needs for the mode. Vertex color is never removed: without textures it is the only
    /// surface detail left (for example the sector light of a Doom map).
    /// </summary>
    public static ShaderFeature Apply(ShaderFeature features, ViewMode mode)
    {
        if (!mode.IsTextured())
            features &= ~TextureFeatures;
        if (mode.IsUnlit())
            features |= ShaderFeature.Unlit;
        if (mode == ViewMode.Wireframe)
            features &= ~ShaderFeature.AlphaMask;
        return features;
    }
}

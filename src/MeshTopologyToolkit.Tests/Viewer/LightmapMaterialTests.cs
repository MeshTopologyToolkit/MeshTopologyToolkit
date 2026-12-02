using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Tests.Viewer;

public class LightmapMaterialTests
{
    private static Material MakeMaterial()
    {
        var material = new Material("wall");
        material.SetTexture(MaterialParam.BaseColor, new Texture("base.dds", new byte[4]));
        material.SetTexture(MaterialParam.Lightmap, new Texture("lm.dds", new byte[4]));
        material.SetTexCoord(MaterialParam.Lightmap, 1);
        return material;
    }

    [Fact]
    public void LightmapFeatureRequiresSecondUvSet()
    {
        var description = MaterialDescription.From(MakeMaterial());
        Assert.NotNull(description.LightmapTexture);

        var withUv1 = description.GetFeatures(MeshVertexFeatures.Normals | MeshVertexFeatures.Uv0 | MeshVertexFeatures.Uv1, skinned: false);
        Assert.True(withUv1.HasFlag(ShaderFeature.Lightmap));
        Assert.True(withUv1.HasFlag(ShaderFeature.BaseColorTexture));
        Assert.Contains("#define HAS_LIGHTMAP", ShaderFeatureSet.ToDefines(withUv1));

        var withoutUv1 = description.GetFeatures(MeshVertexFeatures.Normals | MeshVertexFeatures.Uv0, skinned: false);
        Assert.False(withoutUv1.HasFlag(ShaderFeature.Lightmap));
    }

    [Fact]
    public void UnavailableLightmapTextureIsIgnored()
    {
        var description = MaterialDescription.From(MakeMaterial());
        var features = description.GetFeatures(MeshVertexFeatures.Uv0 | MeshVertexFeatures.Uv1, skinned: false, texture => texture != description.LightmapTexture);

        Assert.False(features.HasFlag(ShaderFeature.Lightmap));
        Assert.True(features.HasFlag(ShaderFeature.BaseColorTexture));
    }

    [Fact]
    public void MaterialWithoutLightmapIsUnchanged()
    {
        var material = new Material("plain");
        var features = MaterialDescription.From(material).GetFeatures(MeshVertexFeatures.Uv0 | MeshVertexFeatures.Uv1, skinned: false);

        Assert.Equal(ShaderFeature.None, features);
    }
}

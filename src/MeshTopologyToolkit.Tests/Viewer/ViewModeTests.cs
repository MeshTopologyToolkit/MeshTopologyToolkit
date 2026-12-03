using System.Numerics;
using MeshTopologyToolkit.Viewer.Rendering;

namespace MeshTopologyToolkit.Tests.Viewer;

public class ViewModeTests
{
    private const ShaderFeature Everything =
        ShaderFeature.VertexColor | ShaderFeature.BaseColorTexture | ShaderFeature.NormalMap | ShaderFeature.VertexTangents
        | ShaderFeature.EmissiveTexture | ShaderFeature.MetallicRoughnessTexture | ShaderFeature.AlphaMask | ShaderFeature.Skinned
        | ShaderFeature.BaseColorUv1 | ShaderFeature.NormalUv1 | ShaderFeature.EmissiveUv1 | ShaderFeature.MetallicRoughnessUv1
        | ShaderFeature.Lightmap;

    [Fact]
    public void Shaded_KeepsEveryFeature()
    {
        Assert.Equal(Everything, ViewModes.Apply(Everything, ViewMode.Shaded));
    }

    [Fact]
    public void Flat_AddsUnlitAndKeepsTexturesAndLightmap()
    {
        var result = ViewModes.Apply(Everything, ViewMode.Flat);
        Assert.Equal(Everything | ShaderFeature.Unlit, result);
    }

    [Theory]
    [InlineData(ViewMode.ShadedNoTextures, false)]
    [InlineData(ViewMode.FlatNoTextures, true)]
    [InlineData(ViewMode.Wireframe, true)]
    public void NoTextureModes_RemoveTexturesButKeepVertexColor(ViewMode mode, bool unlit)
    {
        var result = ViewModes.Apply(Everything, mode);

        Assert.True(result.HasFlag(ShaderFeature.VertexColor));
        Assert.True(result.HasFlag(ShaderFeature.Skinned));
        Assert.Equal(unlit, result.HasFlag(ShaderFeature.Unlit));
        foreach (var texture in new[]
        {
            ShaderFeature.BaseColorTexture, ShaderFeature.NormalMap, ShaderFeature.VertexTangents, ShaderFeature.EmissiveTexture,
            ShaderFeature.MetallicRoughnessTexture, ShaderFeature.Lightmap, ShaderFeature.BaseColorUv1, ShaderFeature.NormalUv1,
            ShaderFeature.EmissiveUv1, ShaderFeature.MetallicRoughnessUv1,
        })
        {
            Assert.False(result.HasFlag(texture), $"{texture} should be removed in {mode}");
        }
    }

    [Theory]
    [InlineData(ViewMode.Shaded, true)]
    [InlineData(ViewMode.Flat, true)]
    [InlineData(ViewMode.ShadedNoTextures, true)]
    [InlineData(ViewMode.FlatNoTextures, true)]
    [InlineData(ViewMode.Wireframe, false)]
    public void AlphaMask_IsOnlyRemovedForWireframe(ViewMode mode, bool kept)
    {
        Assert.Equal(kept, ViewModes.Apply(ShaderFeature.AlphaMask, mode).HasFlag(ShaderFeature.AlphaMask));
    }

    [Theory]
    [InlineData(ViewMode.Shaded, "UNLIT", false)]
    [InlineData(ViewMode.Flat, "UNLIT", true)]
    [InlineData(ViewMode.ShadedNoTextures, "HAS_BASE_TEX", false)]
    [InlineData(ViewMode.FlatNoTextures, "HAS_BASE_TEX", false)]
    [InlineData(ViewMode.Flat, "HAS_BASE_TEX", true)]
    [InlineData(ViewMode.Wireframe, "UNLIT", true)]
    [InlineData(ViewMode.Wireframe, "HAS_COLOR", true)]
    public void ModesChangeTheShaderDefines(ViewMode mode, string define, bool expected)
    {
        var features = ViewModes.Apply(ShaderFeature.VertexColor | ShaderFeature.BaseColorTexture, mode);
        var source = ShaderSource.Compose(ShaderStage.Fragment, ShaderSource.LoadEmbedded("mesh.frag.glsl"), ShaderFeatureSet.ToDefines(features), GlslDialect.Desktop120);
        Assert.Equal(expected, source.Contains("#define " + define + "\n"));
    }

    [Fact]
    public void VertexColor_IsAppliedAfterTheBaseColorIsLinearized()
    {
        var body = ShaderSource.LoadEmbedded("mesh.frag.glsl");
        int main = body.IndexOf("void main()", StringComparison.Ordinal);
        int linearized = body.IndexOf("base.rgb = toLinear(base.rgb);", main, StringComparison.Ordinal);
        int multiplied = body.IndexOf("base *= vColor;", main, StringComparison.Ordinal);

        Assert.True(linearized > 0 && multiplied > linearized, "vertex color has to be a linear multiplier in the untextured path too");
    }

    private static MeshVertexData BuildData(params (MeshTopology type, int[] indices)[] draws)
    {
        var mesh = new UnifiedIndexedMesh();
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3>
        {
            new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(1, 1, 0), new Vector3(0, 1, 0), new Vector3(2, 0, 0),
        });
        int material = 0;
        foreach (var (type, indices) in draws)
        {
            mesh.DrawCalls.Add(new MeshDrawCall(material++, type, mesh.Indices.Count, indices.Length));
            mesh.AddIndices(indices);
        }
        return MeshVertexData.Build(mesh);
    }

    private static HashSet<(int, int)> Edges(WireframeData wire, int draw)
    {
        var range = wire.Ranges[draw];
        var edges = new HashSet<(int, int)>();
        for (int i = range.StartIndex; i < range.StartIndex + range.IndexCount; i += 2)
        {
            int a = wire.Indices[i], b = wire.Indices[i + 1];
            edges.Add(a < b ? (a, b) : (b, a));
        }
        return edges;
    }

    [Fact]
    public void Wireframe_OfAQuadHasFiveUniqueEdges()
    {
        var wire = BuildData((MeshTopology.TriangleList, new[] { 0, 1, 2, 0, 2, 3 })).BuildWireframe();

        Assert.Equal(MeshTopology.LineList, wire.Ranges[0].Topology);
        Assert.Equal(10, wire.Ranges[0].IndexCount); // 5 edges, the diagonal only once
        Assert.Equal(new HashSet<(int, int)> { (0, 1), (1, 2), (2, 3), (0, 3), (0, 2) }, Edges(wire, 0));
    }

    [Theory]
    [InlineData(MeshTopology.TriangleStrip)]
    [InlineData(MeshTopology.TriangleFan)]
    public void Wireframe_HandlesStripsAndFans(MeshTopology type)
    {
        var indices = type == MeshTopology.TriangleStrip ? new[] { 0, 1, 3, 2 } : new[] { 0, 1, 2, 3 };
        var wire = BuildData((type, indices)).BuildWireframe();

        Assert.Equal(5, Edges(wire, 0).Count);
        Assert.Equal(10, wire.Ranges[0].IndexCount);
    }

    [Fact]
    public void Wireframe_SkipsNonTriangleDrawsAndKeepsRangesAligned()
    {
        var data = BuildData(
            (MeshTopology.LineList, new[] { 0, 1 }),
            (MeshTopology.TriangleList, new[] { 0, 1, 2 }),
            (MeshTopology.TriangleList, new[] { 1, 4, 2 }));
        var wire = data.BuildWireframe();

        Assert.Equal(data.Draws.Count, wire.Ranges.Length);
        Assert.Equal(0, wire.Ranges[0].IndexCount);
        Assert.Equal(3, Edges(wire, 1).Count);
        Assert.Equal(3, Edges(wire, 2).Count);
        Assert.Equal(1, wire.Ranges[1].MaterialIndex);
        Assert.Equal(2, wire.Ranges[2].MaterialIndex);
        // The ranges are consecutive and do not overlap.
        Assert.Equal(wire.Ranges[1].StartIndex + wire.Ranges[1].IndexCount, wire.Ranges[2].StartIndex);
    }

    [Fact]
    public void Wireframe_IgnoresDegenerateTrianglesAndBrokenRanges()
    {
        var mesh = new UnifiedIndexedMesh();
        mesh.AddAttribute(MeshAttributeKey.Position, new ListMeshVertexAttribute<Vector3> { Vector3.Zero, Vector3.UnitX, Vector3.UnitY });
        mesh.AddIndices(new[] { 0, 0, 1 });
        mesh.DrawCalls.Add(new MeshDrawCall(MeshTopology.TriangleList, 0, 3));
        mesh.DrawCalls.Add(new MeshDrawCall(MeshTopology.TriangleList, 0, 30)); // reaches past the index buffer

        var wire = MeshVertexData.Build(mesh).BuildWireframe();

        Assert.Equal(2, wire.Ranges[0].IndexCount); // only the edge 0-1 is real
        Assert.Equal(0, wire.Ranges[1].IndexCount);
    }
}

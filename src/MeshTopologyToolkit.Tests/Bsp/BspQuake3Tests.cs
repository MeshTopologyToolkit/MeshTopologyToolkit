using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.IO.Compression;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Bsp;

public class BspQuake3Tests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "mtt_bsp3_" + Guid.NewGuid().ToString("N"));

    private const string Script = @"
// test shaders
textures/test/wall
{
    {
        map $lightmap
    }
    {
        map textures/test/wall.tga
        blendFunc GL_DST_COLOR GL_ZERO
    }
    {
        map textures/test/wall_glow.tga
        blendFunc GL_ONE GL_ONE
    }
}
textures/test/grate
{
    cull none
    {
        map textures/test/grate.tga
        alphaFunc GE128
    }
}
textures/test/flame
{
    {
        map textures/test/flame.tga
        blendFunc add
    }
}
textures/test/glass
{
    {
        map textures/test/glass.tga
        blendFunc blend
    }
}
textures/test/hidden
{
    surfaceparm nodraw
    {
        map textures/test/wall.tga
    }
}
";

    public BspQuake3Tests()
    {
        Directory.CreateDirectory(Path.Combine(_gameDir, "scripts"));
        Directory.CreateDirectory(Path.Combine(_gameDir, "textures", "test"));
        File.WriteAllText(Path.Combine(_gameDir, "scripts", "test.shader"), Script);
        WriteImage("wall.tga", new Color32(10, 20, 30, 255));
        WriteImage("wall_glow.tga", new Color32(200, 0, 0, 255));
        WriteImage("grate.tga", new Color32(1, 2, 3, 255));
        WriteImage("flame.tga", new Color32(100, 60, 20, 255));
        WriteImage("glass.tga", new Color32(5, 6, 7, 128));
        WriteImage("plain.jpg", new Color32(90, 90, 90, 255)); // no shader: found directly
    }

    public void Dispose() => Directory.Delete(_gameDir, true);

    private void WriteImage(string name, Color32 color)
    {
        var pixels = Enumerable.Repeat(color, 8 * 8).ToArray();
        var path = Path.Combine(_gameDir, "textures", "test", name);
        Assert.True(new StbImageFormat().TryWrite(new FileSystemEntry(path), new ImageContainer(new LDRImageMipMap(8, 8, 1, pixels))));
    }

    private FileContainer Read(Quake3TestBuilder builder, int patchSubdivisions = 4, bool lightmaps = true)
    {
        var options = new BspReadOptions { PatchSubdivisions = patchSubdivisions, IncludeLightmaps = lightmaps };
        options.GameDirectories.Add(_gameDir);
        Assert.True(new BspFileFormat(options).TryRead(new InMemoryFileSystemEntry("test.bsp", builder.Build()), out var content));
        return content;
    }

    private static Quake3TestBuilder Wall() => new Quake3TestBuilder { Shaders = { } }.WithShaders("textures/test/wall");

    private static UnifiedIndexedMesh Mesh(FileContainer content) => Assert.IsType<UnifiedIndexedMesh>(content.Meshes[0]);

    private static IReadOnlyList<T> Attribute<T>(UnifiedIndexedMesh mesh, MeshAttributeKey key) where T : notnull
    {
        Assert.True(mesh.TryGetAttribute<T>(key, out var attribute));
        return attribute;
    }

    private static Color32[] DecodePng(Texture texture)
    {
        Assert.True(new StbImageFormat().TryRead(texture.FileSystemEntry!, out var image));
        return image[0].GetPixels().ToArray();
    }

    private static readonly MeshAttributeKey Uv1Key = new MeshAttributeKey(MeshAttributeNames.TexCoord, 1);

    [Fact]
    public void ReadsQuadWithCounterClockwiseWindingAndTexCoords()
    {
        var mesh = Mesh(Read(Wall()));
        var positions = Attribute<Vector3>(mesh, MeshAttributeKey.Position);
        var uv0 = Attribute<Vector2>(mesh, MeshAttributeKey.TexCoord);

        Assert.Equal(4, positions.Count);
        Assert.Equal(new Vector2(1, 1), uv0[2]);
        Assert.Equal(6, mesh.Indices.Count);
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = positions[mesh.Indices[i]];
            var b = positions[mesh.Indices[i + 1]];
            var c = positions[mesh.Indices[i + 2]];
            Assert.True(Vector3.Cross(b - a, c - a).Z > 0);
        }
    }

    [Fact]
    public void RemapsLightmapCoordinatesIntoAtlasWithOverbright()
    {
        var content = Read(Wall());
        var mesh = Mesh(content);
        var uv1 = Attribute<Vector2>(mesh, Uv1Key);

        // The 128x128 page sits behind a one pixel border, so the first texel is at (1, 1).
        Assert.Equal(1f / 1024f, uv1[0].X, 5);
        Assert.Equal((1f + 128f) / 1024f, uv1[2].X, 5);
        Assert.Equal((1f + 128f) / 1024f, uv1[2].Y, 5);

        var material = Assert.Single(content.Materials);
        Assert.Equal(1, material.TexCoordParams[MaterialParam.Lightmap]);
        var page = DecodePng(material.TextureParams[MaterialParam.Lightmap]);
        Assert.Equal(new Color32(128, 128, 128, 255), page[5 * 1024 + 5]); // 64 * 2 overbright
        Assert.Equal(new Color32(255, 128, 64, 255), page[1 * 1024 + 1]);  // 200,100,50 * 2 clips: hue is preserved
    }

    [Fact]
    public void PatchIsTessellatedWithCornersAndCurvature()
    {
        var mesh = Mesh(Read(new Quake3TestBuilder { IncludePatch = true }.WithShaders("textures/test/wall"), patchSubdivisions: 4));
        var positions = Attribute<Vector3>(mesh, MeshAttributeKey.Position);
        var normals = Attribute<Vector3>(mesh, MeshAttributeKey.Normal);

        var patch = Enumerable.Range(0, positions.Count).Where(i => positions[i].X >= 900).ToArray();
        Assert.Equal(25, patch.Length); // (4 + 1)^2 for the single 3x3 patch
        Assert.Contains(patch, i => positions[i] == new Vector3(1000, 0, 0));
        Assert.Contains(patch, i => positions[i] == new Vector3(1064, 64, 0));
        // The centre of a biquadratic patch is 0.25 of the raised middle control point.
        Assert.Contains(patch, i => Math.Abs(positions[i].X - 1032) < 1e-3 && Math.Abs(positions[i].Y - 32) < 1e-3 && Math.Abs(positions[i].Z - 8) < 1e-3);
        Assert.All(patch, i => Assert.Equal(1f, normals[i].Length(), 3));

        var triangles = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            if (positions[mesh.Indices[i]].X < 900) continue;
            ++triangles;
            var a = positions[mesh.Indices[i]];
            var b = positions[mesh.Indices[i + 1]];
            var c = positions[mesh.Indices[i + 2]];
            Assert.True(Vector3.Cross(b - a, c - a).Z > 0, "patch triangles must face +Z");
        }
        Assert.Equal(4 * 4 * 2, triangles);
    }

    [Fact]
    public void VertexLitSurfacesCarryBakedColorAndPointAtWhiteBlock()
    {
        var content = Read(new Quake3TestBuilder { IncludeSoup = true }.WithShaders("textures/test/wall"));
        var mesh = Mesh(content);
        var positions = Attribute<Vector3>(mesh, MeshAttributeKey.Position);
        var colors = Attribute<Vector4>(mesh, MeshAttributeKey.Color);
        var uv1 = Attribute<Vector2>(mesh, Uv1Key);

        var soup = Enumerable.Range(0, positions.Count).First(i => positions[i].X >= 2000);
        Assert.Equal(new Vector4(200f / 255f, 100f / 255f, 50f / 255f, 1f), colors[soup]);
        Assert.Equal(Vector4.One, colors[0]); // lightmapped vertices stay white

        // The white block follows the 128x128 page on the same atlas row: 130 pixels wide, border included.
        var page = DecodePng(Assert.Single(content.Materials).TextureParams[MaterialParam.Lightmap]);
        var x = (int)(uv1[soup].X * 1024f);
        var y = (int)(uv1[soup].Y * 1024f);
        Assert.Equal(new Color32(255, 255, 255, 255), page[y * 1024 + x]);
    }

    [Fact]
    public void ResolvesShaderStagesIntoMaterialSettings()
    {
        var builder = new Quake3TestBuilder().WithShaders("textures/test/wall", "textures/test/grate", "textures/test/flame", "textures/test/glass");
        var content = Read(builder);
        var byName = content.Materials.ToDictionary(m => m.Name);

        var wall = byName["textures/test/wall"];
        Assert.Equal(AlphaMode.Opaque, wall.AlphaMode);
        Assert.Equal(new Color32(10, 20, 30, 255), DecodePng(wall.TextureParams[MaterialParam.BaseColor])[0]); // not the lightmap stage
        Assert.Equal(new Color32(200, 0, 0, 255), DecodePng(wall.TextureParams[MaterialParam.Emissive])[0]);    // additive layer is the glow
        Assert.Equal(TextureFilter.Linear, wall.TextureParams[MaterialParam.BaseColor].Filter);

        var grate = byName["textures/test/grate"];
        Assert.Equal(AlphaMode.Mask, grate.AlphaMode);
        Assert.True(grate.DoubleSided);

        var flame = byName["textures/test/flame"];
        Assert.Equal(AlphaMode.Blend, flame.AlphaMode);
        Assert.Equal(new Color32(100, 60, 20, 100), DecodePng(flame.TextureParams[MaterialParam.BaseColor])[0]); // brightest channel becomes alpha

        Assert.Equal(AlphaMode.Blend, byName["textures/test/glass"].AlphaMode);
    }

    [Theory]
    [InlineData("textures/test/hidden", 0)]        // surfaceparm nodraw in the script
    [InlineData("textures/test/wall", 0x80)]       // SURF_NODRAW
    [InlineData("textures/test/wall", 0x100)]      // SURF_HINT
    [InlineData("textures/test/wall", 0x200)]      // SURF_SKIP
    [InlineData("textures/test/wall", 0x4)]        // SURF_SKY
    [InlineData("noshader", 0)]
    [InlineData("textures/common/caulk", 0)]       // tool texture without any image
    public void SkipsHiddenSurfaces(string shader, int flags)
    {
        var builder = new Quake3TestBuilder();
        builder.Shaders.Clear();
        builder.Shaders.Add((shader, flags));
        Assert.Empty(Read(builder).Meshes);
    }

    [Fact]
    public void FlaresAreIgnored()
    {
        var mesh = Mesh(Read(new Quake3TestBuilder { IncludeFlare = true }.WithShaders("textures/test/wall")));
        Assert.Equal(4, Attribute<Vector3>(mesh, MeshAttributeKey.Position).Count);
    }

    [Fact]
    public void FindsImagesWithoutShaderAndFallsBackToCheckerTexture()
    {
        var content = Read(new Quake3TestBuilder().WithShaders("textures/test/plain", "textures/test/unknown"));
        var byName = content.Materials.ToDictionary(m => m.Name);

        Assert.Equal(new Color32(90, 90, 90, 255), DecodePng(byName["textures/test/plain"].TextureParams[MaterialParam.BaseColor])[0].WithAlpha()); // .jpg found for the name
        var checker = DecodePng(byName["textures/test/unknown"].TextureParams[MaterialParam.BaseColor]);
        Assert.Equal(new Color32(255, 0, 255, 255), checker[0]);
    }

    [Fact]
    public void ReadsMapShadersAndImagesFromPk3()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, byte[] data)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data, 0, data.Length);
            }
            Add("maps/test.bsp", Wall().Build());
            Add("scripts/test.shader", System.Text.Encoding.ASCII.GetBytes(Script));
            Add("textures/test/wall.tga", File.ReadAllBytes(Path.Combine(_gameDir, "textures", "test", "wall.tga")));
        }
        ms.Position = 0;
        using var archive = new ZipArchiveAdapter(ms);

        Assert.True(new BspFileFormat().TryRead(new ArchiveFileSystemEntry(archive, "maps/test.bsp"), out var content));
        var material = Assert.Single(content.Materials);
        Assert.Equal(new Color32(10, 20, 30, 255), DecodePng(material.TextureParams[MaterialParam.BaseColor])[0]);
    }

    [Fact]
    public void BrushEntitiesBecomeNodesAndMapIsConvertedToYUp()
    {
        var builder = new Quake3TestBuilder().WithShaders("textures/test/wall");
        var content = Read(builder);
        var gltf = content.ToGltfSpace();

        var positions = Attribute<Vector3>(Mesh(gltf), MeshAttributeKey.Position);
        Assert.Equal(64 * 0.0254f, positions[1].X, 4);
        Assert.Equal(0f, positions[1].Y, 4);
        Assert.Equal(-64 * 0.0254f, positions[2].Z, 4);
    }

    [Fact]
    public void ExportsToGlb()
    {
        var gltf = Read(new Quake3TestBuilder { IncludePatch = true }.WithShaders("textures/test/wall")).ToGltfSpace();
        var path = Path.Combine(_gameDir, "q3.glb");
        var format = new MeshTopologyToolkit.Gltf.GltfFileFormat();
        Assert.True(format.TryWrite(new FileSystemEntry(path), gltf));
        Assert.True(format.TryRead(new FileSystemEntry(path), out var reloaded));
        Assert.NotEmpty(reloaded.Meshes);
    }

    [Fact]
    public void RejectsUnsupportedIdTechVariants()
    {
        var data = Wall().Build();
        data[4] = 41; // Daikatana uses another IBSP layout
        Assert.False(new BspFileFormat().TryRead(new InMemoryFileSystemEntry("a.bsp", data), out _));
    }
}

internal static class Quake3TestBuilderExtensions
{
    public static Quake3TestBuilder WithShaders(this Quake3TestBuilder builder, params string[] names)
    {
        builder.Shaders.Clear();
        foreach (var name in names)
            builder.Shaders.Add((name, 0));
        return builder;
    }

    /// <summary>JPEG has no alpha and is lossy: compare only RGB within a tolerance by snapping the channels.</summary>
    public static Color32 WithAlpha(this Color32 c)
        => new Color32((byte)(Math.Round(c.R / 5.0) * 5), (byte)(Math.Round(c.G / 5.0) * 5), (byte)(Math.Round(c.B / 5.0) * 5), 255);
}

using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Bsp;

public class BspQuake2Tests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "mtt_bsp2_" + Guid.NewGuid().ToString("N"));

    public BspQuake2Tests()
    {
        Directory.CreateDirectory(Path.Combine(_gameDir, "pics"));
        Directory.CreateDirectory(Path.Combine(_gameDir, "textures", "e1u1"));
        File.WriteAllBytes(Path.Combine(_gameDir, "pics", "colormap.pcx"), Quake2TestBuilder.BuildColormapPcx());
        File.WriteAllBytes(Path.Combine(_gameDir, "textures", "e1u1", "wall.wal"), Quake2TestBuilder.BuildWal("e1u1/wall", 9));
    }

    public void Dispose() => Directory.Delete(_gameDir, true);

    private FileContainer Read(Quake2TestBuilder builder, bool useGameDir = true)
    {
        var options = new BspReadOptions();
        if (useGameDir)
            options.GameDirectories.Add(_gameDir);
        var entry = new InMemoryFileSystemEntry("test.bsp", builder.Build());
        Assert.True(new BspFileFormat(options).TryRead(entry, out var content));
        return content;
    }

    private static UnifiedIndexedMesh Mesh(FileContainer content) => Assert.IsType<UnifiedIndexedMesh>(content.Meshes[0]);

    private static Color32[] DecodePng(Texture texture)
    {
        Assert.True(new StbImageFormat().TryRead(texture.FileSystemEntry!, out var image));
        return image[0].GetPixels().ToArray();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsQuadWithCounterClockwiseWinding(bool extended)
    {
        var content = Read(new Quake2TestBuilder { Extended = extended });
        var mesh = Mesh(content);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));

        Assert.Equal(4, positions.Count);
        Assert.Equal(new Vector3(64, 0, 0), positions[3]); // reached through a negative surfedge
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
    public void DecodesWalWithPaletteFromColormapPcx()
    {
        var content = Read(new Quake2TestBuilder());
        var material = Assert.Single(content.Materials);
        Assert.Equal("e1u1/wall", material.Name);

        var texture = material.TextureParams[MaterialParam.BaseColor];
        Assert.Equal(TextureFilter.Nearest, texture.Filter);
        var pixels = DecodePng(texture);
        Assert.Equal(Quake2TestBuilder.WalSize * Quake2TestBuilder.WalSize, pixels.Length);
        Assert.Equal(new Color32(9, 246, 7, 255), pixels[0]);
        Assert.Equal(new Color32(5, 250, 7, 255), pixels[1]);
    }

    [Fact]
    public void TextureCoordinatesUseWalSize()
    {
        var mesh = Mesh(Read(new Quake2TestBuilder()));
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv));

        // Vertex 2 is (64, 64): s = x, t = y, divided by the 16 texel WAL.
        Assert.Equal(4f, uv[2].X, 4);
        Assert.Equal(4f, uv[2].Y, 4);
    }

    [Fact]
    public void LightmapIsRgbAtFinalBrightness()
    {
        var content = Read(new Quake2TestBuilder { LightValue = 64 });
        var material = Assert.Single(content.Materials);
        Assert.Equal(1, material.TexCoordParams[MaterialParam.Lightmap]);

        var page = DecodePng(material.TextureParams[MaterialParam.Lightmap]);
        // No 2x overbright for Quake II, and the channels stay separate.
        Assert.Equal(new Color32(64, 32, 16, 255), page[3 * 1024 + 3]);
    }

    [Fact]
    public void DecoupledLightmapUsesPerFaceMatrix()
    {
        var content = Read(new Quake2TestBuilder { Decoupled = true, Extended = true });
        var mesh = Mesh(content);
        Assert.True(mesh.TryGetAttribute<Vector2>(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), out var uv1));

        // 9x9 luxels at 8 units: vertex (64, 64) is luxel (8, 8); the page origin is one texel in because of the border.
        Assert.Equal((1 + 8 + 0.5f) / 1024f, uv1[2].X, 5);
        Assert.Equal((1 + 8 + 0.5f) / 1024f, uv1[2].Y, 5);
        Assert.Equal((1 + 0 + 0.5f) / 1024f, uv1[0].X, 5);

        var material = Assert.Single(content.Materials);
        var page = DecodePng(material.TextureParams[MaterialParam.Lightmap]);
        Assert.Equal(new Color32(64, 32, 16, 255), page[5 * 1024 + 5]);
    }

    [Theory]
    [InlineData(0x4)]   // SURF_SKY
    [InlineData(0x80)]  // SURF_NODRAW
    [InlineData(0x100)] // SURF_HINT
    [InlineData(0x200)] // SURF_SKIP
    public void SkipsSkyAndToolSurfaces(int flags)
    {
        var options = new BspReadOptions();
        options.GameDirectories.Add(_gameDir);
        var entry = new InMemoryFileSystemEntry("test.bsp", new Quake2TestBuilder { SurfaceFlags = flags }.Build());
        Assert.True(new BspFileFormat(options).TryRead(entry, out var content));
        Assert.Empty(content.Meshes);
    }

    [Fact]
    public void WarpSurfacesAreDrawnWithoutLightmap()
    {
        var content = Read(new Quake2TestBuilder { SurfaceFlags = 0x8 }); // SURF_WARP
        var material = Assert.Single(content.Materials);
        Assert.False(material.TextureParams.ContainsKey(MaterialParam.Lightmap));
    }

    [Theory]
    [InlineData(0x10, 0.33f)]
    [InlineData(0x20, 0.66f)]
    public void TranslucentSurfacesBlend(int flags, float alpha)
    {
        var content = Read(new Quake2TestBuilder { SurfaceFlags = flags });
        var material = Assert.Single(content.Materials);
        Assert.Equal(AlphaMode.Blend, material.AlphaMode);
        Assert.True(material.DoubleSided);
        Assert.Equal(alpha, material.Vector4Params[MaterialParam.BaseColor].W, 3);
        Assert.False(material.TextureParams.ContainsKey(MaterialParam.Lightmap));
    }

    [Fact]
    public void MissingWalFallsBackToCheckerTexture()
    {
        var content = Read(new Quake2TestBuilder { TextureName = "nothing/here" });
        var material = Assert.Single(content.Materials);
        var pixels = DecodePng(material.TextureParams[MaterialParam.BaseColor]);
        Assert.Equal(16 * 16, pixels.Length);
        Assert.Equal(new Color32(255, 0, 255, 255), pixels[0]);
    }

    [Fact]
    public void FindsWalAndPaletteInsideTheSameArchive()
    {
        var pak = Archives.ArchiveTests.BuildPak(
            ("maps/test.bsp", new Quake2TestBuilder().Build()),
            ("pics/colormap.pcx", Quake2TestBuilder.BuildColormapPcx()),
            ("textures/e1u1/wall.wal", Quake2TestBuilder.BuildWal("e1u1/wall", 11)));
        using var archive = new PakArchive(new MemoryStream(pak));

        Assert.True(new BspFileFormat().TryRead(new ArchiveFileSystemEntry(archive, "maps/test.bsp"), out var content));
        var pixels = DecodePng(Assert.Single(content.Materials).TextureParams[MaterialParam.BaseColor]);
        Assert.Equal(new Color32(11, 244, 7, 255), pixels[0]);
    }

    [Fact]
    public void ConvertsZUpMapUnitsToYUpMetres()
    {
        var options = new BspReadOptions();
        options.GameDirectories.Add(_gameDir);
        var entry = new InMemoryFileSystemEntry("test.bsp", new Quake2TestBuilder().Build());
        var format = new BspFileFormat(options);
        Assert.True(format.TryRead(entry, out var content));
        var gltf = content.ToGltfSpace();

        Assert.True(Mesh(gltf).TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        // Map (64, 64, 0) units -> glTF (x, z, -y) metres.
        Assert.Equal(64 * 0.0254f, positions[2].X, 4);
        Assert.Equal(0f, positions[2].Y, 4);
        Assert.Equal(-64 * 0.0254f, positions[2].Z, 4);
    }

    [Theory]
    [InlineData("IBSP", 41)] // Daikatana
    [InlineData("QBSP", 46)]
    [InlineData("RBSP", 1)]
    public void RejectsOtherIdTechVersions(string ident, int version)
    {
        var data = new Quake2TestBuilder { Ident = ident, Version = version }.Build();
        Assert.False(new BspFileFormat().TryRead(new InMemoryFileSystemEntry("a.bsp", data), out _));
    }
}

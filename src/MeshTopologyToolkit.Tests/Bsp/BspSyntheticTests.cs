using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Numerics;

namespace MeshTopologyToolkit.Tests.Bsp;

public class BspSyntheticTests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "mtt_bsp_" + Guid.NewGuid().ToString("N"));

    public BspSyntheticTests()
    {
        Directory.CreateDirectory(Path.Combine(_gameDir, "gfx"));
        File.WriteAllBytes(Path.Combine(_gameDir, "gfx", "palette.lmp"), BspTestBuilder.QuakePalette());
    }

    public void Dispose() => Directory.Delete(_gameDir, true);

    private FileContainer Read(BspTestBuilder builder, bool lightmaps = true)
    {
        var options = new BspReadOptions { IncludeLightmaps = lightmaps };
        options.GameDirectories.Add(_gameDir);
        var entry = new InMemoryFileSystemEntry("test.bsp", builder.Build());
        Assert.True(new BspFileFormat(options).TryRead(entry, out var content));
        return content;
    }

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

    [Theory]
    [InlineData(BspTestBuilder.Kind.Quake29)]
    [InlineData(BspTestBuilder.Kind.Bsp2)]
    [InlineData(BspTestBuilder.Kind.HalfLife30)]
    public void ReadsQuadWithCounterClockwiseWinding(BspTestBuilder.Kind kind)
    {
        var content = Read(new BspTestBuilder { Variant = kind });
        var mesh = Mesh(content);
        var positions = Attribute<Vector3>(mesh, MeshAttributeKey.Position);

        Assert.Equal(4, positions.Count);
        Assert.Equal(new Vector3(0, 0, 0), positions[0]);
        Assert.Equal(new Vector3(0, 64, 0), positions[1]);
        Assert.Equal(new Vector3(64, 64, 0), positions[2]);
        Assert.Equal(new Vector3(64, 0, 0), positions[3]); // reached through a negative surfedge
        Assert.Equal(6, mesh.Indices.Count);

        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var a = positions[mesh.Indices[i]];
            var b = positions[mesh.Indices[i + 1]];
            var c = positions[mesh.Indices[i + 2]];
            // Face normal is +Z, so counter-clockwise triangles seen from +Z have a positive Z cross product.
            Assert.True(Vector3.Cross(b - a, c - a).Z > 0);
        }
        Assert.All(Attribute<Vector3>(mesh, MeshAttributeKey.Normal), n => Assert.Equal(Vector3.UnitZ, n));
    }

    [Fact]
    public void ComputesTextureCoordinatesFromTexInfo()
    {
        var mesh = Mesh(Read(new BspTestBuilder()));
        var uv = Attribute<Vector2>(mesh, MeshAttributeKey.TexCoord);

        // 16x16 texture, s = x and t = y.
        Assert.Equal(new Vector2(0, 0), uv[0]);
        Assert.Equal(new Vector2(0, 4), uv[1]);
        Assert.Equal(new Vector2(4, 4), uv[2]);
        Assert.Equal(new Vector2(4, 0), uv[3]);
    }

    [Fact]
    public void PacksLightmapIntoAtlasWithBorderAndOverbright()
    {
        var content = Read(new BspTestBuilder { LightValue = 64 });
        var mesh = Mesh(content);
        var uv1 = Attribute<Vector2>(mesh, new MeshAttributeKey(MeshAttributeNames.TexCoord, 1));

        // Face is 64x64 units = 5x5 luxels. The first luxel sits at (1, 1) behind the border; samples are at texel centres.
        Assert.Equal((1 + 0 + 0.5f) / 1024f, uv1[0].X, 5);
        Assert.Equal((1 + 4 + 0.5f) / 1024f, uv1[2].X, 5);
        Assert.Equal((1 + 4 + 0.5f) / 1024f, uv1[2].Y, 5);

        var material = Assert.Single(content.Materials);
        Assert.Equal(1, material.TexCoordParams[MaterialParam.Lightmap]);
        var page = DecodePng(material.TextureParams[MaterialParam.Lightmap]);
        Assert.Equal(1024 * 1024, page.Length);
        Assert.Equal(new Color32(128, 128, 128, 255), page[3 * 1024 + 3]); // 64 * 2 overbright, grey for Quake 1
        Assert.Equal(new Color32(128, 128, 128, 255), page[0]); // border replicates the edge texel
    }

    [Fact]
    public void LightmapsCanBeDisabled()
    {
        var content = Read(new BspTestBuilder(), lightmaps: false);
        var material = Assert.Single(content.Materials);

        Assert.False(material.TextureParams.ContainsKey(MaterialParam.Lightmap));
        Assert.False(Mesh(content).HasAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1)));
    }

    [Fact]
    public void DecodesQuakeTextureWithExternalPalette()
    {
        var content = Read(new BspTestBuilder { FirstColumnIndex = 9 });
        var material = Assert.Single(content.Materials);
        var texture = material.TextureParams[MaterialParam.BaseColor];

        Assert.Equal(TextureFilter.Nearest, texture.Filter);
        var pixels = DecodePng(texture);
        Assert.Equal(16 * 16, pixels.Length);
        Assert.Equal(new Color32(9, 246, 7, 255), pixels[0]);
        Assert.Equal(new Color32(5, 250, 7, 255), pixels[1]);
    }

    [Fact]
    public void HalfLifeTextureUsesEmbeddedPaletteAndRgbLightmap()
    {
        // No game directory palette is needed: the texture carries its own.
        var options = new BspReadOptions { SearchPath = new SearchPathFileSystem() };
        var entry = new InMemoryFileSystemEntry("test.bsp", new BspTestBuilder { Variant = BspTestBuilder.Kind.HalfLife30, FirstColumnIndex = 9, LightValue = 40 }.Build());
        Assert.True(new BspFileFormat(options).TryRead(entry, out var content));

        var material = Assert.Single(content.Materials);
        Assert.Equal(new Color32(9, 246, 7, 255), DecodePng(material.TextureParams[MaterialParam.BaseColor])[0]);
        Assert.Equal(new Color32(80, 80, 80, 255), DecodePng(material.TextureParams[MaterialParam.Lightmap])[3 * 1024 + 3]);
    }

    [Fact]
    public void AlphaTestTexturesGetTransparentIndex255()
    {
        var content = Read(new BspTestBuilder { Variant = BspTestBuilder.Kind.HalfLife30, TextureName = "{fence", FirstColumnIndex = 255 });
        var material = Assert.Single(content.Materials);

        Assert.Equal(AlphaMode.Mask, material.AlphaMode);
        var pixels = DecodePng(material.TextureParams[MaterialParam.BaseColor]);
        Assert.Equal(0, pixels[0].A);
        Assert.Equal(255, pixels[1].A);
    }

    [Theory]
    [InlineData("sky1")]
    [InlineData("clip")]
    [InlineData("aaatrigger")]
    public void SkipsSkyAndToolTextures(string textureName)
    {
        var content = Read(new BspTestBuilder { TextureName = textureName });
        Assert.Empty(content.Meshes);
    }

    [Fact]
    public void IncludesSkyWhenRequested()
    {
        var options = new BspReadOptions { IncludeSky = true };
        options.GameDirectories.Add(_gameDir);
        var entry = new InMemoryFileSystemEntry("test.bsp", new BspTestBuilder { TextureName = "sky1" }.Build());

        Assert.True(new BspFileFormat(options).TryRead(entry, out var content));
        Assert.Single(content.Meshes);
        // Sky has no lightmap.
        Assert.False(Assert.Single(content.Materials).TextureParams.ContainsKey(MaterialParam.Lightmap));
    }

    [Fact]
    public void BrushEntitiesBecomeNodesAndTriggersAreSkipped()
    {
        var content = Read(new BspTestBuilder
        {
            ModelCount = 2,
            Entities = "{\"classname\" \"worldspawn\"}\n" +
                       "{\"classname\" \"func_door\" \"model\" \"*1\" \"origin\" \"10 20 30\"}\n" +
                       "{\"classname\" \"trigger_multiple\" \"model\" \"*1\"}\n" +
                       "{\"classname\" \"info_player_start\" \"origin\" \"1 2 3\"}\n",
        });

        var scene = Assert.Single(content.Scenes);
        Assert.Equal(2, scene.Children.Count);
        Assert.Equal("world", scene.Children[0].Name);
        var door = scene.Children[1];
        Assert.StartsWith("func_door", door.Name);
        var transform = Assert.IsType<TRSTransform>(door.Transform);
        Assert.Equal(new Vector3(10, 20, 30), transform.Translation);
        Assert.Equal(2, content.Meshes.Count); // world and door model
    }

    [Fact]
    public void BrushEntitiesCanBeDisabled()
    {
        var options = new BspReadOptions { IncludeBrushEntities = false };
        options.GameDirectories.Add(_gameDir);
        var builder = new BspTestBuilder { ModelCount = 2, Entities = "{\"classname\" \"func_door\" \"model\" \"*1\"}" };

        Assert.True(new BspFileFormat(options).TryRead(new InMemoryFileSystemEntry("t.bsp", builder.Build()), out var content));
        Assert.Single(Assert.Single(content.Scenes).Children);
    }

    [Fact]
    public void ConvertsZUpMapUnitsToYUpMetres()
    {
        var content = Read(new BspTestBuilder());
        Assert.NotNull(content.FileToGltfTransform);

        var gltf = content.ToGltfSpace();
        var positions = Attribute<Vector3>((UnifiedIndexedMesh)gltf.Meshes[0], MeshAttributeKey.Position);

        // Quake (x, y, z) -> glTF (x, z, -y) scaled by 0.0254; the quad lies on the floor (z = 0) so it ends up at y = 0.
        Assert.Equal(0.0f, positions[1].X, 5);
        Assert.Equal(0.0f, positions[1].Y, 5);
        Assert.Equal(-64 * 0.0254f, positions[1].Z, 5);
        Assert.Equal(64 * 0.0254f, positions[3].X, 5);

        // Up in Quake (+Z) is up in glTF (+Y) and the winding still faces up.
        var normals = Attribute<Vector3>((UnifiedIndexedMesh)gltf.Meshes[0], MeshAttributeKey.Normal);
        Assert.Equal(Vector3.UnitY, normals[0]);
        var mesh = (UnifiedIndexedMesh)gltf.Meshes[0];
        var a = positions[mesh.Indices[0]];
        var b = positions[mesh.Indices[1]];
        var c = positions[mesh.Indices[2]];
        Assert.True(Vector3.Cross(b - a, c - a).Y > 0);
    }

    [Fact]
    public void ReadsFromArchiveAndFindsPaletteInSameArchive()
    {
        var pak = Archives.ArchiveTests.BuildPak(("maps/test.bsp", new BspTestBuilder { FirstColumnIndex = 9 }.Build()), ("gfx/palette.lmp", BspTestBuilder.QuakePalette()));
        using var archive = new PakArchive(new MemoryStream(pak));

        Assert.True(new BspFileFormat().TryRead(new ArchiveFileSystemEntry(archive, "maps/test.bsp"), out var content));
        var pixels = DecodePng(Assert.Single(content.Materials).TextureParams[MaterialParam.BaseColor]);
        Assert.Equal(new Color32(9, 246, 7, 255), pixels[0]);
    }

    [Fact]
    public void ReadsColouredLightFromLitFile()
    {
        var lit = new List<byte> { (byte)'Q', (byte)'L', (byte)'I', (byte)'T', 1, 0, 0, 0 };
        for (int i = 0; i < 25; ++i)
            lit.AddRange(new byte[] { 10, 20, 30 });
        var files = new Dictionary<string, byte[]>
        {
            ["test.bsp"] = new BspTestBuilder().Build(),
            ["test.lit"] = lit.ToArray(),
        };
        var options = new BspReadOptions { SearchPath = new SearchPathFileSystem() };
        Assert.True(new BspFileFormat(options).TryRead(new InMemoryFileSystemEntry("test.bsp", files), out var content));

        var page = DecodePng(Assert.Single(content.Materials).TextureParams[MaterialParam.Lightmap]);
        Assert.Equal(new Color32(20, 40, 60, 255), page[3 * 1024 + 3]); // overbright x2
    }

    [Fact]
    public void ExportsToGlbWithLightmapAsOcclusion()
    {
        var content = Read(new BspTestBuilder()).ToGltfSpace();
        var gltf = new MeshTopologyToolkit.Gltf.GltfFileFormat();
        var path = Path.Combine(_gameDir, "map.glb"); // the temp folder is removed with the test

        Assert.True(gltf.TryWrite(new FileSystemEntry(path), content));
        Assert.True(gltf.TryRead(new FileSystemEntry(path), out var reloaded));

        var mesh = Assert.IsAssignableFrom<IMesh>(Assert.Single(reloaded.Meshes));
        Assert.True(mesh.HasAttribute(MeshAttributeKey.TexCoord));
        Assert.True(mesh.HasAttribute(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1)));
        var material = Assert.Single(reloaded.Materials);
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.BaseColor));
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.Occlusion));
        Assert.Equal(1, material.TexCoordParams[MaterialParam.Occlusion]);
    }

    [Fact]
    public void RejectsUnsupportedVersionsAndGarbage()
    {
        var format = new BspFileFormat();
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("a.bsp", new byte[300]), out _));

        var ibsp = new byte[300];
        System.Text.Encoding.ASCII.GetBytes("IBSP").CopyTo(ibsp, 0);
        ibsp[4] = 41; // Daikatana
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("a.bsp", ibsp), out _));
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("a.bsp", new byte[8]), out _));
    }

    [Fact]
    public void EntityParserHandlesQuotedValues()
    {
        var entities = EntityLumpParser.Parse("{\"a\" \"b c\"\n\"origin\" \"1 2 3\"}\n{\"x\" \"y\"}\0");

        Assert.Equal(2, entities.Count);
        Assert.Equal("b c", entities[0]["a"]);
        Assert.Equal("y", entities[1]["X"]); // keys are case-insensitive
    }
}

using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Numerics;
using System.Text;

namespace MeshTopologyToolkit.Tests.Bsp;

public class BspSourceTests : IDisposable
{
    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "mtt_bspsrc_" + Guid.NewGuid().ToString("N"));

    public BspSourceTests()
    {
        Directory.CreateDirectory(Path.Combine(_gameDir, "materials", "test"));
        File.WriteAllText(Path.Combine(_gameDir, "materials", "test", "wall.vmt"), "\"LightmappedGeneric\"\n{\n\t\"$basetexture\" \"test/wall\"\n}\n");
        File.WriteAllBytes(Path.Combine(_gameDir, "materials", "test", "wall.vtf"), Vtf(2, 2, 12, Bgra(255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 128)));
        File.WriteAllBytes(Path.Combine(_gameDir, "materials", "test", "other.vtf"), Vtf(2, 2, 12, Bgra(1, 2, 3, 255, 1, 2, 3, 255, 1, 2, 3, 255, 1, 2, 3, 255)));
        File.WriteAllText(Path.Combine(_gameDir, "materials", "test", "derived.vmt"),
            "\"patch\"\n{\n\t\"include\" \"materials/test/wall.vmt\"\n\t\"replace\"\n\t{\n\t\t\"$basetexture\" \"test/other\"\n\t\t\"$nocull\" 1\n\t}\n}\n");
        File.WriteAllText(Path.Combine(_gameDir, "materials", "test", "glass.vmt"),
            "\"LightmappedGeneric\"\n{\n\t// comment\n\t\"$basetexture\" \"test/wall\"\n\t\"$translucent\" \"1\"\n}\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_gameDir, true); } catch (IOException) { }
    }

    private BspMap Read(SourceTestBuilder builder, Action<BspReadOptions>? configure = null)
    {
        var options = new BspReadOptions();
        var search = new SearchPathFileSystem();
        search.MountDirectory(_gameDir);
        options.SearchPath = search;
        configure?.Invoke(options);
        var path = Path.Combine(_gameDir, "test_map.bsp");
        File.WriteAllBytes(path, builder.Build());
        Assert.True(new BspFileFormat(options).TryReadMap(new FileSystemEntry(path), out var map));
        return map;
    }

    private static UnifiedIndexedMesh WorldMesh(BspMap map) => Assert.IsType<UnifiedIndexedMesh>(Assert.Single(map.Content.Meshes));

    [Fact]
    public void ReadsFloorQuadWithCounterClockwiseTriangles()
    {
        var map = Read(new SourceTestBuilder());
        var mesh = WorldMesh(map);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvs));

        Assert.Equal(4, positions.Count);
        Assert.Equal(6, mesh.Indices.Count);
        Assert.All(normals, n => Assert.Equal(Vector3.UnitZ, n));
        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var cross = Vector3.Cross(positions[mesh.Indices[i + 1]] - positions[mesh.Indices[i]], positions[mesh.Indices[i + 2]] - positions[mesh.Indices[i]]);
            Assert.True(cross.Z > 0, "triangles must face +Z");
        }

        // One texel per unit on a 64x64 texture.
        var far = Enumerable.Range(0, positions.Count).Single(i => positions[i] == new Vector3(64, 64, 0));
        Assert.Equal(new Vector2(1, 1), uvs[far]);
        Assert.Equal("sky_test01", map.SkyName);
    }

    [Fact]
    public void ResolvesMaterialTextureAndLightmap()
    {
        var map = Read(new SourceTestBuilder());
        var material = Assert.Single(map.Content.Materials);
        Assert.Equal("test/wall", material.Name);
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.BaseColor));
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.Lightmap));
        Assert.Equal(AlphaMode.Opaque, material.AlphaMode);
        Assert.Contains(map.Content.Textures, t => t.FileSystemEntry?.Name.Contains("_lightmap") == true);

        // Lightmap UVs address texels of the atlas page, inside the 5x5 block.
        var mesh = WorldMesh(map);
        Assert.True(mesh.TryGetAttribute<Vector2>(new MeshAttributeKey(MeshAttributeNames.TexCoord, 1), out var lm));
        Assert.All(lm, uv => Assert.InRange(uv.X, 0f, 6f / 1024f));
    }

    [Fact]
    public void LightmapMantissaAndExponentGiveFullBrightness()
    {
        var map = Read(new SourceTestBuilder());
        var page = Assert.Single(map.Content.Textures, t => t.FileSystemEntry?.Name.Contains("_lightmap") == true);
        using var stream = page.FileSystemEntry!.OpenRead()!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var files = new Dictionary<string, byte[]> { ["page.png"] = ms.ToArray() };
        Assert.True(new StbImageFormat().TryRead(new InMemoryFileSystemEntry("page.png", files), out var image));
        var texel = image[0].GetPixels()[1 * image[0].Width + 1];
        Assert.True(texel.R >= 250, $"expected a bright lightmap texel, got {texel.R}");
    }

    [Fact]
    public void PatchMaterialsApplyReplacedParameters()
    {
        var search = new SearchPathFileSystem();
        search.MountDirectory(_gameDir);
        var materials = new SourceMaterials(search, () => new Texture("missing.png", new byte[1]));

        var derived = materials.Resolve("test/derived");
        Assert.NotNull(derived.BaseColor);
        Assert.Contains("test_other", derived.BaseColor!.FileSystemEntry!.Name);
        Assert.True(derived.DoubleSided);

        var glass = materials.Resolve("test/glass");
        Assert.Equal(AlphaMode.Blend, glass.AlphaMode);

        var tool = materials.Resolve("tools/toolsnodraw");
        Assert.True(tool.Skip);

        var missing = materials.Resolve("does/not/exist");
        Assert.Equal("missing.png", missing.BaseColor!.FileSystemEntry!.Name);
        Assert.Equal(1, materials.MissingCount);
    }

    [Fact]
    public void BuildsDisplacementGrid()
    {
        var map = Read(new SourceTestBuilder { Displacement = true });
        var mesh = WorldMesh(map);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));

        Assert.Equal(25, positions.Count);                // (2^2 + 1)^2 vertices
        Assert.Equal(4 * 4 * 2 * 3, mesh.Indices.Count);  // two triangles per cell
        Assert.Equal(8f, positions.Max(p => p.Z));
        Assert.Equal(1, positions.Count(p => p.Z == 8f));
        Assert.Equal(new Vector3(32, 32, 8), positions.Single(p => p.Z == 8f));
        Assert.All(normals, n => Assert.True(n.Z > 0.9f, "a gentle bump keeps normals pointing up"));

        for (int i = 0; i < mesh.Indices.Count; i += 3)
        {
            var cross = Vector3.Cross(positions[mesh.Indices[i + 1]] - positions[mesh.Indices[i]], positions[mesh.Indices[i + 2]] - positions[mesh.Indices[i]]);
            Assert.True(cross.Z > 0, "displacement triangles must face +Z");
        }
    }

    [Theory]
    [InlineData(0x80)]  // nodraw
    [InlineData(0x100)] // hint
    [InlineData(0x200)] // skip
    public void SkipsHiddenSurfaces(int flags)
    {
        var map = Read(new SourceTestBuilder { TexInfoFlags = flags });
        Assert.Empty(map.Content.Meshes);
    }

    [Fact]
    public void SkipsToolMaterials()
    {
        var map = Read(new SourceTestBuilder { Material = "tools/toolsclip" });
        Assert.Empty(map.Content.Meshes);
    }

    [Fact]
    public void SkyIsOptIn()
    {
        var sky = new SourceTestBuilder { Material = "tools/toolsskybox", TexInfoFlags = 0x4 };
        Assert.Empty(Read(sky).Content.Meshes);

        var map = Read(sky, o => o.IncludeSky = true);
        Assert.Single(map.Content.Meshes);
        Assert.True(map.GetFlags("tools/toolsskybox").HasFlag(BspSurfaceFlags.Sky));
    }

    [Fact]
    public void ExposesStaticPropPlacements()
    {
        var map = Read(new SourceTestBuilder { StaticProp = true });
        var prop = Assert.Single(map.StaticProps);
        Assert.Equal("models/test/box.mdl", prop.ModelPath);
        Assert.Equal(new Vector3(10, 20, 30), prop.Origin);
        Assert.Equal(new Vector3(0, 90, 0), prop.Angles);
        // The model file does not exist, so no node is added for it.
        Assert.DoesNotContain(map.Content.Scenes[0].Children, n => n.Name.StartsWith("prop_static_"));
    }

    [Fact]
    public void PropAnglesRotateLikeTheSourceEngine()
    {
        // Yaw 90 turns +X (forward) into +Y.
        var yaw = Vector3.Transform(Vector3.UnitX, SourceSceneBuilder.AnglesToQuaternion(new Vector3(0, 90, 0)));
        Assert.True(Vector3.Distance(yaw, Vector3.UnitY) < 1e-5f);

        // Positive pitch tips the nose of the model down.
        var pitch = Vector3.Transform(Vector3.UnitX, SourceSceneBuilder.AnglesToQuaternion(new Vector3(90, 0, 0)));
        Assert.True(Vector3.Distance(pitch, -Vector3.UnitZ) < 1e-5f);

        // Positive roll turns +Y toward +Z.
        var roll = Vector3.Transform(Vector3.UnitY, SourceSceneBuilder.AnglesToQuaternion(new Vector3(0, 0, 90)));
        Assert.True(Vector3.Distance(roll, Vector3.UnitZ) < 1e-5f);
    }

    [Fact]
    public void RejectsUnsupportedVersionsAndCompressedLumps()
    {
        var path = Path.Combine(_gameDir, "bad.bsp");

        File.WriteAllBytes(path, new SourceTestBuilder { Version = 21 }.Build());
        Assert.False(new BspFileFormat().TryReadMap(new FileSystemEntry(path), out _));

        File.WriteAllBytes(path, new SourceTestBuilder { CompressedLump = true }.Build());
        Assert.False(new BspFileFormat().TryReadMap(new FileSystemEntry(path), out _));
    }

    [Fact]
    public void ReadsPakfileMaterialsOverTheGameFiles()
    {
        // A map's embedded ZIP overrides game materials: put a different base texture for test/wall in it.
        var raw = new SourceTestBuilder().Build();
        var withPak = AppendPakfile(raw, new Dictionary<string, byte[]>
        {
            ["materials/test/wall.vmt"] = Encoding.ASCII.GetBytes("\"LightmappedGeneric\" { \"$basetexture\" \"test/other\" }"),
        });
        var path = Path.Combine(_gameDir, "pak_map.bsp");
        File.WriteAllBytes(path, withPak);

        var search = new SearchPathFileSystem();
        search.MountDirectory(_gameDir);
        Assert.True(new BspFileFormat(new BspReadOptions { SearchPath = search }).TryReadMap(new FileSystemEntry(path), out var map));
        var material = Assert.Single(map.Content.Materials);
        Assert.Contains("test_other", material.TextureParams[MaterialParam.BaseColor].FileSystemEntry!.Name);
    }

    [Fact]
    public void VpkArchiveReadsPreloadedEmbeddedAndNumberedData()
    {
        var dir = Path.Combine(_gameDir, "vpk");
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "pak_000.vpk"), Encoding.ASCII.GetBytes("0123456789"));

        // Tree: extension "txt" -> directory "dir/sub" -> a (preload "abc" + 5 bytes in the directory file) and b (4 bytes of pak_000 at offset 2).
        var tree = new List<byte>();
        void Str(string s) { tree.AddRange(Encoding.ASCII.GetBytes(s)); tree.Add(0); }
        void Entry(int preload, int archive, int offset, int length, string preloadData)
        {
            tree.AddRange(BitConverter.GetBytes(0u));
            tree.AddRange(BitConverter.GetBytes((ushort)preload));
            tree.AddRange(BitConverter.GetBytes((ushort)archive));
            tree.AddRange(BitConverter.GetBytes(offset));
            tree.AddRange(BitConverter.GetBytes(length));
            tree.AddRange(BitConverter.GetBytes((ushort)0xFFFF));
            tree.AddRange(Encoding.ASCII.GetBytes(preloadData));
        }
        Str("txt"); Str("dir/sub");
        Str("a"); Entry(3, 0x7FFF, 0, 5, "abc");
        Str("b"); Entry(0, 0, 2, 4, "");
        Str(""); // end of files
        Str(""); // end of directories
        Str(""); // end of extensions

        var ms = new MemoryStream();
        ms.Write(BitConverter.GetBytes(0x55AA1234u), 0, 4);
        ms.Write(BitConverter.GetBytes(2u), 0, 4);
        ms.Write(BitConverter.GetBytes((uint)tree.Count), 0, 4);
        ms.Write(new byte[16], 0, 16); // v2: data section size, MD5 section sizes, signature size
        ms.Write(tree.ToArray(), 0, tree.Count);
        ms.Write(Encoding.ASCII.GetBytes("defgh"), 0, 5);
        var dirPath = Path.Combine(dir, "pak_dir.vpk");
        File.WriteAllBytes(dirPath, ms.ToArray());

        using var vpk = VpkArchive.Open(dirPath);
        Assert.Equal(2, vpk.Entries.Count);
        Assert.Equal("abcdefgh", ReadText(vpk.GetEntry("dir/sub/a.txt")!));
        Assert.Equal("2345", ReadText(vpk.GetEntry("DIR\\SUB\\B.TXT")!));
        Assert.Equal(8, vpk.GetEntry("dir/sub/a.txt")!.Length);

        // The search path mounts *_dir.vpk files of a game directory.
        using var search = SearchPathFileSystem.ForGameDirectory(dir);
        Assert.NotNull(search.Find("dir/sub/b.txt"));
    }

    [Fact]
    public void VtfDecoderReadsCommonFormats()
    {
        // DXT1: one block of colour 0 = pure red, all indices 0.
        var dxt = new byte[8];
        dxt[0] = 0x00; dxt[1] = 0xF8; // c0 = 0xF800
        dxt[2] = 0x1F; dxt[3] = 0x00; // c1 = 0x001F
        Assert.True(VtfDecoder.TryDecode(Vtf(4, 4, 13, dxt), out var w, out var h, out var px, out var alpha));
        Assert.Equal((4, 4), (w, h));
        Assert.All(px, p => Assert.Equal(new Color32(255, 0, 0, 255), p));
        Assert.False(alpha);

        // BGRA8888 keeps the channel order and alpha.
        Assert.True(VtfDecoder.TryDecode(Vtf(2, 1, 12, Bgra(10, 20, 30, 40, 50, 60, 70, 80)), out w, out h, out px, out alpha));
        Assert.Equal(new Color32(30, 20, 10, 40), px[0]);
        Assert.Equal(new Color32(70, 60, 50, 80), px[1]);
        Assert.True(alpha);

        // Unknown format and a damaged header are rejected.
        Assert.False(VtfDecoder.TryDecode(Vtf(2, 2, 24, new byte[64]), out _, out _, out _, out _));
        Assert.False(VtfDecoder.TryDecode(new byte[10], out _, out _, out _, out _));
    }

    [Fact]
    public void KeyValuesParsesNestedSectionsAndComments()
    {
        var root = KeyValues.Parse("// header\n\"Shader\"\n{\n  $a 1\n  \"$b\" \"two words\"\n  sub { x y } // trailing\n}\n");
        var shader = Assert.Single(root.Children);
        Assert.Equal("Shader", shader.Key);
        Assert.Equal("1", shader.GetString("$A"));
        Assert.Equal("two words", shader.GetString("$b"));
        Assert.Equal("y", shader.Find("sub")!.GetString("x"));
    }

    [Fact]
    public void FastPngRoundTripsOpaqueAndTransparentImages()
    {
        var pixels = new[] { new Color32(1, 2, 3, 255), new Color32(250, 100, 50, 255), new Color32(0, 0, 0, 255), new Color32(9, 9, 9, 255), new Color32(5, 6, 7, 255), new Color32(255, 255, 255, 255) };
        AssertPngRoundTrip(3, 2, pixels);

        var withAlpha = (Color32[])pixels.Clone();
        withAlpha[4] = new Color32(5, 6, 7, 128);
        AssertPngRoundTrip(3, 2, withAlpha);
    }

    private static void AssertPngRoundTrip(int width, int height, Color32[] pixels)
    {
        var png = FastPng.Encode(width, height, pixels);
        var files = new Dictionary<string, byte[]> { ["i.png"] = png };
        Assert.True(new StbImageFormat().TryRead(new InMemoryFileSystemEntry("i.png", files), out var image));
        Assert.Equal((width, height), (image[0].Width, image[0].Height));
        Assert.Equal(pixels, image[0].GetPixels().ToArray());
    }

    private static string ReadText(IArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.ASCII);
        return reader.ReadToEnd();
    }

    private static byte[] Bgra(params byte[] bytes) => bytes;

    /// <summary>A VTF 7.1 file (no low resolution image, one mip) holding the raw image data.</summary>
    private static byte[] Vtf(int width, int height, int format, byte[] data)
    {
        var header = new byte[64];
        Encoding.ASCII.GetBytes("VTF\0").CopyTo(header, 0);
        BitConverter.GetBytes(7).CopyTo(header, 4);
        BitConverter.GetBytes(1).CopyTo(header, 8);
        BitConverter.GetBytes(64).CopyTo(header, 12);
        BitConverter.GetBytes((ushort)width).CopyTo(header, 16);
        BitConverter.GetBytes((ushort)height).CopyTo(header, 18);
        BitConverter.GetBytes((ushort)1).CopyTo(header, 24);   // frames
        BitConverter.GetBytes(format).CopyTo(header, 52);      // high resolution format
        header[56] = 1;                                        // mip count
        BitConverter.GetBytes(-1).CopyTo(header, 57);          // no low resolution image
        return header.Concat(data).ToArray();
    }

    /// <summary>Appends a stored (uncompressed) ZIP as the pakfile lump (lump 40) of a map built by <see cref="SourceTestBuilder"/>.</summary>
    private static byte[] AppendPakfile(byte[] map, Dictionary<string, byte[]> files)
    {
        var zip = new MemoryStream();
        using (var archive = new System.IO.Compression.ZipArchive(zip, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            foreach (var (name, data) in files)
            {
                var entry = archive.CreateEntry(name, System.IO.Compression.CompressionLevel.NoCompression);
                using var stream = entry.Open();
                stream.Write(data, 0, data.Length);
            }
        }

        // The builder writes lump 40 as empty and places the lumps back to back: the new lump goes to the end, behind the last lump.
        var result = map.Concat(zip.ToArray()).ToArray();
        BitConverter.GetBytes(map.Length).CopyTo(result, 8 + 40 * 16);
        BitConverter.GetBytes((int)zip.Length).CopyTo(result, 12 + 40 * 16);
        return result;
    }
}

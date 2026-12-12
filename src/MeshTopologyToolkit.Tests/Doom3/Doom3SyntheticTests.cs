using System.IO.Compression;
using System.Numerics;
using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Dds;
using MeshTopologyToolkit.Doom3;

namespace MeshTopologyToolkit.Tests.Doom3;

public class Doom3SyntheticTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "mtt_doom3_" + Guid.NewGuid().ToString("N"));

    public Doom3SyntheticTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private const string Materials = @"
// test materials
table sinTable { { 0, 1 } }

textures/test/wall
{
    qer_editorimage textures/test/wall_ed.tga
    diffusemap   textures/test/wall_d.tga
    specularmap  textures/test/wall_s.tga
    bumpmap      addnormals( textures/test/wall_local.tga, heightmap( textures/test/wall_h.tga, 4 ) )
}
textures/test/grate
{
    twosided
    {
        blend diffusemap
        map textures/test/grate_d.tga
        alphatest 0.5
    }
}
textures/test/glow
{
    translucent
    {
        blend add
        map textures/test/glow.tga
    }
}
textures/common/caulk
{
    qer_editorimage textures/common/caulk.tga
    noimpact
}
textures/common/clip
{
    qer_editorimage textures/common/clip.tga
    noimpact
    nonsolid
    monsterclip
    playerclip
    noshadows
}
textures/test/lake
{
    water
    translucent
    {
        blend add
        map textures/test/glow.tga
    }
}
textures/test/rungs
{
    metal
    ladder
    diffusemap textures/test/wall_d.tga
}
";

    private static byte[] Tga(int width, int height, Color32 color, Func<int, int, Color32>? pixel = null)
    {
        var pixels = new Color32[width * height];
        for (int y = 0; y < height; ++y)
            for (int x = 0; x < width; ++x)
                pixels[y * width + x] = pixel?.Invoke(x, y) ?? color;
        var files = new Dictionary<string, byte[]>();
        Assert.True(new StbImageFormat().TryWrite(new InMemoryFileSystemEntry("image.tga", files), new ImageContainer(new LDRImageMipMap(width, height, 1, pixels))));
        return files["image.tga"];
    }

    /// <summary>A game folder with loose files: the materials and the images they refer to.</summary>
    private string WriteGameFolder()
    {
        var baseDir = Path.Combine(_dir, "base");
        Directory.CreateDirectory(Path.Combine(baseDir, "materials"));
        Directory.CreateDirectory(Path.Combine(baseDir, "textures", "test"));
        File.WriteAllText(Path.Combine(baseDir, "materials", "test.mtr"), Materials);
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "wall_d.tga"), Tga(8, 8, new Color32(200, 40, 40, 255)));
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "wall_s.tga"), Tga(8, 8, new Color32(90, 90, 90, 255)));
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "wall_local.tga"), Tga(8, 8, new Color32(128, 128, 255, 255)));
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "wall_h.tga"), Tga(8, 8, new Color32(0, 0, 0, 255), (x, y) => new Color32((byte)(x * 30), (byte)(x * 30), (byte)(x * 30), 255)));
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "grate_d.tga"), Tga(4, 4, new Color32(10, 200, 10, 128)));
        File.WriteAllBytes(Path.Combine(baseDir, "textures", "test", "glow.tga"), Tga(4, 4, new Color32(255, 255, 255, 255)));
        return _dir;
    }

    private Doom3FileFormat CreateFormat()
    {
        var options = new Doom3ReadOptions();
        options.GameDirectories.Add(WriteGameFolder());
        return new Doom3FileFormat(options);
    }

    private static Doom3Map ReadMap(Doom3FileFormat format, string name, byte[] bytes)
    {
        Assert.True(format.TryReadMap(new InMemoryFileSystemEntry(name, bytes), out var map));
        return map;
    }

    private static void AssertTwoRooms(Doom3Map map)
    {
        Assert.Equal(2, map.Areas.Count);
        Assert.All(map.Areas, a => Assert.NotNull(a.Node));
        Assert.Equal("_area0", map.Scene.Children[0].Name);
        Assert.Equal("_area1", map.Scene.Children[1].Name);

        var portal = Assert.Single(map.Portals);
        Assert.Equal(0, portal.PositiveArea);
        Assert.Equal(1, portal.NegativeArea);
        Assert.Equal(4, portal.Points.Count);
        Assert.Equal(new Vector3(64, 64, 64), portal.Points[2]);
        // The plane faces the positive area (area 0, at x < 64), the way the game stores portals.
        var plane = portal.Plane;
        Assert.Equal(-1f, plane.X, 3);
        Assert.True(plane.X * 10 + plane.W > 0, "the positive area is in front of the portal");
        Assert.True(plane.X * 100 + plane.W < 0, "the negative area is behind the portal");
        Assert.Equal(new Vector3(64, 0, 0), portal.BoundsMin);
        Assert.Equal(new Vector3(64, 64, 64), portal.BoundsMax);
        Assert.Equal(new Vector3(64, 32, 32), portal.Center);

        Assert.Equal(new[] { 1 }, map.GetNeighbours(0).ToArray());
        Assert.Equal(0, map.FindArea(new Vector3(10, 10, 10)));
        Assert.Equal(1, map.FindArea(new Vector3(100, 10, 10)));

        // Counter-clockwise floors that face up.
        foreach (var mesh in map.Content.Meshes.Cast<UnifiedIndexedMesh>())
        {
            Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var positions));
            Assert.Equal(6, mesh.Indices.Count);
            var n = Vector3.Cross(positions[mesh.Indices[1]] - positions[mesh.Indices[0]], positions[mesh.Indices[2]] - positions[mesh.Indices[0]]);
            Assert.True(n.Z > 0, "the floor should face up");
        }
        Assert.NotNull(map.Content.FileToGltfTransform);
    }

    [Fact]
    public void ReadsTextProcAreasPortalsAndNodes()
    {
        var format = CreateFormat();
        var map = ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));
        AssertTwoRooms(map);

        // The material of the surfaces comes from the .mtr file: the diffuse, normal and specular maps.
        var material = Assert.Single(map.Content.Materials);
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.BaseColor));
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.Normal));
        Assert.True(material.TextureParams.ContainsKey(MaterialParam.SpecularColor));
        Assert.DoesNotContain("missing", material.TextureParams[MaterialParam.BaseColor].FileSystemEntry!.Name);
    }

    [Fact]
    public void ReadsBinaryProcOfTheBfgEdition()
    {
        var quad = new Func<int, Doom3TestBuilder.SurfaceSpec>(x => new Doom3TestBuilder.SurfaceSpec
        {
            Positions = new[] { new Vector3(x, 0, 0), new Vector3(x + 64, 0, 0), new Vector3(x + 64, 64, 0), new Vector3(x, 64, 0) },
            UVs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
            Indices = new[] { 0, 2, 1, 0, 3, 2 },
        });
        var bytes = Doom3TestBuilder.BinaryProc("maps/game/test.map",
            new[]
            {
                ("_area0", new[] { quad(0) }),
                ("_area1", new[] { quad(64) }),
                ("_prelight_light_1", new[] { quad(0) }),
            },
            2,
            new[] { new Doom3TestBuilder.PortalSpec { PositiveArea = 0, NegativeArea = 1, Points = new[] { new Vector3(64, 0, 0), new Vector3(64, 64, 0), new Vector3(64, 64, 64), new Vector3(64, 0, 64) } } },
            new[] { (new Vector4(1, 0, 0, -64), -2, -1) });

        var format = CreateFormat();
        var map = ReadMap(format, "test.bproc", bytes);
        AssertTwoRooms(map);

        var mesh = (UnifiedIndexedMesh)map.Content.Meshes[0];
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvs));
        Assert.Equal(new Vector2(1, 1), uvs[2]);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var normals));
        Assert.True(normals[0].Z > 0.99f);
    }

    [Fact]
    public void PlacesEntityModelsFromTheMapFile()
    {
        var map = @"Version 2
// entity 0
{
""classname"" ""worldspawn""
// primitive 0
{
 brushDef3
 {
  ( 0 0 1 -64 ) ( ( 0.03125 0 0 ) ( 0 0.03125 0 ) ) ""textures/test/wall"" 0 0 0
 }
}
}
// entity 1
{
""classname"" ""func_static""
""name"" ""func_static_1""
""model"" ""func_static_1""
""origin"" ""100 200 300""
""angle"" ""90""
}
// entity 2
{
""classname"" ""light""
""name"" ""light_1""
""origin"" ""0 0 0""
}
";
        var proc = Doom3TestBuilder.TextProc() + @"
model { ""func_static_1"" 1
{ ""textures/test/wall"" 3 3
( 0 0 0 0 0 0 0 1 ) ( 8 0 0 1 0 0 0 1 ) ( 0 8 0 0 1 0 0 1 )
0 2 1
}
}
";
        File.WriteAllText(Path.Combine(_dir, "test.proc"), proc);
        File.WriteAllText(Path.Combine(_dir, "test.map"), map);

        var format = CreateFormat();
        Assert.True(format.TryReadMap(new FileSystemEntry(Path.Combine(_dir, "test.map")), out var result));
        Assert.Equal(3, result.Entities.Count);
        Assert.Equal("func_static", result.Entities[1].ClassName);
        Assert.Equal(new Vector3(100, 200, 300), result.Entities[1].Origin);

        var entities = Assert.Single(result.Scene.Children, c => c.Name == "entities");
        var node = Assert.Single(entities.Children);
        Assert.Equal("func_static_1", node.Name);
        var matrix = node.Transform.ToMatrix();
        Assert.Equal(new Vector3(100, 200, 300), matrix.Translation);
        // A yaw of 90 degrees turns the x axis into the y axis.
        var turned = Vector3.TransformNormal(Vector3.UnitX, matrix);
        Assert.Equal(0f, turned.X, 3);
        Assert.Equal(1f, turned.Y, 3);
    }

    [Fact]
    public void ReadsGameFilesFromPk4Archives()
    {
        var baseDir = Path.Combine(_dir, "pk4game", "base");
        Directory.CreateDirectory(baseDir);
        using (var zip = ZipFile.Open(Path.Combine(baseDir, "pak000.pk4"), ZipArchiveMode.Create))
        {
            void Add(string name, byte[] data)
            {
                using var s = zip.CreateEntry(name).Open();
                s.Write(data, 0, data.Length);
            }
            Add("materials/test.mtr", System.Text.Encoding.ASCII.GetBytes(Materials));
            Add("textures/test/wall_d.tga", Tga(8, 8, new Color32(200, 40, 40, 255)));
            Add("maps/test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));
        }

        var options = new Doom3ReadOptions();
        options.GameDirectories.Add(Path.Combine(_dir, "pk4game"));
        var format = new Doom3FileFormat(options);
        var pk4 = Path.Combine(baseDir, "pak000.pk4");
        var entry = ArchivePath.Resolve(pk4 + "/maps/test.proc", out var archive);
        using (archive)
        {
            Assert.True(format.TryReadMap(entry, out var map));
            AssertTwoRooms(map);
            var material = Assert.Single(map.Content.Materials);
            Assert.True(material.TextureParams.ContainsKey(MaterialParam.BaseColor));
        }
    }

    [Fact]
    public void ResourcesArchiveReadsTheBfgContainer()
    {
        var bytes = Doom3TestBuilder.Resources(("generated/maps/game/a.bproc", new byte[] { 1, 2, 3 }), ("materials/x.mtr", new byte[] { 9 }));
        var path = Path.Combine(_dir, "test.resources");
        File.WriteAllBytes(path, bytes);

        ResourcesArchive.Register();
        Assert.True(ArchivePath.IsArchiveFile(path));
        using var archive = ArchivePath.OpenArchive(path);
        Assert.Equal(2, archive.Entries.Count);
        var entry = archive.GetEntry("Generated\\Maps\\Game\\a.bproc");
        Assert.NotNull(entry);
        Assert.Equal("a.bproc", entry!.Name);
        using var stream = entry.Open();
        var read = new byte[3];
        Assert.Equal(3, stream.Read(read, 0, 3));
        Assert.Equal(new byte[] { 1, 2, 3 }, read);
    }

    [Fact]
    public void ReadsMapsFromResourceContainers()
    {
        var quad = new Doom3TestBuilder.SurfaceSpec
        {
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(64, 0, 0), new Vector3(64, 64, 0), new Vector3(0, 64, 0) },
            UVs = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) },
            Indices = new[] { 0, 2, 1, 0, 3, 2 },
        };
        var proc = Doom3TestBuilder.BinaryProc("maps/game/test.map", new[] { ("_area0", new[] { quad }) }, 1, Array.Empty<Doom3TestBuilder.PortalSpec>(), Array.Empty<(Vector4, int, int)>());
        var common = Doom3TestBuilder.Resources(("materials/test.mtr", System.Text.Encoding.ASCII.GetBytes(Materials)),
            ("generated/images/textures/test/wall_d#__0100.bimage", Doom3TestBuilder.BImageRgba8(2, 2, new[] { new Color32(255, 0, 0, 255), new Color32(0, 255, 0, 255), new Color32(0, 0, 255, 255), new Color32(255, 255, 255, 255) })));
        var maps = Doom3TestBuilder.Resources(("generated/maps/game/test.bproc", proc));

        var baseDir = Path.Combine(_dir, "bfg", "base");
        Directory.CreateDirectory(Path.Combine(baseDir, "maps"));
        File.WriteAllBytes(Path.Combine(baseDir, "_common.resources"), common);
        File.WriteAllBytes(Path.Combine(baseDir, "maps", "test.resources"), maps);

        ResourcesArchive.Register();
        var format = new Doom3FileFormat();
        var entry = ArchivePath.Resolve(Path.Combine(baseDir, "maps", "test.resources") + "/generated/maps/game/test.bproc", out var archive);
        using (archive)
        {
            Assert.True(format.TryReadMap(entry, out var map));
            var area = Assert.Single(map.Areas);
            Assert.NotNull(area.Node);
            var material = Assert.Single(map.Content.Materials);
            // The diffuse image comes from the converted file of the BFG Edition.
            var texture = material.TextureParams[MaterialParam.BaseColor];
            Assert.StartsWith("textures_test_wall_d", texture.FileSystemEntry!.Name);
        }
    }

    [Fact]
    public void MaterialParserReadsStagesAndImageExpressions()
    {
        var decls = new Dictionary<string, Doom3MaterialDecl>();
        MtrParser.Parse(Materials, decls);

        var wall = decls["textures/test/wall"];
        Assert.Equal("textures/test/wall_d.tga", wall.DiffuseMap);
        Assert.Equal("textures/test/wall_s.tga", wall.SpecularMap);
        Assert.Equal("addnormals(textures/test/wall_local.tga,heightmap(textures/test/wall_h.tga,4))", wall.BumpMap);
        Assert.True(wall.IsDrawn);

        var grate = decls["textures/test/grate"];
        Assert.Equal("textures/test/grate_d.tga", grate.DiffuseMap);
        Assert.True(grate.AlphaTest);
        Assert.True(grate.TwoSided);

        var glow = decls["textures/test/glow"];
        Assert.Equal("textures/test/glow.tga", glow.StageMap);
        Assert.Equal("add", glow.StageBlend);
        Assert.True(glow.Translucent);

        Assert.False(decls["textures/common/caulk"].IsDrawn);
        Assert.False(decls.ContainsKey("sinTable"));
    }

    [Fact]
    public void GeneratedImageNamesFollowTheGameConvention()
    {
        Assert.Equal("textures/base_wall/gotbpanel1_s", Doom3ImageLoader.GeneratedName("textures/base_wall/gotbpanel1_s.tga"));
        Assert.Equal("addnormals/models/weapons/hands/hand_local/heightmap/models/weapons/hands/hand_add/3",
            Doom3ImageLoader.GeneratedName("addnormals(models/weapons/hands/hand_local.tga, heightmap(models/weapons/hands/hand_add.tga, 3))"));
    }

    [Fact]
    public void BImageDecoderReadsRgba8AndConvertsNormals()
    {
        var pixels = new[] { new Color32(1, 2, 3, 4), new Color32(5, 6, 7, 8), new Color32(9, 10, 11, 12), new Color32(13, 14, 15, 16) };
        Assert.True(BImageDecoder.TryDecode(Doom3TestBuilder.BImageRgba8(2, 2, pixels), out var image));
        Assert.Equal(2, image.Width);
        Assert.Equal(new Color32(9, 10, 11, 12), image.Pixels[2]);

        // A flat normal (0, 0, 1) is stored as x = 128, y = 128 and gets its blue channel back.
        var flat = BImageDecoder.NormalPixel(128, 128);
        Assert.True(flat.B > 250);
        Assert.False(BImageDecoder.TryDecode(new byte[] { 1, 2, 3 }, out _));
    }

    [Fact]
    public void BlockCompressionDecodesDxt1Blocks()
    {
        // c0 = white, c1 = black, every pixel uses index 0 (c0); the second block is the other way round.
        var data = new byte[]
        {
            0xFF, 0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
            0xFF, 0xFF, 0x00, 0x00, 0x55, 0x55, 0x55, 0x55, // every index 1 = c1 (black)
        };
        var pixels = BlockCompression.Decode(data, 0, 8, 4, BlockFormat.Bc1WithAlpha);
        Assert.False(BlockCompression.HasTransparency(pixels));
        Assert.Equal(new Color32(255, 255, 255, 255), pixels[0]);
        Assert.Equal(new Color32(0, 0, 0, 255), pixels[4]);
    }

    [Fact]
    public void ReadsLwoObjects()
    {
        var model = Doom3LwoModel.Read(Doom3TestBuilder.Lwo2Triangle(), "test");
        var surface = Assert.Single(model.Surfaces);
        Assert.Equal("textures/test/wall", surface.Material);
        Assert.Equal(3, surface.Positions.Count);
        // LightWave is Y-up: the point (0, 1, 0) is up in Doom 3's Z-up space.
        Assert.Contains(new Vector3(0, 0, 1), surface.Positions);
        Assert.Equal(3, surface.Indices.Count);
        Assert.Contains(new Vector2(0, 0), surface.TexCoords); // V is flipped: LightWave's (0, 1) becomes (0, 0)
    }

    [Fact]
    public void ReadsAseObjects()
    {
        const string ase = @"*3DSMAX_ASCIIEXPORT	200
*MATERIAL_LIST {
	*MATERIAL_COUNT 1
	*MATERIAL 0 {
		*MATERIAL_NAME ""wall""
		*MAP_DIFFUSE {
			*BITMAP ""//base/textures/test/wall.tga""
		}
	}
}
*GEOMOBJECT {
	*NODE_NAME ""box""
	*MESH {
		*MESH_NUMVERTEX 3
		*MESH_NUMFACES 1
		*MESH_VERTEX_LIST {
			*MESH_VERTEX 0 0.0 0.0 0.0
			*MESH_VERTEX 1 8.0 0.0 0.0
			*MESH_VERTEX 2 0.0 8.0 0.0
		}
		*MESH_FACE_LIST {
			*MESH_FACE    0:    A:    0 B:    1 C:    2 AB:    1 BC:    1 CA:    1	 *MESH_SMOOTHING 1 	*MESH_MTLID 0
		}
		*MESH_NUMTVERTEX 3
		*MESH_TVERTLIST {
			*MESH_TVERT 0 0.0 0.0 0.0
			*MESH_TVERT 1 1.0 0.0 0.0
			*MESH_TVERT 2 0.0 1.0 0.0
		}
		*MESH_NUMTVFACES 1
		*MESH_TFACELIST {
			*MESH_TFACE 0 0 1 2
		}
	}
	*MATERIAL_REF 0
}";
        var model = Doom3AseModel.Read(System.Text.Encoding.GetEncoding(28591).GetBytes(ase), "test");
        var surface = Assert.Single(model.Surfaces);
        Assert.Equal("textures/test/wall", surface.Material);
        Assert.Equal(3, surface.Positions.Count);
        Assert.Equal(new Vector3(8, 0, 0), surface.Positions[1]);
        Assert.Equal(new[] { 0, 2, 1 }, surface.Indices); // reversed to Doom 3's clockwise winding
        Assert.Equal(new Vector2(0, 0), surface.TexCoords[2]); // V is flipped
    }

    [Fact]
    public void ReadsMd5MeshesInBindPose()
    {
        const string md5 = @"MD5Version 10
commandline """"

numJoints 1
numMeshes 1

joints {
	""origin"" -1 ( 10 0 0 ) ( 0 0 0 )	//
}

mesh {
	// meshes: body
	shader ""models/test/body""

	numverts 3
	vert 0 ( 0 0 ) 0 1
	vert 1 ( 1 0 ) 1 1
	vert 2 ( 0 1 ) 2 1

	numtris 1
	tri 0 0 2 1

	numweights 3
	weight 0 0 1.0 ( 0 0 0 )
	weight 1 0 1.0 ( 5 0 0 )
	weight 2 0 1.0 ( 0 5 0 )
}
";
        var model = Md5Reader.ReadText(md5, "test");
        var surface = Assert.Single(model.Surfaces);
        Assert.Equal("models/test/body", surface.Material);
        // The identity rotation keeps the weights where they are; the joint moves them by (10, 0, 0).
        Assert.Equal(new Vector3(10, 0, 0), surface.Positions[0]);
        Assert.Equal(new Vector3(15, 0, 0), surface.Positions[1]);
        Assert.Equal(new Vector3(10, 5, 0), surface.Positions[2]);
        Assert.Equal(new[] { 0, 2, 1 }, surface.Indices);
    }

    [Fact]
    public void ReadsBinaryModelFiles()
    {
        var spec = new Doom3TestBuilder.SurfaceSpec
        {
            Material = "models/test/box",
            Positions = new[] { new Vector3(0, 0, 0), new Vector3(1, 0, 0), new Vector3(0, 1, 0) },
            UVs = new[] { new Vector2(0, 0), new Vector2(0.5f, 0), new Vector2(0, 1) },
            Indices = new[] { 0, 2, 1 },
        };
        var path = Path.Combine(_dir, "box.blwo");
        File.WriteAllBytes(path, Doom3TestBuilder.BinaryModel("models/test/box.lwo", spec));

        var format = CreateFormat();
        Assert.True(format.TryRead(new FileSystemEntry(path), out var content));
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(content.Meshes));
        Assert.Equal(3, mesh.Indices.Count);
        Assert.Single(content.Scenes);
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uvs));
        Assert.Equal(0.5f, uvs[1].X);
    }

    [Fact]
    public void RejectsFilesThatAreNotDoom3Maps()
    {
        var format = CreateFormat();
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("bad.proc", new byte[] { 1, 2, 3, 4, 5 }), out _));
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("bad.bproc", new byte[] { (byte)'P', (byte)'R', (byte)'O', 1, 0, 0 }), out _));
        Assert.False(format.TryRead(new InMemoryFileSystemEntry("bad.lwo", new byte[] { 1, 2, 3 }), out _));
    }

    [Fact]
    public void IdLexerHandlesCommentsQuotesAndPunctuation()
    {
        var lexer = new IdLexer("/* a */ foo \"bar baz\" // rest\n ( 1 -2.5 ) { }");
        Assert.Equal("foo", lexer.Next());
        Assert.Equal("bar baz", lexer.Next(out var quoted));
        Assert.True(quoted);
        var v = lexer.NextVector(2);
        Assert.Equal(new[] { 1f, -2.5f }, v);
        lexer.SkipBracedSection();
        Assert.True(lexer.AtEnd);
    }

    [Fact]
    public void AreasHaveTheConvexCellsOfTheNodeTree()
    {
        var format = CreateFormat();
        var map = ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));

        var room0 = map.Areas[0];
        var room1 = map.Areas[1];
        var cell = Assert.Single(room0.Cells);
        Assert.Single(room1.Cells);

        // The single split at x = 64 is the wall between the rooms; the other sides are cut at the extent of the map (the geometry plus a margin).
        Assert.Equal(64f, room0.VolumeMax.X, 2);
        Assert.Equal(64f, room1.VolumeMin.X, 2);
        Assert.True(room0.VolumeMin.X < 0 && room1.VolumeMax.X > 128);
        Assert.Equal(room0.VolumeMax.X, cell.BoundsMax.X, 2);

        Assert.True(room0.Contains(new Vector3(10, 10, 10)));
        Assert.False(room0.Contains(new Vector3(100, 10, 10)));
        Assert.True(room1.Contains(new Vector3(100, 10, 10)));
        Assert.True(cell.Contains(new Vector3(0, 0, 0)));
        Assert.All(cell.Planes, p => Assert.Equal(1f, new Vector3(p.X, p.Y, p.Z).Length(), 3));
    }

    [Fact]
    public void FindsThePortalThatADoorClosesByItsBounds()
    {
        var format = CreateFormat();
        var map = ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));

        // A door frame that overlaps the portal at x = 64.
        Assert.Equal(0, map.FindPortal(new Vector3(60, 10, 0), new Vector3(68, 50, 60)));
        Assert.Equal(-1, map.FindPortal(new Vector3(0, 0, 0), new Vector3(10, 10, 10)));
    }

    [Fact]
    public void ContentsAndSurfaceFlagsOfMaterialsFollowTheirKeywords()
    {
        var decls = new Dictionary<string, Doom3MaterialDecl>();
        MtrParser.Parse(Materials, decls);

        Assert.Equal(Doom3ContentFlags.Solid | Doom3ContentFlags.Opaque, decls["textures/test/wall"].Contents);
        Assert.Equal(Doom3ContentFlags.Solid, decls["textures/test/glow"].Contents); // translucent: not opaque
        // Clip volumes are not solid for everyone: "nonsolid" removes the default.
        Assert.Equal(Doom3ContentFlags.MonsterClip | Doom3ContentFlags.PlayerClip, decls["textures/common/clip"].Contents);
        Assert.Equal(Doom3SurfaceFlags.NoImpact, decls["textures/common/clip"].SurfaceFlags);
        Assert.Equal(Doom3ContentFlags.Water, decls["textures/test/lake"].Contents);

        var rungs = decls["textures/test/rungs"];
        Assert.Equal(Doom3SurfaceType.Metal, rungs.SurfaceType);
        Assert.True(rungs.SurfaceFlags.HasFlag(Doom3SurfaceFlags.Ladder));
    }

    private static byte[] CollisionModelBytes(string name, int polygonContents = 0x8, int brushContents = 0x1)
        => Doom3TestBuilder.BinaryCollisionModel(name, new Vector3(0, 0, 0), new Vector3(16, 16, 16), "textures/test/clip", polygonContents, brushContents);

    [Fact]
    public void ReadsBinaryCollisionModels()
    {
        var file = Doom3TestBuilder.BinaryCollisionFile(CollisionModelBytes("worldMap"), CollisionModelBytes("func_static_1", 0x1, 0x1));
        var models = CollisionModelBinaryReader.ReadFile(file);

        Assert.Equal(new[] { "worldMap", "func_static_1" }, models.Select(m => m.Name));
        var world = models[0];
        Assert.Equal(new Vector3(16, 16, 16), world.BoundsMax);
        Assert.Equal(Doom3ContentFlags.PlayerClip | Doom3ContentFlags.Solid, world.Contents);

        var polygon = Assert.Single(world.Polygons);
        Assert.Equal(4, polygon.Points.Count);
        Assert.Equal(new Vector3(0, 0, 16), polygon.Points[0]);
        Assert.Equal(new Vector3(0, 16, 16), polygon.Points[3]);
        Assert.Equal(new Vector4(0, 0, 1, -16), polygon.Plane);
        Assert.Equal(Doom3ContentFlags.PlayerClip, polygon.Contents);
        Assert.Equal("textures/test/clip", polygon.Material);

        var brush = Assert.Single(world.Brushes);
        Assert.Equal(6, brush.Planes.Count);
        Assert.Equal(7, brush.PrimitiveNumber);
        Assert.True(brush.Contains(new Vector3(8, 8, 8)));
        Assert.False(brush.Contains(new Vector3(20, 8, 8)));

        Assert.Equal(3, world.Nodes.Count);
        var root = world.Nodes[0];
        Assert.Equal(0, root.Axis);
        Assert.Equal(1, root.FrontChild);
        Assert.Equal(2, root.BackChild);
        Assert.Empty(root.Polygons);
        Assert.Equal(new[] { 0 }, world.Nodes[1].Polygons);
        Assert.Equal(new[] { 0 }, world.Nodes[2].Brushes);

        // One model alone, as in a ".bcmodel" file.
        var single = CollisionModelBinaryReader.ReadModel(new BigReader(CollisionModelBytes("models/test/box.lwo")));
        Assert.Equal("models/test/box.lwo", single.Name);
    }

    [Fact]
    public void RejectsDamagedCollisionFiles()
    {
        var file = Doom3TestBuilder.BinaryCollisionFile(CollisionModelBytes("worldMap"));
        Assert.Throws<InvalidDataException>(() => CollisionModelBinaryReader.ReadFile(file.Take(file.Length - 20).ToArray()));
        Assert.Throws<InvalidDataException>(() => CollisionModelBinaryReader.ReadFile(file.Concat(new byte[] { 1, 2, 3 }).ToArray()));
        Assert.Throws<InvalidDataException>(() => CollisionModelBinaryReader.ReadFile(new byte[] { 0, 0, 0, 1, 0, 0, 0, 0 }));
    }

    [Fact]
    public void ReadsTextCollisionModels()
    {
        var text = Doom3TestBuilder.TextCollisionFile("worldMap", "textures/test/clip", "solid,opaque");
        var models = CollisionModelTextReader.ReadFile(text, material => material == "textures/test/clip" ? Doom3ContentFlags.PlayerClip : Doom3ContentFlags.Solid);

        var model = Assert.Single(models);
        Assert.Equal("worldMap", model.Name);
        var polygon = Assert.Single(model.Polygons);
        Assert.Equal(new Vector3(0, 0, 16), polygon.Points[0]);
        Assert.Equal(new Vector3(0, 16, 16), polygon.Points[3]);
        // The text stores the distance of the plane, the plane has the opposite sign.
        Assert.Equal(new Vector4(0, 0, 1, -16), polygon.Plane);
        Assert.Equal(Doom3ContentFlags.PlayerClip, polygon.Contents);

        var brush = Assert.Single(model.Brushes);
        Assert.Equal(Doom3ContentFlags.Solid | Doom3ContentFlags.Opaque, brush.Contents);
        Assert.True(brush.Contains(new Vector3(8, 8, 8)));
        Assert.False(brush.Contains(new Vector3(-1, 8, 8)));

        // The text has only the planes of the tree: the polygon and the brush straddle x = 8 and are listed on both leaves.
        Assert.Equal(3, model.Nodes.Count);
        Assert.Equal(new[] { 0 }, model.Nodes[1].Polygons);
        Assert.Equal(new[] { 0 }, model.Nodes[2].Polygons);
        Assert.Equal(new[] { 0 }, model.Nodes[2].Brushes);
        Assert.Equal(new Vector3(16, 16, 16), model.BoundsMax);

        Assert.Throws<InvalidDataException>(() => CollisionModelTextReader.ReadFile("CM \"2.00\" 1", _ => Doom3ContentFlags.Solid));
    }

    private string WriteLooseFile(string relativePath, byte[] data)
    {
        var path = Path.Combine(_dir, "base", relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, data);
        return path;
    }

    private Doom3Map ReadMapWithEntities(Doom3FileFormat format, string entities)
    {
        File.WriteAllText(Path.Combine(_dir, "test.proc"), Doom3TestBuilder.TextProc());
        File.WriteAllText(Path.Combine(_dir, "test.map"), "Version 2\n// entity 0\n{\n\"classname\" \"worldspawn\"\n}\n" + entities);
        Assert.True(format.TryReadMap(new FileSystemEntry(Path.Combine(_dir, "test.map")), out var map));
        return map;
    }

    [Fact]
    public void MapsGetTheCollisionOfTheWorldEntitiesAndPlacedModels()
    {
        var format = CreateFormat();
        WriteLooseFile("generated/maps/game/test.bcm", Doom3TestBuilder.BinaryCollisionFile(CollisionModelBytes("worldMap"), CollisionModelBytes("trigger_once_1", 0x1000, 0x1000)));
        WriteLooseFile("generated/collision/models/test/box.bcmodel", CollisionModelBytes("models/test/box.lwo"));

        var map = ReadMapWithEntities(format, @"// entity 1
{
""classname"" ""trigger_once""
""name"" ""trigger_once_1""
""origin"" ""10 20 30""
}
// entity 2
{
""classname"" ""func_static""
""name"" ""crate""
""model"" ""models/test/box.lwo""
}
// entity 3
{
""classname"" ""light""
""name"" ""light_1""
}
");
        Assert.Equal(2, map.CollisionModels.Count);
        Assert.NotNull(map.WorldCollision);
        Assert.Equal("worldMap", map.WorldCollision!.Name);
        Assert.Equal(Doom3ContentFlags.Trigger, map.CollisionModels["trigger_once_1"].Contents);

        // An entity with brushes is found by its name, an entity that places a model file by that file.
        var trigger = map.Entities.Single(e => e.Name == "trigger_once_1");
        Assert.Same(map.CollisionModels["trigger_once_1"], map.GetCollisionModel(trigger));
        var crate = map.Entities.Single(e => e.Name == "crate");
        var boxCollision = Assert.Single(map.ModelCollisionModels).Value;
        Assert.Same(boxCollision, map.GetCollisionModel(crate));
        Assert.Null(map.GetCollisionModel(map.Entities.Single(e => e.Name == "light_1")));
    }

    [Fact]
    public void MapsWithoutCollisionFilesOrWithReadingSwitchedOffHaveNone()
    {
        var format = CreateFormat();
        var map = ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));
        Assert.Empty(map.CollisionModels);
        Assert.Null(map.WorldCollision);

        WriteLooseFile("generated/maps/game/test.bcm", Doom3TestBuilder.BinaryCollisionFile(CollisionModelBytes("worldMap")));
        var off = new Doom3ReadOptions { ReadCollision = false };
        off.GameDirectories.Add(_dir);
        Assert.Empty(ReadMap(new Doom3FileFormat(off), "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc())).CollisionModels);

        // A damaged file is ignored, the map still loads.
        WriteLooseFile("generated/maps/game/test.bcm", new byte[] { 0, 0, 0, 5, 1, 2, 3 });
        Assert.Empty(ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc())).CollisionModels);
    }

    [Fact]
    public void ReadsTheTextCollisionFileOfTheOriginalGame()
    {
        var format = CreateFormat();
        WriteLooseFile("maps/game/test.cm", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextCollisionFile("worldMap", "textures/common/clip", "solid")));

        var map = ReadMap(format, "test.proc", System.Text.Encoding.ASCII.GetBytes(Doom3TestBuilder.TextProc()));
        var polygon = Assert.Single(map.WorldCollision!.Polygons);
        // The contents of the polygon come from the material declaration.
        Assert.Equal(Doom3ContentFlags.MonsterClip | Doom3ContentFlags.PlayerClip, polygon.Contents);
    }

    [Fact]
    public void CanAddTheCollisionPolygonsToTheScene()
    {
        var options = new Doom3ReadOptions { IncludeCollisionGeometry = true };
        options.GameDirectories.Add(WriteGameFolder());
        WriteLooseFile("generated/maps/game/test.bcm", Doom3TestBuilder.BinaryCollisionFile(CollisionModelBytes("worldMap", 0x8, 0x8), CollisionModelBytes("trigger_once_1", 0x1000, 0x1000)));
        var format = new Doom3FileFormat(options);

        var map = ReadMapWithEntities(format, @"// entity 1
{
""classname"" ""trigger_once""
""name"" ""trigger_once_1""
""origin"" ""10 20 30""
}
");
        var collision = Assert.Single(map.Scene.Children, c => c.Name == "collision");
        Assert.Equal(new[] { "worldMap", "trigger_once_1" }, collision.Children.Select(c => c.Name));
        var world = collision.Children[0].Mesh!;
        Assert.Equal("collision_playerclip", world.Materials[0].Name);
        Assert.Equal("collision_trigger", collision.Children[1].Mesh!.Materials[0].Name);
        Assert.Equal(new Vector3(10, 20, 30), collision.Children[1].Transform.ToMatrix().Translation);
        Assert.Equal(6, ((UnifiedIndexedMesh)world.Mesh).Indices.Count); // a quad is two triangles

        // Off by default: the scene has only the rooms.
        var plain = ReadMapWithEntities(CreateFormat(), string.Empty);
        Assert.DoesNotContain(plain.Scene.Children, c => c.Name == "collision");
    }
}

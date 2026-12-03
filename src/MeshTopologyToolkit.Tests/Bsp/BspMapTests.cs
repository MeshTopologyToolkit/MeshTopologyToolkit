using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using System.Numerics;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Bsp;

/// <summary>The map level of the BSP reader: entities, brush models, triggers, surface flags, fullbright and animated textures.</summary>
public class BspMapTests : IDisposable
{
    private const string DoorsAndTriggers =
        "{\n\"classname\" \"worldspawn\"\n\"sky\" \"duske\"\n}\n" +
        "{\n\"classname\" \"info_player_start\"\n\"origin\" \"-64 128 224\"\n\"angle\" \"90\"\n}\n" +
        "{\n\"classname\" \"trigger_once\"\n\"model\" \"*1\"\n\"target\" \"door1\"\n}\n" +
        "{\n\"classname\" \"func_door\"\n\"model\" \"*2\"\n\"targetname\" \"door1\"\n\"angle\" \"-2\"\n\"speed\" \"40\"\n\"origin\" \"8 16 32\"\n}\n";

    private readonly string _gameDir = Path.Combine(Path.GetTempPath(), "mtt_bspmap_" + Guid.NewGuid().ToString("N"));

    public BspMapTests()
    {
        Directory.CreateDirectory(Path.Combine(_gameDir, "gfx"));
        File.WriteAllBytes(Path.Combine(_gameDir, "gfx", "palette.lmp"), BspTestBuilder.QuakePalette());
    }

    public void Dispose() => Directory.Delete(_gameDir, true);

    private BspReadOptions Options(Action<BspReadOptions>? configure = null)
    {
        var options = new BspReadOptions();
        options.GameDirectories.Add(_gameDir);
        configure?.Invoke(options);
        return options;
    }

    private BspMap ReadMap(BspTestBuilder builder, Action<BspReadOptions>? configure = null)
    {
        Assert.True(new BspFileFormat(Options(configure)).TryReadMap(new InMemoryFileSystemEntry("test.bsp", builder.Build()), out var map));
        return map;
    }

    private static Color32[] DecodePng(Texture texture)
    {
        Assert.True(new StbImageFormat().TryRead(texture.FileSystemEntry!, out var image));
        return image[0].GetPixels().ToArray();
    }

    [Fact]
    public void ParsesEntities()
    {
        var entities = BspEntity.Parse(DoorsAndTriggers);

        Assert.Equal(4, entities.Count);
        Assert.Equal("worldspawn", entities[0].ClassName);
        Assert.Null(entities[0].ModelIndex);

        var start = entities[1];
        Assert.Equal(new Vector3(-64, 128, 224), start.Origin);
        Assert.Equal(90f, start.Angle);
        Assert.Equal(0, start.SpawnFlags);

        var door = entities[3];
        Assert.Equal(2, door.ModelIndex);
        Assert.Equal(-2f, door.Angle);
        Assert.Equal("door1", door.GetString("TargetName")); // keys are case-insensitive
        Assert.True(door.TryGetFloat("speed", out var speed));
        Assert.Equal(40f, speed);
        Assert.False(door.TryGetInt("lip", out _));
        Assert.Null(door.GetString("lip"));
    }

    [Fact]
    public void ReadsNumbersTheWayQuakeToolsWriteThem()
    {
        var entity = Assert.Single(BspEntity.Parse("{\"classname\" \"func_door\" \"spawnflags\" \"256\" \"wait\" \"-1\" \"lip\" \"4.0\" \"model\" \"*x\"}"));

        Assert.Equal(256, entity.SpawnFlags);
        Assert.True(entity.TryGetInt("wait", out var wait));
        Assert.Equal(-1, wait);
        Assert.True(entity.TryGetInt("lip", out var lip)); // written as a float
        Assert.Equal(4, lip);
        Assert.Null(entity.ModelIndex); // "*x" is not a model number
    }

    [Fact]
    public void TryReadMapGivesTheSameContentAsTryRead()
    {
        var builder = new BspTestBuilder { ModelCount = 3, Entities = DoorsAndTriggers };
        var options = Options();

        Assert.True(new BspFileFormat(options).TryRead(new InMemoryFileSystemEntry("test.bsp", builder.Build()), out var content));
        Assert.True(new BspFileFormat(options).TryReadMap(new InMemoryFileSystemEntry("test.bsp", builder.Build()), out var map));

        Assert.Equal(content.Meshes.Count, map.Content.Meshes.Count);
        Assert.Equal(content.Materials.Count, map.Content.Materials.Count);
        Assert.Equal(content.Textures.Count, map.Content.Textures.Count);
        Assert.Equal(content.Scenes[0].Children.Count, map.Content.Scenes[0].Children.Count);
        Assert.Equal(content.Scenes[0].Children.Select(n => n.Name), map.Content.Scenes[0].Children.Select(n => n.Name));
        Assert.NotNull(map.Content.FileToGltfTransform);
        Assert.Equal(map.Content.FileToGltfTransform, map.Transform);
    }

    [Fact]
    public void ReportsEntitiesModelsAndTheSkyBox()
    {
        var map = ReadMap(new BspTestBuilder { ModelCount = 3, Entities = DoorsAndTriggers });

        Assert.Equal(4, map.Entities.Count);
        Assert.Equal("worldspawn", map.Entities[0].ClassName);
        Assert.Equal("duske", map.SkyName);

        Assert.Equal(3, map.Models.Count);
        Assert.Equal(new[] { 0, 1, 2 }, map.Models.Select(m => m.Index));
        Assert.Equal(new Vector3(64, 64, 0), map.Models[0].Max); // the bounds the test builder writes
        Assert.Equal(0, map.Models[0].FirstFace);
        Assert.Equal(1, map.Models[0].FaceCount);
    }

    [Fact]
    public void WithoutASkyKeyThereIsNoSkyName()
        => Assert.Null(ReadMap(new BspTestBuilder()).SkyName);

    [Fact]
    public void TriggersAreSkippedByDefaultAndIncludedOnRequest()
    {
        var builder = new BspTestBuilder { ModelCount = 3, Entities = DoorsAndTriggers };

        var plain = ReadMap(builder);
        Assert.Equal(new[] { "world", "func_door_2" }, plain.Content.Scenes[0].Children.Select(n => n.Name));

        var withTriggers = ReadMap(builder, o => o.IncludeTriggers = true);
        Assert.Equal(new[] { "world", "trigger_once_1", "func_door_2" }, withTriggers.Content.Scenes[0].Children.Select(n => n.Name));
        Assert.Equal(3, withTriggers.Content.Meshes.Count);
    }

    [Fact]
    public void BrushEntitiesKeepTheirOriginOnTheNode()
    {
        var map = ReadMap(new BspTestBuilder { ModelCount = 3, Entities = DoorsAndTriggers });

        var door = map.Content.Scenes[0].Children.Single(n => n.Name == "func_door_2");
        Assert.Equal(new Vector3(8, 16, 32), Assert.IsType<TRSTransform>(door.Transform).Translation);
    }

    [Theory]
    [InlineData("sky1", BspSurfaceFlags.Sky)]
    [InlineData("*water1", BspSurfaceFlags.Liquid)]
    [InlineData("*lava1", BspSurfaceFlags.Liquid)]
    [InlineData("*teleport", BspSurfaceFlags.Liquid | BspSurfaceFlags.Teleport)]
    [InlineData("trigger", BspSurfaceFlags.Trigger)]
    [InlineData("wall", BspSurfaceFlags.None)]
    public void MaterialsKnowWhatTheyAre(string texture, BspSurfaceFlags expected)
    {
        var map = ReadMap(new BspTestBuilder { TextureName = texture }, o => o.IncludeSky = true);

        var material = Assert.Single(map.Content.Materials);
        Assert.Equal(texture, material.Name);
        Assert.Equal(expected, map.GetFlags(texture));
    }

    [Fact]
    public void SkyFacesAreNotInTheMeshUnlessAsked()
    {
        var skipped = ReadMap(new BspTestBuilder { TextureName = "sky1" });
        Assert.Empty(skipped.Content.Meshes);
        Assert.Equal(BspSurfaceFlags.None, skipped.GetFlags("sky1"));

        var included = ReadMap(new BspTestBuilder { TextureName = "sky1" }, o => o.IncludeSky = true);
        Assert.Single(included.Content.Meshes);
    }

    [Fact]
    public void FullbrightPixelsBecomeAnEmissiveTexture()
    {
        // Palette index 230 is a fullbright colour; everything else of this texture uses index 5.
        var map = ReadMap(new BspTestBuilder { TextureName = "lamp", FirstColumnIndex = 230 }, o => o.ExtractFullbright = true);

        var material = Assert.Single(map.Content.Materials);
        Assert.True(material.TextureParams.TryGetValue(MaterialParam.Emissive, out var emissive));
        Assert.Equal("lamp_fb.png", emissive.FileSystemEntry!.Name);
        Assert.Equal(Vector4.One, material.Vector4Params[MaterialParam.Emissive]);
        Assert.Equal(BspSurfaceFlags.Fullbright, map.GetFlags("lamp"));
        Assert.Contains(emissive, map.Content.Textures);

        var pixels = DecodePng(emissive);
        Assert.Equal(16 * 16, pixels.Length);
        Assert.Equal(new Color32(230, 255 - 230, 7, 255), pixels[0]); // the first column, from the palette
        Assert.Equal(new Color32(0, 0, 0, 255), pixels[1]);            // the rest is black
    }

    [Fact]
    public void FullbrightIsOffByDefaultAndAbsentWithoutSuchPixels()
    {
        var offByDefault = ReadMap(new BspTestBuilder { TextureName = "lamp", FirstColumnIndex = 230 });
        Assert.DoesNotContain(MaterialParam.Emissive, Assert.Single(offByDefault.Content.Materials).TextureParams.Keys);
        Assert.Equal(BspSurfaceFlags.None, offByDefault.GetFlags("lamp"));

        var plain = ReadMap(new BspTestBuilder { TextureName = "wall" }, o => o.ExtractFullbright = true);
        Assert.DoesNotContain(MaterialParam.Emissive, Assert.Single(plain.Content.Materials).TextureParams.Keys);
    }

    [Fact]
    public void TheCutOutColourIsNotFullbright()
    {
        // Index 255 of a "{" texture is transparent, not bright.
        var map = ReadMap(new BspTestBuilder { TextureName = "{fence", FirstColumnIndex = 255 }, o => o.ExtractFullbright = true);

        Assert.DoesNotContain(MaterialParam.Emissive, Assert.Single(map.Content.Materials).TextureParams.Keys);
    }

    [Theory]
    [InlineData("+0butn", "butn", true)]
    [InlineData("+3butn", "butn", true)]
    [InlineData("+abutn", "butn", false)]
    public void AnimatedTexturesAreGrouped(string texture, string baseName, bool primary)
    {
        var map = ReadMap(new BspTestBuilder { TextureName = texture });

        var animation = Assert.Single(map.TextureAnimations);
        Assert.Equal(baseName, animation.BaseName);
        Assert.Equal(primary ? new[] { texture } : Array.Empty<string>(), animation.Frames);
        Assert.Equal(primary ? Array.Empty<string>() : new[] { texture }, animation.AlternateFrames);
        Assert.Equal(BspSurfaceFlags.Animated, map.GetFlags(texture));
    }

    [Fact]
    public void PlainTexturesAreNotAnimations()
        => Assert.Empty(ReadMap(new BspTestBuilder { TextureName = "wall" }).TextureAnimations);
}

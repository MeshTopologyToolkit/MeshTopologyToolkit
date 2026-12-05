using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using MeshTopologyToolkit.Gltf;
using System.Numerics;
using System.Text;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Models;

/// <summary>Writes a small Quake MDL: 4 vertices (v1 on the seam), a front and a back facing triangle, two skins (the second a group), and the frames stand1, stand2 and a group of run1, run2.</summary>
internal static class QuakeMdlTestBuilder
{
    public const int SkinWidth = 4, SkinHeight = 2;
    public static readonly byte[] Skin0 = { 1, 2, 3, 4, 230, 6, 7, 255 };

    public static byte[] Build(int version = 6)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        w.Write(Encoding.ASCII.GetBytes("IDPO"));
        w.Write(version);
        foreach (var f in new[] { 0.5f, 0.5f, 0.5f, 10f, 20f, 30f, 5f, 1f, 2f, 3f }) w.Write(f); // scale, translate, radius, eye
        w.Write(2); w.Write(SkinWidth); w.Write(SkinHeight); // skins
        w.Write(4); w.Write(2); w.Write(3); // verts, tris, frames
        w.Write(0); w.Write(0); w.Write(0f); // synctype, flags, size

        w.Write(0); w.Write(Skin0); // skin 0
        w.Write(1); w.Write(2); w.Write(0.1f); w.Write(0.2f); // skin 1: group of two images
        w.Write(Enumerable.Repeat((byte)9, 8).ToArray());
        w.Write(Enumerable.Repeat((byte)10, 8).ToArray());

        foreach (var (onSeam, s, t) in new[] { (0, 0, 0), (1, 2, 0), (0, 1, 1), (0, 3, 1) })
        {
            w.Write(onSeam); w.Write(s); w.Write(t);
        }
        foreach (var (front, a, b, c) in new[] { (1, 0, 1, 2), (0, 1, 2, 3) })
        {
            w.Write(front); w.Write(a); w.Write(b); w.Write(c);
        }

        void Frame(string name, int dx, int dz)
        {
            w.Write(new byte[8]); // bounding box
            var n = new byte[16];
            Encoding.ASCII.GetBytes(name).CopyTo(n, 0);
            w.Write(n);
            foreach (var (x, y) in new[] { (0, 0), (2, 0), (0, 2), (2, 2) })
                w.Write(new byte[] { (byte)(x + dx), (byte)y, (byte)dz, 0 });
        }

        w.Write(0); Frame("stand1", 0, 0);
        w.Write(0); Frame("stand2", 0, 4);
        w.Write(1); w.Write(2); w.Write(new byte[8]); w.Write(0.2f); w.Write(0.5f); // group of two frames, ending at 0.2 s and 0.5 s
        Frame("run1", 2, 0);
        Frame("run2", 0, 8);
        return ms.ToArray();
    }

    /// <summary>Writes the model to progs/ and a palette to gfx/ of a new folder, and returns the model's path.</summary>
    public static string WriteToFolder(string folder, byte[] mdl, bool palette)
    {
        Directory.CreateDirectory(Path.Combine(folder, "progs"));
        var path = Path.Combine(folder, "progs", "test.mdl");
        File.WriteAllBytes(path, mdl);
        if (palette)
        {
            Directory.CreateDirectory(Path.Combine(folder, "gfx"));
            File.WriteAllBytes(Path.Combine(folder, "gfx", "palette.lmp"), Palette());
        }
        return path;
    }

    public static byte[] Palette()
    {
        var p = new byte[768];
        for (int i = 0; i < 256; i++) { p[i * 3] = (byte)i; p[i * 3 + 1] = (byte)(255 - i); p[i * 3 + 2] = (byte)(i / 2); }
        return p;
    }
}

public class QuakeMdlTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mtt-quake-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private GameModel Read(Action<GameModelReadOptions>? configure = null, bool palette = true, byte[]? mdl = null)
    {
        var path = QuakeMdlTestBuilder.WriteToFolder(_folder, mdl ?? QuakeMdlTestBuilder.Build(), palette);
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        Assert.True(new GameModelFileFormat(options).TryReadModel(new FileSystemEntry(path), out var model));
        return model;
    }

    private static UnifiedIndexedMesh MeshOf(GameModel model) => Assert.IsType<UnifiedIndexedMesh>(Assert.Single(model.Content.Meshes));

    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} against {actual}");

    [Fact]
    public void PositionsUseScaleAndTranslate()
    {
        var model = Read();
        Assert.Equal("Quake", model.Format);
        var mesh = MeshOf(model);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        AssertNear(new Vector3(10, 20, 30), p[0]);
        AssertNear(new Vector3(11, 20, 30), p[1]);
        AssertNear(new Vector3(10, 21, 30), p[2]);
        AssertNear(new Vector3(1, 2, 3), model.EyePosition);
    }

    [Fact]
    public void SeamVertexOfBackFacingTriangleIsSplitAndShifted()
    {
        var mesh = MeshOf(Read());
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv));
        Assert.Equal(5, p.Count); // 4 vertices, the seam vertex twice
        Assert.Equal(p[1], p[3]);
        Assert.Equal((2 + 0.5f) / 4, uv[1].X, 1e-6f);
        Assert.Equal((2 + 2 + 0.5f) / 4, uv[3].X, 1e-6f); // shifted by half the skin width
        Assert.Equal((0 + 0.5f) / 2, uv[1].Y, 1e-6f);
    }

    [Fact]
    public void WindingIsReversedAndNormalsFollowIt()
    {
        var mesh = MeshOf(Read());
        Assert.Equal(new[] { 0, 2, 1, 3, 4, 2 }, mesh.Indices.ToArray());
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Normal, out var n));
        // The test triangle (0, 1, 2) is counter clockwise seen from +Z in the file, so reversed it faces -Z.
        AssertNear(-Vector3.UnitZ, n[0]);
    }

    [Fact]
    public void FramesAfterTheFirstBecomeMorphTargets()
    {
        var mesh = MeshOf(Read());
        Assert.Equal(new[] { "stand2", "run1", "run2" }, mesh.MorphTargets.Select(t => t.Name).ToArray());
        var stand2 = mesh.MorphTargets[0].PositionDeltas!;
        AssertNear(new Vector3(0, 0, 2), stand2[0]); // 4 * 0.5
        AssertNear(new Vector3(1, 0, 0), mesh.MorphTargets[1].PositionDeltas![0]);
        AssertNear(new Vector3(0, 0, 4), mesh.MorphTargets[2].PositionDeltas![4]);
        Assert.NotNull(mesh.MorphTargets[0].NormalDeltas);
    }

    [Fact]
    public void ClipsFollowTheFrameNames()
    {
        var model = Read();
        Assert.Equal(new[] { "stand", "run" }, model.Sequences.Select(s => s.Name).ToArray());
        Assert.Equal(new[] { 2, 2 }, model.Sequences.Select(s => s.FrameCount).ToArray());
        Assert.All(model.Sequences, s => Assert.Equal(10f, s.Fps));
        Assert.Equal(new[] { "stand", "run" }, model.Content.Animations.Select(a => a.Name).ToArray());

        var stand = Assert.Single(model.Content.Animations[0].Tracks).MorphWeights!;
        Assert.Equal(new[] { 0f, 0.1f }, stand.Keys.Select(k => k.Time).ToArray());
        Assert.Equal(new[] { 0f, 0f, 0f }, stand.Keys[0].Weights);
        Assert.Equal(new[] { 1f, 0f, 0f }, stand.Keys[1].Weights);

        // The frames of a group last as long as the group says.
        var run = Assert.Single(model.Content.Animations[1].Tracks).MorphWeights!;
        Assert.Equal(new[] { 0f, 0.2f }, run.Keys.Select(k => k.Time).ToArray());
        Assert.Equal(new[] { 0f, 1f, 0f }, run.Keys[0].Weights);
        Assert.Equal(new[] { 0f, 0f, 1f }, run.Keys[1].Weights);
    }

    [Fact]
    public void ClipHalfwayBetweenFramesIsHalfwayBetweenPositions()
    {
        var model = Read();
        var mesh = MeshOf(model);
        var stand = model.Content.Animations[0].Tracks[0].MorphWeights!;
        var weights = new float[3];
        stand.Evaluate(0.05f, weights);

        var positions = new Vector3[5];
        MorphBlender.Blend(mesh, weights, positions, Span<Vector3>.Empty);
        AssertNear(new Vector3(10, 20, 31), positions[0]);
    }

    [Fact]
    public void NoAnimationsWithoutTheOption()
    {
        var model = Read(o => o.IncludeAnimations = false);
        Assert.Empty(model.Content.Animations);
        Assert.Equal(2, model.Sequences.Count);
        Assert.All(model.Sequences, s => Assert.Null(s.AnimationName));
        Assert.Equal(3, MeshOf(model).MorphTargets.Count);
    }

    [Fact]
    public void TheFrameRateOptionSetsTheKeyTimes()
    {
        var model = Read(o => o.QuakeFrameRate = 20);
        Assert.Equal(0.05f, model.Content.Animations[0].Tracks[0].MorphWeights!.Keys[1].Time, 1e-6f);
    }

    private static byte[] TextureBytes(GameModel model, string param)
    {
        var material = Assert.Single(model.Content.Materials);
        using var stream = material.TextureParams[param].FileSystemEntry!.OpenRead()!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    private static byte[] ExpectedPng(byte[] indices, byte[]? palette)
    {
        var pixels = indices.Select(i => palette != null ? new Color32(palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2], 255) : new Color32(i, i, i, 255)).ToArray();
        return MiptexDecoder.EncodePng(QuakeMdlTestBuilder.SkinWidth, QuakeMdlTestBuilder.SkinHeight, pixels);
    }

    [Fact]
    public void SkinIsDecodedWithThePalette()
    {
        var model = Read();
        Assert.Equal(2, model.SkinFamilies);
        Assert.Equal(ExpectedPng(QuakeMdlTestBuilder.Skin0, QuakeMdlTestBuilder.Palette()), TextureBytes(model, MaterialParam.BaseColor));
    }

    [Fact]
    public void SkinWithoutPaletteIsGrey()
    {
        var model = Read(palette: false);
        Assert.Equal(ExpectedPng(QuakeMdlTestBuilder.Skin0, null), TextureBytes(model, MaterialParam.BaseColor));
    }

    [Fact]
    public void SkinGroupUsesItsFirstImageAndSkinOptionPicksIt()
    {
        var model = Read(o => o.Skin = 1);
        Assert.Equal(ExpectedPng(Enumerable.Repeat((byte)9, 8).ToArray(), QuakeMdlTestBuilder.Palette()), TextureBytes(model, MaterialParam.BaseColor));
        // Out of range falls back to the first skin.
        var fallback = Read(o => o.Skin = 7);
        Assert.Equal(ExpectedPng(QuakeMdlTestBuilder.Skin0, QuakeMdlTestBuilder.Palette()), TextureBytes(fallback, MaterialParam.BaseColor));
    }

    [Fact]
    public void FullbrightTextureOnlyWithTheOption()
    {
        Assert.DoesNotContain(MaterialParam.Emissive, Assert.Single(Read().Content.Materials).TextureParams.Keys);

        var model = Read(o => o.ExtractFullbright = true);
        var palette = QuakeMdlTestBuilder.Palette();
        var expected = QuakeMdlTestBuilder.Skin0.Select(i => i >= 224 && i < 255 ? new Color32(palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2], 255) : new Color32(0, 0, 0, 255)).ToArray();
        Assert.Equal(MiptexDecoder.EncodePng(QuakeMdlTestBuilder.SkinWidth, QuakeMdlTestBuilder.SkinHeight, expected), TextureBytes(model, MaterialParam.Emissive));
    }

    [Fact]
    public void OtherVersionsAndBrokenFilesAreRejected()
    {
        var format = new GameModelFileFormat();
        var path = QuakeMdlTestBuilder.WriteToFolder(_folder, QuakeMdlTestBuilder.Build(version: 3), palette: false);
        Assert.False(format.TryRead(new FileSystemEntry(path), out _));

        var good = QuakeMdlTestBuilder.Build();
        foreach (var length in new[] { 0, 3, 40, 84, 100, good.Length - 1 })
        {
            File.WriteAllBytes(path, good.Take(length).ToArray());
            Assert.False(format.TryRead(new FileSystemEntry(path), out _), $"length {length}");
        }

        // A triangle that refers to a vertex that is not there.
        var bad = (byte[])good.Clone();
        var triangle = 84 + (4 + 8) + (4 + 4 + 8 + 16) + 4 * 12 + 4; // header, skins, texture coordinates, then past the first triangle's facesfront
        BitConverter.GetBytes(99).CopyTo(bad, triangle);
        File.WriteAllBytes(path, bad);
        Assert.False(format.TryRead(new FileSystemEntry(path), out _));
    }

    [Fact]
    public void GltfRoundTripKeepsTargetsAndClips()
    {
        var model = Read();
        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "test.glb"), model.Content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("test.glb", stream!.ToArray()), out var restored));

        var mesh = restored.Meshes[0].AsUnified();
        Assert.Equal(new[] { "stand2", "run1", "run2" }, mesh.MorphTargets.Select(t => t.Name).ToArray());
        Assert.Equal(2, restored.Animations.Count);
        Assert.All(restored.Animations, a => Assert.NotNull(Assert.Single(a.Tracks).MorphWeights));
    }
}

/// <summary>Checks the Quake reader against an installed Quake. Every test passes without doing anything when the game is not installed.</summary>
public class QuakeRealDataTests
{
    private static readonly string PakPath = Path.Combine(Environment.GetEnvironmentVariable("MTT_QUAKE_DIR") ?? @"C:\Program Files (x86)\Steam\steamapps\common\Quake", "Id1", "PAK0.PAK");
    private readonly ITestOutputHelper _output;

    public QuakeRealDataTests(ITestOutputHelper output) => _output = output;

    private static IArchive? OpenPak() => File.Exists(PakPath) ? PakArchive.Open(PakPath) : null;

    private static GameModel Read(IArchive pak, string name)
    {
        Assert.True(new GameModelFileFormat().TryReadModel(new ArchiveFileSystemEntry(pak, name), out var model), name);
        return model;
    }

    [Theory]
    [InlineData("progs/soldier.mdl")]
    [InlineData("progs/player.mdl")]
    [InlineData("progs/dog.mdl")]
    [InlineData("progs/shambler.mdl")]
    public void ReadsCharacterModels(string name)
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, name);
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(model.Content.Meshes));

        Assert.True(mesh.MorphTargets.Count > 10);
        Assert.True(model.Sequences.Count > 3);
        Assert.Equal(model.Sequences.Count, model.Content.Animations.Count);
        var material = Assert.Single(model.Content.Materials);
        Assert.Contains(MaterialParam.BaseColor, material.TextureParams.Keys);
        Assert.Equal(mesh.MorphTargets.Count, model.Content.Animations[0].Tracks[0].MorphWeights!.WeightCount);

        // The sign of the enclosed volume says whether the triangles wind counter clockwise (outward facing).
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        double volume = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
            volume += Vector3.Dot(p[mesh.Indices[i]], Vector3.Cross(p[mesh.Indices[i + 1]], p[mesh.Indices[i + 2]])) / 6.0;
        Assert.True(volume > 0, $"{name}: volume {volume}");

        _output.WriteLine($"{name}: {p.Count} vertices, {mesh.Indices.Count / 3} triangles, {mesh.MorphTargets.Count} frames, clips: {string.Join(", ", model.Sequences.Select(s => s.Name + "(" + s.FrameCount + ")"))}");
    }

    [Fact]
    public void ReadsEveryModelOfThePak()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        int count = 0;
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)))
        {
            Read(pak, entry.FullName);
            count++;
        }
        Assert.True(count > 50, $"{count} models");
    }

    [Fact]
    public void SomeModelsHaveFullbrightPixels()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var options = new GameModelReadOptions { ExtractFullbright = true };
        var emissive = new List<string>();
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.True(new GameModelFileFormat(options).TryReadModel(new ArchiveFileSystemEntry(pak, entry.FullName), out var model), entry.FullName);
            if (model.Content.Materials.Any(m => m.TextureParams.ContainsKey(MaterialParam.Emissive)))
                emissive.Add(entry.FullName);
        }
        _output.WriteLine("Fullbright: " + string.Join(", ", emissive));
        Assert.NotEmpty(emissive);
    }

    [Fact]
    public void ExportedGltfKeepsTheFrames()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, "progs/soldier.mdl");
        var targets = ((UnifiedIndexedMesh)model.Content.Meshes[0]).MorphTargets.Count;

        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "soldier.glb"), model.Content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("soldier.glb", stream!.ToArray()), out var restored));
        Assert.Equal(targets, restored.Meshes[0].AsUnified().MorphTargets.Count);
        Assert.Equal(model.Content.Animations.Count, restored.Animations.Count);
    }
}

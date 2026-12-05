using MeshTopologyToolkit.Archives;
using MeshTopologyToolkit.Bsp;
using MeshTopologyToolkit.Gltf;
using System.Numerics;
using System.Text;
using Xunit.Abstractions;

namespace MeshTopologyToolkit.Tests.Models;

/// <summary>Writes a small PCX image (8 bit, one plane, run length encoded).</summary>
internal static class PcxTestBuilder
{
    public static byte[] Build(int width, int height, byte[] indices, int bytesPerLine, byte[]? palette)
    {
        var ms = new MemoryStream();
        var header = new byte[128];
        header[0] = 0x0A; header[1] = 5; header[2] = 1; header[3] = 8;
        BitConverter.GetBytes((ushort)(width - 1)).CopyTo(header, 8);
        BitConverter.GetBytes((ushort)(height - 1)).CopyTo(header, 10);
        header[65] = 1;
        BitConverter.GetBytes((ushort)bytesPerLine).CopyTo(header, 66);
        ms.Write(header);
        for (int y = 0; y < height; ++y)
        {
            var row = new byte[bytesPerLine];
            Array.Copy(indices, y * width, row, 0, width);
            for (int x = 0; x < bytesPerLine;)
            {
                int run = 1;
                while (x + run < bytesPerLine && row[x + run] == row[x] && run < 63) ++run;
                if (run > 1 || row[x] >= 0xC0) ms.WriteByte((byte)(0xC0 | run));
                ms.WriteByte(row[x]);
                x += run;
            }
        }
        if (palette != null)
        {
            ms.WriteByte(0x0C);
            ms.Write(palette);
        }
        return ms.ToArray();
    }
}

/// <summary>Writes a small MD2: 4 positions, 5 texture coordinates (position 1 is used with two of them), two triangles, frames stand01, stand02 and run1.</summary>
internal static class Md2TestBuilder
{
    public const string SkinPath = "models/test/skin.pcx";

    public static byte[] Build(int version = 8, string skin = SkinPath)
    {
        var ms = new MemoryStream();
        var w = new BinaryWriter(ms);
        const int skinSize = 64, frameSize = 40 + 4 * 4;
        int ofsSkins = 68, ofsSt = ofsSkins + skinSize, ofsTris = ofsSt + 5 * 4, ofsFrames = ofsTris + 2 * 12, ofsEnd = ofsFrames + 3 * frameSize;
        w.Write(Encoding.ASCII.GetBytes("IDP2"));
        foreach (var i in new[] { version, 8, 4, frameSize, 1, 4, 5, 2, 0, 3, ofsSkins, ofsSt, ofsTris, ofsFrames, ofsEnd, ofsEnd }) w.Write(i);

        var name = new byte[skinSize];
        Encoding.ASCII.GetBytes(skin).CopyTo(name, 0);
        w.Write(name);
        foreach (var (s, t) in new[] { (0, 0), (8, 0), (0, 4), (8, 4), (4, 2) }) { w.Write((short)s); w.Write((short)t); }
        foreach (var (a, b, c, sa, sb, sc) in new[] { (0, 1, 2, 0, 1, 2), (1, 2, 3, 4, 2, 3) })
            foreach (var v in new[] { a, b, c, sa, sb, sc }) w.Write((short)v);

        void Frame(string frameName, Vector3 scale, Vector3 translate, params (int x, int y, int z)[] vertices)
        {
            foreach (var f in new[] { scale.X, scale.Y, scale.Z, translate.X, translate.Y, translate.Z }) w.Write(f);
            var n = new byte[16];
            Encoding.ASCII.GetBytes(frameName).CopyTo(n, 0);
            w.Write(n);
            foreach (var (x, y, z) in vertices) w.Write(new byte[] { (byte)x, (byte)y, (byte)z, 0 });
        }

        Frame("stand01", new Vector3(0.5f), new Vector3(10, 20, 30), (0, 0, 0), (2, 0, 0), (0, 2, 0), (2, 2, 0));
        Frame("stand02", new Vector3(0.5f), new Vector3(10, 20, 30), (0, 0, 4), (2, 0, 4), (0, 2, 4), (2, 2, 4));
        Frame("run1", Vector3.One, Vector3.Zero, (1, 2, 3), (3, 2, 3), (1, 4, 3), (3, 4, 3));
        return ms.ToArray();
    }
}

public class PcxImageTests
{
    private static readonly byte[] Indices = { 1, 1, 1, 193, 2, 3 };

    [Fact]
    public void DecodesRunsLiteralsAndPaddedLines()
    {
        var palette = QuakeMdlTestBuilder.Palette();
        var pcx = PcxTestBuilder.Build(3, 2, Indices, 4, palette);
        Assert.True(PcxImage.TryDecode(pcx, null, out var w, out var h, out var pixels));
        Assert.Equal((3, 2), (w, h));
        var expected = Indices.Select(i => new Color32(palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2], 255)).ToArray();
        Assert.Equal(expected, pixels);
    }

    [Fact]
    public void FallsBackToTheGivenPaletteThenToGrey()
    {
        var palette = QuakeMdlTestBuilder.Palette();
        var pcx = PcxTestBuilder.Build(3, 2, Indices, 4, null);
        Assert.True(PcxImage.TryDecode(pcx, palette, out _, out _, out var withFallback));
        Assert.Equal(new Color32(palette[3], palette[4], palette[5], 255), withFallback[0]);

        Assert.True(PcxImage.TryDecode(pcx, null, out _, out _, out var grey));
        Assert.Equal(new Color32(193, 193, 193, 255), grey[3]);
    }

    [Fact]
    public void RejectsBrokenFiles()
    {
        var pcx = PcxTestBuilder.Build(3, 2, Indices, 4, QuakeMdlTestBuilder.Palette());
        Assert.False(PcxImage.TryDecode(new byte[10], null, out _, out _, out _));
        Assert.False(PcxImage.TryDecode(pcx.Take(130).ToArray(), null, out _, out _, out _));
        var notPcx = (byte[])pcx.Clone();
        notPcx[0] = 0;
        Assert.False(PcxImage.TryDecode(notPcx, null, out _, out _, out _));
        var rgb = (byte[])pcx.Clone();
        rgb[65] = 3;
        Assert.False(PcxImage.TryDecode(rgb, null, out _, out _, out _));
    }
}

public class Md2Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "mtt-md2-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static readonly byte[] SkinIndices = { 1, 2, 3, 4 };

    private string WriteModel(byte[]? mdl = null, bool skin = true, string skinFolder = "models/test", string modelFolder = "models/test")
    {
        var modelDir = Path.Combine(_folder, modelFolder);
        Directory.CreateDirectory(modelDir);
        var path = Path.Combine(modelDir, "tris.md2");
        File.WriteAllBytes(path, mdl ?? Md2TestBuilder.Build());
        if (skin)
        {
            var skinDir = Path.Combine(_folder, skinFolder);
            Directory.CreateDirectory(skinDir);
            File.WriteAllBytes(Path.Combine(skinDir, "skin.pcx"), PcxTestBuilder.Build(2, 2, SkinIndices, 2, QuakeMdlTestBuilder.Palette()));
        }
        return path;
    }

    private GameModel Read(Action<GameModelReadOptions>? configure = null, string? path = null)
    {
        var options = new GameModelReadOptions();
        configure?.Invoke(options);
        Assert.True(new GameModelFileFormat(options).TryReadModel(new FileSystemEntry(path ?? WriteModel()), out var model));
        return model;
    }

    private static UnifiedIndexedMesh MeshOf(GameModel model) => Assert.IsType<UnifiedIndexedMesh>(Assert.Single(model.Content.Meshes));
    private static void AssertNear(Vector3 expected, Vector3 actual) => Assert.True(Vector3.Distance(expected, actual) < 1e-5f, $"{expected} against {actual}");

    private static byte[] ExpectedPng()
    {
        var palette = QuakeMdlTestBuilder.Palette();
        return MiptexDecoder.EncodePng(2, 2, SkinIndices.Select(i => new Color32(palette[i * 3], palette[i * 3 + 1], palette[i * 3 + 2], 255)).ToArray());
    }

    private static byte[] BaseColorBytes(GameModel model)
    {
        var material = Assert.Single(model.Content.Materials);
        using var stream = material.TextureParams[MaterialParam.BaseColor].FileSystemEntry!.OpenRead()!;
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }

    [Fact]
    public void ReadsGeometryOfTheFirstFrame()
    {
        var model = Read();
        Assert.Equal("Quake2", model.Format);
        var mesh = MeshOf(model);
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        Assert.True(mesh.TryGetAttribute<Vector2>(MeshAttributeKey.TexCoord, out var uv));
        Assert.Equal(5, p.Count); // position 1 is used with two texture coordinates
        AssertNear(new Vector3(10, 20, 30), p[0]);
        AssertNear(new Vector3(11, 20, 30), p[1]);
        Assert.Equal(p[1], p[3]);
        Assert.Equal(new Vector2(1f, 0f), uv[1]);
        Assert.Equal(new Vector2(0.5f, 0.5f), uv[3]);
        Assert.Equal(new[] { 0, 2, 1, 3, 4, 2 }, mesh.Indices.ToArray());
        AssertNear(-Vector3.UnitZ, ((ListMeshVertexAttribute<Vector3>)mesh.GetAttribute<Vector3>(MeshAttributeKey.Normal))[0]);
    }

    [Fact]
    public void EveryFrameHasItsOwnScaleAndTranslation()
    {
        var mesh = MeshOf(Read());
        Assert.Equal(new[] { "stand02", "run1" }, mesh.MorphTargets.Select(t => t.Name).ToArray());
        AssertNear(new Vector3(0, 0, 2), mesh.MorphTargets[0].PositionDeltas![0]);
        AssertNear(new Vector3(1, 2, 3) - new Vector3(10, 20, 30), mesh.MorphTargets[1].PositionDeltas![0]);
    }

    [Fact]
    public void ClipsFollowTheFrameNames()
    {
        var model = Read();
        Assert.Equal(new[] { "stand", "run" }, model.Sequences.Select(s => s.Name).ToArray());
        Assert.Equal(new[] { 2, 1 }, model.Sequences.Select(s => s.FrameCount).ToArray());
        var stand = model.Content.Animations[0].Tracks[0].MorphWeights!;
        Assert.Equal(new[] { 0f, 0.1f }, stand.Keys.Select(k => k.Time).ToArray());
        Assert.Equal(new[] { 1f, 0f }, stand.Keys[1].Weights);
        Assert.Equal(new[] { 0f, 1f }, model.Content.Animations[1].Tracks[0].MorphWeights!.Keys[0].Weights);
    }

    [Fact]
    public void SkinIsFoundThroughTheSearchPath()
    {
        Assert.Equal(ExpectedPng(), BaseColorBytes(Read()));
    }

    [Fact]
    public void SkinIsFoundNextToTheModelByFileName()
    {
        // The path in the model does not exist, the file is beside the model.
        var path = WriteModel(Md2TestBuilder.Build(skin: "somewhere/else/skin.pcx"), skin: true);
        Assert.Equal(ExpectedPng(), BaseColorBytes(Read(path: path)));
    }

    [Fact]
    public void SkinFileOptionOverridesTheModelsSkin()
    {
        var path = WriteModel(Md2TestBuilder.Build(skin: ""), skin: true);
        Assert.DoesNotContain(MaterialParam.BaseColor, Assert.Single(Read(path: path).Content.Materials).TextureParams.Keys);
        Assert.Equal(ExpectedPng(), BaseColorBytes(Read(o => o.SkinFile = "skin.pcx", path)));
    }

    [Fact]
    public void MissingSkinLeavesTheMaterialUntextured()
    {
        var path = WriteModel(skin: false);
        Assert.DoesNotContain(MaterialParam.BaseColor, Assert.Single(Read(path: path).Content.Materials).TextureParams.Keys);
    }

    [Fact]
    public void OtherVersionsAndBrokenFilesAreRejected()
    {
        var format = new GameModelFileFormat();
        var path = WriteModel(Md2TestBuilder.Build(version: 15));
        Assert.False(format.TryRead(new FileSystemEntry(path), out _));

        var good = Md2TestBuilder.Build();
        foreach (var length in new[] { 0, 3, 67, 68, 150, good.Length - 1 })
        {
            File.WriteAllBytes(path, good.Take(length).ToArray());
            Assert.False(format.TryRead(new FileSystemEntry(path), out _), $"length {length}");
        }

        var bad = (byte[])good.Clone();
        BitConverter.GetBytes((short)99).CopyTo(bad, 68 + 64 + 20); // a triangle's position index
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
        Assert.Equal(2, restored.Meshes[0].AsUnified().MorphTargets.Count);
        Assert.Equal(2, restored.Animations.Count);
    }
}

/// <summary>Checks the MD2 reader against an installed Quake II. Every test passes without doing anything when the game is not installed.</summary>
public class Md2RealDataTests
{
    private static readonly string BaseDir = Path.Combine(Environment.GetEnvironmentVariable("MTT_Q2_DIR") ?? @"D:\SteamLibrary\steamapps\common\Quake 2", "baseq2");
    private readonly ITestOutputHelper _output;

    public Md2RealDataTests(ITestOutputHelper output) => _output = output;

    private static IArchive? OpenPak()
    {
        var path = Path.Combine(BaseDir, "pak0.pak");
        return File.Exists(path) ? PakArchive.Open(path) : null;
    }

    private static GameModel Read(IArchive pak, string name)
    {
        Assert.True(new GameModelFileFormat().TryReadModel(new ArchiveFileSystemEntry(pak, name), out var model), name);
        return model;
    }

    private static double SignedVolume(UnifiedIndexedMesh mesh)
    {
        Assert.True(mesh.TryGetAttribute<Vector3>(MeshAttributeKey.Position, out var p));
        double volume = 0;
        for (int i = 0; i < mesh.Indices.Count; i += 3)
            volume += Vector3.Dot(p[mesh.Indices[i]], Vector3.Cross(p[mesh.Indices[i + 1]], p[mesh.Indices[i + 2]])) / 6.0;
        return volume;
    }

    [Theory]
    [InlineData("models/monsters/soldier/tris.md2")]
    [InlineData("models/monsters/infantry/tris.md2")]
    [InlineData("models/monsters/tank/tris.md2")]
    public void ReadsMonsters(string name)
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, name);
        var mesh = Assert.IsType<UnifiedIndexedMesh>(Assert.Single(model.Content.Meshes));
        Assert.True(mesh.MorphTargets.Count > 50);
        Assert.Equal(model.Sequences.Count, model.Content.Animations.Count);
        Assert.Contains(MaterialParam.BaseColor, Assert.Single(model.Content.Materials).TextureParams.Keys);
        Assert.True(SignedVolume(mesh) > 0, name);
        _output.WriteLine($"{name}: {mesh.MorphTargets.Count + 1} frames, clips: {string.Join(", ", model.Sequences.Select(s => s.Name + "(" + s.FrameCount + ")"))}");
    }

    [Fact]
    public void ReadsEveryModelOfThePak()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        int count = 0;
        foreach (var entry in pak.Entries.Where(e => e.FullName.EndsWith(".md2", StringComparison.OrdinalIgnoreCase)))
        {
            var model = Read(pak, entry.FullName);
            Assert.True(SignedVolume((UnifiedIndexedMesh)model.Content.Meshes[0]) > 0, entry.FullName);
            count++;
        }
        Assert.True(count > 50, $"{count} models");
    }

    [Fact]
    public void PlayerModelTakesItsSkinFromTheOption()
    {
        var path = Path.Combine(BaseDir, "players", "male", "tris.md2");
        if (!File.Exists(path)) return;
        var options = new GameModelReadOptions { SkinFile = "grunt.pcx" };
        Assert.True(new GameModelFileFormat(options).TryReadModel(new FileSystemEntry(path), out var model));
        Assert.Contains(MaterialParam.BaseColor, Assert.Single(model.Content.Materials).TextureParams.Keys);
        _output.WriteLine("male: clips " + string.Join(", ", model.Sequences.Select(s => s.Name + "(" + s.FrameCount + ")")));
    }

    [Fact]
    public void ExportedGltfKeepsTheFrames()
    {
        using var pak = OpenPak();
        if (pak == null) return;
        var model = Read(pak, "models/monsters/soldier/tris.md2");
        var targets = ((UnifiedIndexedMesh)model.Content.Meshes[0]).MorphTargets.Count;
        var gltf = new GltfFileFormat();
        MemoryStream? stream = null;
        Assert.True(gltf.TryWrite(new StreamFileSystemEntry(() => stream = new MemoryStream(), "soldier.glb"), model.Content));
        Assert.True(gltf.TryRead(new InMemoryFileSystemEntry("soldier.glb", stream!.ToArray()), out var restored));
        Assert.Equal(targets, restored.Meshes[0].AsUnified().MorphTargets.Count);
        Assert.Equal(model.Content.Animations.Count, restored.Animations.Count);
    }
}
